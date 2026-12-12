using AutoClicker.Application.Storage;

namespace AutoClicker.Infrastructure.Storage;

/// <summary>
/// Resolves per-user installed or portable storage directories without silent fallback.
/// Portable mode is active when <c>portable.flag</c> or <c>AutoClicker.portable</c> exists beside the executable.
/// </summary>
public sealed class StoragePathResolver : IStoragePathProvider
{
    private readonly string _baseDirectory;
    private readonly string _installedRoot;

    public StoragePathResolver()
        : this(
            AppContext.BaseDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoClicker"))
    {
    }

    internal StoragePathResolver(string baseDirectory, string installedRoot)
    {
        _baseDirectory = baseDirectory ?? throw new ArgumentNullException(nameof(baseDirectory));
        _installedRoot = installedRoot ?? throw new ArgumentNullException(nameof(installedRoot));

        IsPortable = File.Exists(Path.Combine(_baseDirectory, "portable.flag"))
                     || File.Exists(Path.Combine(_baseDirectory, "AutoClicker.portable"));

        DataDirectory = IsPortable
            ? Path.Combine(_baseDirectory, "data")
            : _installedRoot;
    }

    public bool IsPortable { get; }

    public string DataDirectory { get; }

    public string GetDatabasePath()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
        }
        catch (Exception ex) when (IsPortable)
        {
            throw new IOException($"The portable data directory '{DataDirectory}' is not accessible.", ex);
        }

        return Path.Combine(DataDirectory, "autoclicker.db");
    }
}
