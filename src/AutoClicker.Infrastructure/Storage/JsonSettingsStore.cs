using System.Text;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Settings;

namespace AutoClicker.Infrastructure.Storage;

/// <summary>
/// Persists <see cref="ApplicationSettings"/> as <c>settings.json</c> under <see cref="IStoragePathProvider.DataDirectory"/>.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    public const string SettingsFileName = "settings.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IStoragePathProvider _pathProvider;
    private readonly Action<string, string> _writeTempFile;
    private readonly Action<string, string> _commitTempFile;

    public JsonSettingsStore(IStoragePathProvider pathProvider)
        : this(pathProvider, WriteTempFile, CommitTempFile)
    {
    }

    internal JsonSettingsStore(
        IStoragePathProvider pathProvider,
        Action<string, string> writeTempFile,
        Action<string, string> commitTempFile)
    {
        _pathProvider = pathProvider ?? throw new ArgumentNullException(nameof(pathProvider));
        _writeTempFile = writeTempFile ?? throw new ArgumentNullException(nameof(writeTempFile));
        _commitTempFile = commitTempFile ?? throw new ArgumentNullException(nameof(commitTempFile));
    }

    public string SettingsPath => Path.Combine(_pathProvider.DataDirectory, SettingsFileName);

    public ApplicationSettings Load()
    {
        var path = SettingsPath;
        if (!File.Exists(path))
        {
            return ApplicationSettings.CreateDefault();
        }

        var json = File.ReadAllText(path, Utf8NoBom);
        return SettingsSerializer.Deserialize(json);
    }

    public void Save(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var json = SettingsSerializer.Serialize(settings);
        EnsureDataDirectory();

        var destination = SettingsPath;
        var tempPath = Path.Combine(_pathProvider.DataDirectory, $"settings.{Guid.NewGuid():N}.tmp");

        try
        {
            _writeTempFile(tempPath, json);
            _commitTempFile(tempPath, destination);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort temp cleanup; preserve any primary failure.
                }
            }
        }
    }

    private void EnsureDataDirectory()
    {
        try
        {
            Directory.CreateDirectory(_pathProvider.DataDirectory);
        }
        catch (Exception ex) when (_pathProvider.IsPortable)
        {
            throw new IOException($"The portable data directory '{_pathProvider.DataDirectory}' is not accessible.", ex);
        }
    }

    private static void WriteTempFile(string tempPath, string json)
    {
        using var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, Utf8NoBom);
        writer.Write(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    private static void CommitTempFile(string tempPath, string destinationPath)
    {
        if (File.Exists(destinationPath))
        {
            try
            {
                File.Replace(tempPath, destinationPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                return;
            }
            catch (PlatformNotSupportedException)
            {
                // Fallback when atomic File.Replace is unsupported on the current platform/filesystem.
            }
        }

        File.Move(tempPath, destinationPath, overwrite: true);
    }
}
