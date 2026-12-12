namespace AutoClicker.Application.Storage;

/// <summary>
/// Resolves application data paths (installed per-user vs portable directory) without silent fallback.
/// </summary>
public interface IStoragePathProvider
{
    bool IsPortable { get; }

    string DataDirectory { get; }

    string GetDatabasePath();
}
