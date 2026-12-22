using System.Text;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Profiles;
using AutoClicker.Infrastructure.Storage;

namespace AutoClicker.Infrastructure.Tests.Storage;

public sealed class JsonProfileStoreTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 7, 0, 0, TimeSpan.Zero);

    private readonly string _tempDir;

    public JsonProfileStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerProfileStoreTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dataDirectory, bool isPortable = false) : IStoragePathProvider
    {
        public bool IsPortable => isPortable;
        public string DataDirectory => dataDirectory;
        public string GetDatabasePath() => Path.Combine(dataDirectory, "autoclicker.db");
    }

    [Fact]
    public void MissingDirectory_LoadAndListReturnEmptyWithoutCreatingDirectory()
    {
        var dataDir = Path.Combine(_tempDir, "missing");
        var store = new JsonProfileStore(new TestPathProvider(dataDir));

        Assert.Null(store.LoadIndex());
        Assert.Null(store.LoadProfile(Guid.NewGuid()));
        Assert.Empty(store.ListProfiles());
        Assert.False(Directory.Exists(dataDir));
    }

    [Fact]
    public void SaveLoadListAndDelete_RoundTripsProfilesAndIndex()
    {
        var dataDir = Path.Combine(_tempDir, "crud");
        var store = new JsonProfileStore(new TestPathProvider(dataDir));

        var p1 = AutomationProfile.CreateDefault("First", FixedNow);
        var p2 = AutomationProfile.CreateDefault("Second", FixedNow.AddMinutes(1)) with
        {
            Basic = new BasicClickProfileSettings { Button = MouseButton.Right, ClickCount = 25 }
        };

        store.SaveProfile(p1);
        store.SaveProfile(p2);
        var index = new ProfileIndex { ActiveProfileId = p2.Id, DefaultProfileId = p1.Id };
        store.SaveIndex(index);

        Assert.Equal(p1, store.LoadProfile(p1.Id));
        Assert.Equal(p2, store.LoadProfile(p2.Id));
        Assert.Equal(index, store.LoadIndex());
        Assert.Equal([p1.Id, p2.Id], store.ListProfiles().Select(p => p.Id).ToArray());
        Assert.Empty(Directory.GetFiles(store.ProfilesDirectory, "*.tmp"));

        Assert.True(store.DeleteProfile(p2.Id));
        Assert.False(store.DeleteProfile(p2.Id));
        Assert.Null(store.LoadProfile(p2.Id));
        Assert.Single(store.ListProfiles());
    }

    [Fact]
    public void SaveProfile_WhenCommitFails_PreservesPreviousValidFileAndCleansUpTempFile()
    {
        var dataDir = Path.Combine(_tempDir, "commit-fail");
        var initialStore = new JsonProfileStore(new TestPathProvider(dataDir));
        var original = AutomationProfile.CreateDefault("Original", FixedNow);
        initialStore.SaveProfile(original);
        var previousContent = File.ReadAllText(initialStore.GetProfilePath(original.Id), Encoding.UTF8);

        var failingStore = new JsonProfileStore(
            new TestPathProvider(dataDir),
            (tempPath, json) => File.WriteAllText(tempPath, json, Encoding.UTF8),
            (_, _) => throw new IOException("Simulated atomic replace failure."));

        var updated = original with { Name = "Updated" };
        Assert.Throws<IOException>(() => failingStore.SaveProfile(updated));
        Assert.Equal(previousContent, File.ReadAllText(initialStore.GetProfilePath(original.Id), Encoding.UTF8));
        Assert.Empty(Directory.GetFiles(initialStore.ProfilesDirectory, "*.tmp"));
    }

    [Theory]
    [InlineData("{ corrupt-json")]
    [InlineData("""{"Version": 99, "Id": "11111111-1111-1111-1111-111111111111", "Name": "Bad", "CreatedUtc": "2026-12-11T00:00:00Z", "UpdatedUtc": "2026-12-11T00:00:00Z"}""")]
    public void LoadProfile_WhenCorruptOrUnsupported_ThrowsAndPreservesFile(string rawJson)
    {
        var dataDir = Path.Combine(_tempDir, "corrupt");
        var store = new JsonProfileStore(new TestPathProvider(dataDir));
        Directory.CreateDirectory(store.ProfilesDirectory);
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var path = store.GetProfilePath(id);
        File.WriteAllText(path, rawJson, Encoding.UTF8);

        Assert.Throws<ProfileFormatException>(() => store.LoadProfile(id));
        Assert.Equal(rawJson, File.ReadAllText(path, Encoding.UTF8));
    }

    [Fact]
    public void LoadProfile_WhenFilenameAndJsonIdMismatch_ThrowsProfileFormatException()
    {
        var dataDir = Path.Combine(_tempDir, "mismatch");
        var store = new JsonProfileStore(new TestPathProvider(dataDir));
        Directory.CreateDirectory(store.ProfilesDirectory);

        var profile = AutomationProfile.CreateDefault("Mismatch", FixedNow);
        var wrongId = Guid.NewGuid();
        var wrongPath = store.GetProfilePath(wrongId);
        File.WriteAllText(wrongPath, ProfileSerializer.Serialize(profile), Encoding.UTF8);

        Assert.Throws<ProfileFormatException>(() => store.LoadProfile(wrongId));
        Assert.True(File.Exists(wrongPath));
    }

    [Fact]
    public void PortableAndInstalledModes_RemainIsolatedAndLeaveSettingsAndDbUntouched()
    {
        var portableBaseDir = Path.Combine(_tempDir, "portable-app");
        var installedRootDir = Path.Combine(_tempDir, "installed-appdata");
        Directory.CreateDirectory(portableBaseDir);
        Directory.CreateDirectory(installedRootDir);
        File.WriteAllText(Path.Combine(portableBaseDir, "portable.flag"), string.Empty);

        var portablePaths = new StoragePathResolver(portableBaseDir, installedRootDir);
        var installedPaths = new StoragePathResolver(Path.Combine(_tempDir, "installed-app"), installedRootDir);

        var portableStore = new JsonProfileStore(portablePaths);
        var installedStore = new JsonProfileStore(installedPaths);

        Assert.Equal(Path.Combine(portableBaseDir, "data", "profiles"), portableStore.ProfilesDirectory);
        Assert.Equal(Path.Combine(installedRootDir, "profiles"), installedStore.ProfilesDirectory);

        Directory.CreateDirectory(portablePaths.DataDirectory);
        var dbPath = Path.Combine(portablePaths.DataDirectory, "autoclicker.db");
        var settingsPath = Path.Combine(portablePaths.DataDirectory, "settings.json");
        File.WriteAllText(dbPath, "sqlite-sentinel", Encoding.UTF8);
        File.WriteAllText(settingsPath, "{\"Theme\":\"Dark\"}", Encoding.UTF8);

        var portableProfile = AutomationProfile.CreateDefault("Portable", FixedNow);
        portableStore.SaveProfile(portableProfile);

        Assert.Empty(installedStore.ListProfiles());
        Assert.Single(portableStore.ListProfiles());
        Assert.Equal("sqlite-sentinel", File.ReadAllText(dbPath, Encoding.UTF8));
        Assert.Equal("{\"Theme\":\"Dark\"}", File.ReadAllText(settingsPath, Encoding.UTF8));
    }

    [Fact]
    public void ListProfiles_WhenOneProfileIsCorrupt_ContinuesListingValidProfilesAndPreservesCorruptFile()
    {
        var dataDir = Path.Combine(_tempDir, "list-corrupt");
        var store = new JsonProfileStore(new TestPathProvider(dataDir));
        var valid = AutomationProfile.CreateDefault("Valid", FixedNow);
        store.SaveProfile(valid);

        var corruptId = Guid.NewGuid();
        var corruptPath = store.GetProfilePath(corruptId);
        File.WriteAllText(corruptPath, "{ not-valid-json", Encoding.UTF8);

        var listed = store.ListProfiles();

        Assert.Single(listed);
        Assert.Equal(valid.Id, listed[0].Id);
        Assert.Equal("{ not-valid-json", File.ReadAllText(corruptPath, Encoding.UTF8));
    }

    [Fact]
    public void SaveIndex_WhenCommitFails_PreservesPreviousValidIndexAndCleansUpTempFile()
    {
        var dataDir = Path.Combine(_tempDir, "index-commit-fail");
        var initialStore = new JsonProfileStore(new TestPathProvider(dataDir));
        var first = new ProfileIndex { ActiveProfileId = Guid.NewGuid(), DefaultProfileId = Guid.NewGuid() };
        initialStore.SaveIndex(first);
        var previousContent = File.ReadAllText(initialStore.IndexPath, Encoding.UTF8);

        var failingStore = new JsonProfileStore(
            new TestPathProvider(dataDir),
            (tempPath, json) => File.WriteAllText(tempPath, json, Encoding.UTF8),
            (_, _) => throw new IOException("Simulated index replace failure."));

        var updated = new ProfileIndex { ActiveProfileId = Guid.NewGuid(), DefaultProfileId = first.DefaultProfileId };
        Assert.Throws<IOException>(() => failingStore.SaveIndex(updated));
        Assert.Equal(previousContent, File.ReadAllText(initialStore.IndexPath, Encoding.UTF8));
        Assert.Empty(Directory.GetFiles(initialStore.ProfilesDirectory, "*.tmp"));
    }

    [Fact]
    public void SaveProfile_TransientIOException_RetriesUpToThreeTimesAndSucceeds()
    {
        var dataDir = Path.Combine(_tempDir, "transient-retry");
        var attempts = 0;
        var store = new JsonProfileStore(
            new TestPathProvider(dataDir),
            (tempPath, json) => File.WriteAllText(tempPath, json, Encoding.UTF8),
            (tempPath, destPath) =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new IOException("Simulated transient file lock.");
                }

                File.Move(tempPath, destPath, overwrite: true);
            });

        var profile = AutomationProfile.CreateDefault("Retry", FixedNow);
        store.SaveProfile(profile);

        Assert.Equal(3, attempts);
        Assert.NotNull(store.LoadProfile(profile.Id));
        Assert.Empty(Directory.GetFiles(store.ProfilesDirectory, "*.tmp"));
    }
}
