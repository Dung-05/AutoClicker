using System.Globalization;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using Microsoft.Data.Sqlite;

namespace AutoClicker.Infrastructure.Storage;

/// <summary>
/// SQLite-backed macro library store with schema migrations, foreign keys, normalized action rows,
/// and transactional multi-table writes.
/// </summary>
public sealed class SqliteMacroStore : IMacroStore
{
    public const int CurrentSchemaVersion = 1;

    private readonly string _connectionString;
    private readonly object _sync = new();
    private bool _initialized;

    /// <summary>Optional internal hook invoked mid-transaction (after Macros insert/update, before MacroActions insert) for rollback testing.</summary>
    internal Action? BeforeActionsWriteHook { get; set; }

    /// <summary>Optional internal hook invoked during migration v1 for failure-preservation testing.</summary>
    internal Action? MigrationHook { get; set; }

    public SqliteMacroStore(IStoragePathProvider pathProvider)
        : this(BuildConnectionString(pathProvider.GetDatabasePath()))
    {
    }

    internal SqliteMacroStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public event EventHandler? Changed;

    public void EnsureInitialized()
    {
        lock (_sync)
        {
            if (_initialized)
            {
                return;
            }

            using var connection = OpenConnection();
            ApplyMigrations(connection);
            _initialized = true;
        }
    }

    public int GetSchemaVersion()
    {
        EnsureInitialized();
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaMigrations;";
        var result = cmd.ExecuteScalar();
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<MacroSummary> ListSummaries(string? search = null)
    {
        EnsureInitialized();
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();

        var hasSearch = !string.IsNullOrWhiteSpace(search);
        cmd.CommandText = hasSearch
            ? """
              SELECT m.Id, m.Name, m.CreatedUtc, m.UpdatedUtc,
                     COUNT(a.PositionIndex) AS ActionCount,
                     COALESCE(SUM(a.DelayBeforeTicks + COALESCE(a.DurationTicks, 0)), 0) AS TotalTicks
              FROM Macros m
              LEFT JOIN MacroActions a ON a.MacroId = m.Id
              WHERE m.Name LIKE @search ESCAPE '\'
              GROUP BY m.Id, m.Name, m.CreatedUtc, m.UpdatedUtc
              ORDER BY m.UpdatedUtc DESC;
              """
            : """
              SELECT m.Id, m.Name, m.CreatedUtc, m.UpdatedUtc,
                     COUNT(a.PositionIndex) AS ActionCount,
                     COALESCE(SUM(a.DelayBeforeTicks + COALESCE(a.DurationTicks, 0)), 0) AS TotalTicks
              FROM Macros m
              LEFT JOIN MacroActions a ON a.MacroId = m.Id
              GROUP BY m.Id, m.Name, m.CreatedUtc, m.UpdatedUtc
              ORDER BY m.UpdatedUtc DESC;
              """;

        if (hasSearch)
        {
            var escaped = search!.Trim()
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            cmd.Parameters.AddWithValue("@search", $"%{escaped}%");
        }

        var list = new List<MacroSummary>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new MacroSummary(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.GetInt32(4),
                TimeSpan.FromTicks(reader.GetInt64(5))));
        }

