using System.Text;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Profiles;

namespace AutoClicker.Infrastructure.Storage;

/// <summary>
/// Persists each <see cref="AutomationProfile"/> as <c>&lt;id&gt;.json</c> and <see cref="ProfileIndex"/>
/// as <c>index.json</c> under <c>&lt;DataDirectory&gt;\profiles</c> using atomic writes.
/// </summary>
public sealed class JsonProfileStore : IProfileStore
{
    public const string ProfilesFolderName = "profiles";
    public const string IndexFileName = "index.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IStoragePathProvider _pathProvider;
    private readonly Action<string, string> _writeTempFile;
    private readonly Action<string, string> _commitTempFile;

    public JsonProfileStore(IStoragePathProvider pathProvider)
        : this(pathProvider, WriteTempFile, CommitTempFile)
    {
    }

    internal JsonProfileStore(
        IStoragePathProvider pathProvider,
        Action<string, string> writeTempFile,
        Action<string, string> commitTempFile)
    {
        _pathProvider = pathProvider ?? throw new ArgumentNullException(nameof(pathProvider));
        _writeTempFile = writeTempFile ?? throw new ArgumentNullException(nameof(writeTempFile));
        _commitTempFile = commitTempFile ?? throw new ArgumentNullException(nameof(commitTempFile));
    }

    public string ProfilesDirectory => Path.Combine(_pathProvider.DataDirectory, ProfilesFolderName);

    public string IndexPath => Path.Combine(ProfilesDirectory, IndexFileName);

    public string GetProfilePath(Guid profileId)
    {
        if (profileId == Guid.Empty)
        {
            throw new ArgumentException("Profile Id cannot be empty.", nameof(profileId));
        }

        return Path.Combine(ProfilesDirectory, $"{profileId:D}.json");
    }

    public ProfileIndex? LoadIndex()
    {
        var path = IndexPath;
        if (!File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path, Utf8NoBom);
        return ProfileSerializer.DeserializeIndex(json);
    }

    public void SaveIndex(ProfileIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var json = ProfileSerializer.SerializeIndex(index);
        WriteAtomically(IndexPath, "index", json);
    }

    public IReadOnlyList<AutomationProfile> ListProfiles()
    {
        var dir = ProfilesDirectory;
        if (!Directory.Exists(dir))
        {
            return Array.Empty<AutomationProfile>();
        }

        var profiles = new List<AutomationProfile>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(file);
            if (string.Equals(fileName, IndexFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file);
            if (!Guid.TryParseExact(stem, "D", out var fileId))
            {
                continue;
            }

            try
            {
                var profile = LoadProfile(fileId);
                if (profile is not null)
                {
                    profiles.Add(profile);
                }
            }
            catch (ProfileFormatException)
            {
                // Preserve corrupt or mismatched profile files without aborting listing of valid profiles.
            }
        }

        return profiles
            .OrderBy(p => p.CreatedUtc)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public AutomationProfile? LoadProfile(Guid profileId)
    {
        var path = GetProfilePath(profileId);
        if (!File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path, Utf8NoBom);
        var profile = ProfileSerializer.Deserialize(json);
        if (profile.Id != profileId)
        {
            throw new ProfileFormatException(
                $"Profile file '{Path.GetFileName(path)}' contains mismatched Id '{profile.Id:D}'.");
        }

        return profile;
    }

    public void SaveProfile(AutomationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var json = ProfileSerializer.Serialize(profile);
        WriteAtomically(GetProfilePath(profile.Id), $"profile.{profile.Id:N}", json);
    }

    public bool DeleteProfile(Guid profileId)
    {
        var path = GetProfilePath(profileId);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    private void WriteAtomically(string destinationPath, string tempPrefix, string json)
    {
        const int maxCommitAttempts = 3;
        EnsureProfilesDirectory();

        var tempPath = Path.Combine(ProfilesDirectory, $"{tempPrefix}.{Guid.NewGuid():N}.tmp");
        try
        {
            _writeTempFile(tempPath, json);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    _commitTempFile(tempPath, destinationPath);
                    break;
                }
                catch (IOException) when (attempt < maxCommitAttempts)
                {
                    Thread.Sleep(25 * attempt);
                }
            }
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

    private void EnsureProfilesDirectory()
    {
        try
        {
            Directory.CreateDirectory(ProfilesDirectory);
        }
        catch (Exception ex) when (_pathProvider.IsPortable)
        {
            throw new IOException($"The portable profiles directory '{ProfilesDirectory}' is not accessible.", ex);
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
