using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Data.Sqlite;

namespace AutoClicker.Infrastructure.Tests.Storage;

public sealed class SqliteMacroStoreTests : IDisposable
{
    private readonly string _tempDir;

    public SqliteMacroStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dbPath, bool isPortable = false) : IStoragePathProvider
    {
        public bool IsPortable => isPortable;

        public string DataDirectory => Path.GetDirectoryName(dbPath)!;

        public string GetDatabasePath()
        {
            Directory.CreateDirectory(DataDirectory);
            return dbPath;
        }
    }

    private static MacroDocument SampleDocument(string name = "Test Macro") => new()
    {
        Name = name,
        CreatedUtc = new DateTimeOffset(2026, 12, 1, 8, 30, 0, TimeSpan.Zero),
        Actions =
        [
            new MacroAction
            {
                Type = MacroActionType.MouseMove,
                DelayBefore = TimeSpan.FromMilliseconds(25),
                Position = new ScreenPoint(-1920, 540)
            },
            new MacroAction
            {
                Type = MacroActionType.MouseClick,
                DelayBefore = TimeSpan.FromMilliseconds(50),
                Position = new ScreenPoint(100, 200),
                Button = MouseButton.Right,
                Duration = TimeSpan.FromMilliseconds(35)
            },
            new MacroAction
            {
                Type = MacroActionType.KeyDown,
                DelayBefore = TimeSpan.FromMilliseconds(10),
                VirtualKey = 0x26,
                IsExtendedKey = true,
                Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift
            },
            new MacroAction
            {
                Type = MacroActionType.Delay,
                DelayBefore = TimeSpan.FromMilliseconds(300)
            }
        ]
    };

    [Fact]
    public void StoragePathResolver_detects_portable_and_installed_modes()
    {
        var baseDir = Path.Combine(_tempDir, "app");
        var installedDir = Path.Combine(_tempDir, "local");
        Directory.CreateDirectory(baseDir);

        var installed = new StoragePathResolver(baseDir, installedDir);
        Assert.False(installed.IsPortable);
        Assert.Equal(installedDir, installed.DataDirectory);

        File.WriteAllText(Path.Combine(baseDir, "portable.flag"), string.Empty);
        var portable = new StoragePathResolver(baseDir, installedDir);
        Assert.True(portable.IsPortable);
        Assert.Equal(Path.Combine(baseDir, "data"), portable.DataDirectory);
        Assert.Equal(Path.Combine(baseDir, "data", "autoclicker.db"), portable.GetDatabasePath());
    }

    [Fact]
    public void Crud_search_stable_ids_and_normalized_actions_persist_across_instances()
    {
        var dbPath = Path.Combine(_tempDir, "macros.db");
        var store1 = new SqliteMacroStore(new TestPathProvider(dbPath));

        Assert.Equal(SqliteMacroStore.CurrentSchemaVersion, store1.GetSchemaVersion());

        var created = store1.Create(SampleDocument("Alpha Macro"));
        var second = store1.Create(SampleDocument("Beta Macro"));

        // Reopen with a new store instance: data must be preserved.
        var store2 = new SqliteMacroStore(new TestPathProvider(dbPath));
        var loaded = store2.Load(created.Id);
        Assert.NotNull(loaded);
        Assert.Equal(created.Id, loaded.Id);
        Assert.Equal("Alpha Macro", loaded.Document.Name);
        Assert.Equal(SampleDocument().Actions, loaded.Document.Actions);

        // Rename keeps the same ID.
        var renamed = store2.Rename(created.Id, "Alpha Renamed");
        Assert.Equal(created.Id, renamed.Id);
        Assert.Equal("Alpha Renamed", store2.Load(created.Id)!.Document.Name);

        // Save keeps the same ID and updates normalized action rows.
        var modifiedDoc = new MacroDocument
        {
            Name = "Alpha Renamed",
            CreatedUtc = renamed.Document.CreatedUtc,
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(500) }]
        };
        var saved = store2.Save(new StoredMacro(created.Id, modifiedDoc, DateTimeOffset.UtcNow));
        Assert.Equal(created.Id, saved.Id);
        Assert.Single(store2.Load(created.Id)!.Document.Actions);
        Assert.Equal(4, store2.Load(second.Id)!.Document.Actions.Count);

        // SaveAs and Duplicate create new IDs.
        var savedAs = store2.SaveAs(created.Id, "Alpha Copy");
        var duplicated = store2.Duplicate(second.Id);
        Assert.NotEqual(created.Id, savedAs.Id);
        Assert.NotEqual(second.Id, duplicated.Id);

        // Search
        Assert.Equal(2, store2.ListSummaries("Alpha").Count);
        Assert.Equal(4, store2.ListSummaries().Count);

        // Delete cascades to MacroActions.
        Assert.True(store2.Delete(created.Id));
        Assert.Null(store2.Load(created.Id));
    }

    [Fact]
    public void Transaction_rolls_back_on_mid_write_failure_and_preserves_existing_data()
    {
        var dbPath = Path.Combine(_tempDir, "rollback.db");
        var store = new SqliteMacroStore(new TestPathProvider(dbPath));
        var original = store.Create(SampleDocument("Intact"));

        // Simulate mid-transaction failure during Create -> nothing written.
        store.BeforeActionsWriteHook = () => throw new InvalidOperationException("Simulated disk error");
        Assert.Throws<InvalidOperationException>(() => store.Create(SampleDocument("Should Not Exist")));
        Assert.Single(store.ListSummaries());

        // Simulate mid-transaction failure during Save -> original actions are NOT deleted.
        var updated = new MacroDocument
        {
            Name = "Updated Name",
            CreatedUtc = original.Document.CreatedUtc,
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromSeconds(2) }]
        };
        Assert.Throws<InvalidOperationException>(() => store.Save(new StoredMacro(original.Id, updated, DateTimeOffset.UtcNow)));

        store.BeforeActionsWriteHook = null;
        var reloaded = store.Load(original.Id);
        Assert.NotNull(reloaded);
        Assert.Equal("Intact", reloaded.Document.Name);
        Assert.Equal(4, reloaded.Document.Actions.Count);
    }

    [Fact]
    public void Failed_migration_rolls_back_and_does_not_delete_existing_database()
    {
        var dbPath = Path.Combine(_tempDir, "migration_fail.db");
        File.WriteAllBytes(dbPath, []);

        var store = new SqliteMacroStore(new TestPathProvider(dbPath))
        {
            MigrationHook = () => throw new InvalidOperationException("Migration failed")
        };

        Assert.Throws<InvalidOperationException>(() => store.EnsureInitialized());
        Assert.True(File.Exists(dbPath));

        // Next run without failure succeeds.
        store.MigrationHook = null;
        store.EnsureInitialized();
        Assert.Equal(SqliteMacroStore.CurrentSchemaVersion, store.GetSchemaVersion());
    }
}