        return list;
    }

    public IReadOnlyList<MacroDocument> List()
    {
        var summaries = ListSummaries();
        var docs = new List<MacroDocument>(summaries.Count);
        foreach (var summary in summaries)
        {
            if (Load(summary.Id) is { } stored)
            {
                docs.Add(stored.Document);
            }
        }

        return docs;
    }

    public StoredMacro? Load(Guid id)
    {
        EnsureInitialized();
        using var connection = OpenConnection();
        return LoadInternal(connection, id);
    }

    public StoredMacro Create(MacroDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        EnsureInitialized();

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var clone = CloneDocument(document);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        InsertMacroRow(connection, transaction, id, clone, now);
        BeforeActionsWriteHook?.Invoke();
        InsertActionRows(connection, transaction, id, clone.Actions);

        transaction.Commit();

        Changed?.Invoke(this, EventArgs.Empty);
        return new StoredMacro(id, clone, now);
    }

    public StoredMacro Save(StoredMacro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        EnsureInitialized();

        var now = DateTimeOffset.UtcNow;
        var clone = CloneDocument(macro.Document);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = transaction;
            updateCmd.CommandText = """
                UPDATE Macros
                SET Version = @version,
                    Name = @name,
                    CreatedUtc = @createdUtc,
                    UpdatedUtc = @updatedUtc
                WHERE Id = @id;
                """;
            updateCmd.Parameters.AddWithValue("@id", macro.Id.ToString("D"));
            updateCmd.Parameters.AddWithValue("@version", clone.Version);
            updateCmd.Parameters.AddWithValue("@name", clone.Name);
            updateCmd.Parameters.AddWithValue("@createdUtc", clone.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
            updateCmd.Parameters.AddWithValue("@updatedUtc", now.ToString("O", CultureInfo.InvariantCulture));

            var affected = updateCmd.ExecuteNonQuery();
            if (affected == 0)
            {
                throw new KeyNotFoundException($"Macro '{macro.Id}' was not found.");
            }
        }

        using (var deleteCmd = connection.CreateCommand())
        {
            deleteCmd.Transaction = transaction;
            deleteCmd.CommandText = "DELETE FROM MacroActions WHERE MacroId = @id;";
            deleteCmd.Parameters.AddWithValue("@id", macro.Id.ToString("D"));
            deleteCmd.ExecuteNonQuery();
        }

        BeforeActionsWriteHook?.Invoke();
        InsertActionRows(connection, transaction, macro.Id, clone.Actions);

        transaction.Commit();

        Changed?.Invoke(this, EventArgs.Empty);
        return new StoredMacro(macro.Id, clone, now);
    }

    public StoredMacro SaveAs(Guid sourceId, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        var source = Load(sourceId) ?? throw new KeyNotFoundException($"Macro '{sourceId}' was not found.");

        var copy = new MacroDocument
        {
            Version = source.Document.Version,
            Name = newName.Trim(),
            CreatedUtc = DateTimeOffset.UtcNow,
            Actions = source.Document.Actions.ToArray()
        };

        return Create(copy);
    }

    public StoredMacro Rename(Guid id, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        EnsureInitialized();

        var trimmed = newName.Trim();
        var now = DateTimeOffset.UtcNow;

        StoredMacro? updated;
        using (var connection = OpenConnection())
        using (var transaction = connection.BeginTransaction())
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                UPDATE Macros
                SET Name = @name,
                    UpdatedUtc = @updatedUtc
                WHERE Id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id.ToString("D"));
            cmd.Parameters.AddWithValue("@name", trimmed);
            cmd.Parameters.AddWithValue("@updatedUtc", now.ToString("O", CultureInfo.InvariantCulture));

            if (cmd.ExecuteNonQuery() == 0)
            {
                throw new KeyNotFoundException($"Macro '{id}' was not found.");
            }

            transaction.Commit();
            updated = LoadInternal(connection, id);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return updated!;
    }

    public StoredMacro Duplicate(Guid id, string? newName = null)
    {
        var existing = Load(id) ?? throw new KeyNotFoundException($"Macro '{id}' was not found.");
        var name = string.IsNullOrWhiteSpace(newName)
            ? $"{existing.Document.Name} (Copy)"
            : newName.Trim();

        return SaveAs(id, name);
    }

    public bool Delete(Guid id)
    {
        EnsureInitialized();
        int affected;
        using (var connection = OpenConnection())
        using (var transaction = connection.BeginTransaction())
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "DELETE FROM Macros WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", id.ToString("D"));
            affected = cmd.ExecuteNonQuery();
            transaction.Commit();
        }

        if (affected > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return false;
    }

    public bool ExistsByName(string name, Guid? excludeId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        EnsureInitialized();
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = excludeId.HasValue
            ? "SELECT 1 FROM Macros WHERE Name = @name COLLATE NOCASE AND Id != @excludeId LIMIT 1;"
            : "SELECT 1 FROM Macros WHERE Name = @name COLLATE NOCASE LIMIT 1;";
        cmd.Parameters.AddWithValue("@name", name.Trim());
        if (excludeId.HasValue)
        {
            cmd.Parameters.AddWithValue("@excludeId", excludeId.Value.ToString("D"));
        }

        return cmd.ExecuteScalar() is not null;
    }

    private static string BuildConnectionString(string databasePath) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void ApplyMigrations(SqliteConnection connection)
    {
        using var bootstrap = connection.CreateCommand();
        bootstrap.CommandText = """
            CREATE TABLE IF NOT EXISTS SchemaMigrations (
                Version INTEGER PRIMARY KEY,
                AppliedUtc TEXT NOT NULL
            );
            """;
        bootstrap.ExecuteNonQuery();

        var applied = new HashSet<int>();
        using (var query = connection.CreateCommand())
        {
            query.CommandText = "SELECT Version FROM SchemaMigrations;";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                applied.Add(reader.GetInt32(0));
            }
        }

        if (!applied.Contains(1))
        {
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS Macros (
                    Id TEXT PRIMARY KEY,
                    Version INTEGER NOT NULL,
                    Name TEXT NOT NULL,
                    CreatedUtc TEXT NOT NULL,
                    UpdatedUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS MacroActions (
                    MacroId TEXT NOT NULL,
                    PositionIndex INTEGER NOT NULL,
                    ActionType INTEGER NOT NULL,
                    DelayBeforeTicks INTEGER NOT NULL,
                    PosX INTEGER NULL,
                    PosY INTEGER NULL,
                    MouseButton INTEGER NULL,
                    VirtualKey INTEGER NULL,
                    IsExtendedKey INTEGER NOT NULL,
                    Modifiers INTEGER NOT NULL,
                    DurationTicks INTEGER NULL,
                    PRIMARY KEY (MacroId, PositionIndex),
                    FOREIGN KEY (MacroId) REFERENCES Macros(Id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_Macros_Name ON Macros(Name COLLATE NOCASE);
                CREATE INDEX IF NOT EXISTS IX_Macros_UpdatedUtc ON Macros(UpdatedUtc DESC);
                """;
            cmd.ExecuteNonQuery();

            MigrationHook?.Invoke();

            using var record = connection.CreateCommand();
            record.Transaction = tx;
            record.CommandText = "INSERT INTO SchemaMigrations (Version, AppliedUtc) VALUES (1, @appliedUtc);";
            record.Parameters.AddWithValue("@appliedUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            record.ExecuteNonQuery();

            tx.Commit();
        }
    }

    private static StoredMacro? LoadInternal(SqliteConnection connection, Guid id)
    {
        int version;
        string name;
        DateTimeOffset createdUtc;
        DateTimeOffset updatedUtc;

        using (var macroCmd = connection.CreateCommand())
        {
            macroCmd.CommandText = "SELECT Version, Name, CreatedUtc, UpdatedUtc FROM Macros WHERE Id = @id;";
            macroCmd.Parameters.AddWithValue("@id", id.ToString("D"));
            using var reader = macroCmd.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            version = reader.GetInt32(0);
            name = reader.GetString(1);
            createdUtc = DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            updatedUtc = DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        }

        var actions = new List<MacroAction>();
        using (var actionCmd = connection.CreateCommand())
        {
            actionCmd.CommandText = """
                SELECT ActionType, DelayBeforeTicks, PosX, PosY, MouseButton, VirtualKey, IsExtendedKey, Modifiers, DurationTicks
                FROM MacroActions
                WHERE MacroId = @id
                ORDER BY PositionIndex ASC;
                """;
            actionCmd.Parameters.AddWithValue("@id", id.ToString("D"));
            using var reader = actionCmd.ExecuteReader();
            while (reader.Read())
            {
                ScreenPoint? position = !reader.IsDBNull(2) && !reader.IsDBNull(3)
                    ? new ScreenPoint(reader.GetInt32(2), reader.GetInt32(3))
                    : null;

                MouseButton? button = !reader.IsDBNull(4)
                    ? (MouseButton)reader.GetInt32(4)
                    : null;

                int? vk = !reader.IsDBNull(5)
                    ? reader.GetInt32(5)
                    : null;

                TimeSpan? duration = !reader.IsDBNull(8)
                    ? TimeSpan.FromTicks(reader.GetInt64(8))
                    : null;

                actions.Add(new MacroAction
                {
                    Type = (MacroActionType)reader.GetInt32(0),
                    DelayBefore = TimeSpan.FromTicks(reader.GetInt64(1)),
                    Position = position,
                    Button = button,
                    VirtualKey = vk,
                    IsExtendedKey = reader.GetInt32(6) != 0,
                    Modifiers = (HotkeyModifiers)reader.GetInt32(7),
                    Duration = duration
                });
            }
        }

        var doc = new MacroDocument
        {
            Version = version,
            Name = name,
            CreatedUtc = createdUtc,
            Actions = actions.ToArray()
        };
        return new StoredMacro(id, doc, updatedUtc);
    }

    private static void InsertMacroRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Guid id,
        MacroDocument document,
        DateTimeOffset updatedUtc)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO Macros (Id, Version, Name, CreatedUtc, UpdatedUtc)
            VALUES (@id, @version, @name, @createdUtc, @updatedUtc);
            """;
        cmd.Parameters.AddWithValue("@id", id.ToString("D"));
        cmd.Parameters.AddWithValue("@version", document.Version);
        cmd.Parameters.AddWithValue("@name", document.Name);
        cmd.Parameters.AddWithValue("@createdUtc", document.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@updatedUtc", updatedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void InsertActionRows(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Guid macroId,
        IReadOnlyList<MacroAction> actions)
    {
        if (actions.Count == 0)
        {
            return;
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO MacroActions (
                MacroId, PositionIndex, ActionType, DelayBeforeTicks,
                PosX, PosY, MouseButton, VirtualKey, IsExtendedKey, Modifiers, DurationTicks)
            VALUES (
                @macroId, @posIndex, @type, @delayTicks,
                @posX, @posY, @button, @vk, @extended, @modifiers, @durationTicks);
            """;

        var pMacroId = cmd.Parameters.Add("@macroId", SqliteType.Text);
        var pIndex = cmd.Parameters.Add("@posIndex", SqliteType.Integer);
        var pType = cmd.Parameters.Add("@type", SqliteType.Integer);
        var pDelay = cmd.Parameters.Add("@delayTicks", SqliteType.Integer);
        var pPosX = cmd.Parameters.Add("@posX", SqliteType.Integer);
        var pPosY = cmd.Parameters.Add("@posY", SqliteType.Integer);
        var pButton = cmd.Parameters.Add("@button", SqliteType.Integer);
        var pVk = cmd.Parameters.Add("@vk", SqliteType.Integer);
        var pExtended = cmd.Parameters.Add("@extended", SqliteType.Integer);
        var pModifiers = cmd.Parameters.Add("@modifiers", SqliteType.Integer);
        var pDuration = cmd.Parameters.Add("@durationTicks", SqliteType.Integer);

        pMacroId.Value = macroId.ToString("D");

        for (var i = 0; i < actions.Count; i++)
        {
            var action = actions[i];
            pIndex.Value = i;
            pType.Value = (int)action.Type;
            pDelay.Value = action.DelayBefore.Ticks;
            pPosX.Value = action.Position is { } pos ? pos.X : DBNull.Value;
            pPosY.Value = action.Position is { } pos2 ? pos2.Y : DBNull.Value;
            pButton.Value = action.Button is { } btn ? (int)btn : DBNull.Value;
            pVk.Value = action.VirtualKey is { } vk ? vk : DBNull.Value;
            pExtended.Value = action.IsExtendedKey ? 1 : 0;
            pModifiers.Value = (int)action.Modifiers;
            pDuration.Value = action.Duration is { } dur ? dur.Ticks : DBNull.Value;
            cmd.ExecuteNonQuery();
        }
    }

    private static MacroDocument CloneDocument(MacroDocument document) => new()
    {
        Version = document.Version,
        Name = document.Name,
        CreatedUtc = document.CreatedUtc,
        Actions = document.Actions.ToArray()
    };
}
