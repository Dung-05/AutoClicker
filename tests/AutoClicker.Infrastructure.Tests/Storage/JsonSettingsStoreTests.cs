using System.Text;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;

namespace AutoClicker.Infrastructure.Tests.Storage;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private static readonly HotkeyBinding CtrlF5 = new(HotkeyModifiers.Control, 0x74);
    private static readonly HotkeyBinding CtrlAltF6 = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x75);
    private static readonly HotkeyBinding F9 = new(HotkeyModifiers.None, HotkeyDefaults.VkF9);
    private static readonly HotkeyBinding F12 = new(HotkeyModifiers.None, HotkeyDefaults.VkF12);

    private readonly string _tempDir;

    public JsonSettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerSettingsTests", Guid.NewGuid().ToString("N"));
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
    public void Load_WhenSettingsFileMissing_ReturnsDefaultsAndDoesNotCreateFile()
    {
        var dataDir = Path.Combine(_tempDir, "missing-dir");
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));

        var settings = store.Load();

        Assert.Equal(ApplicationSettings.CreateDefault().Theme, settings.Theme);
        Assert.Equal(ApplicationSettings.CreateDefault().Language, settings.Language);
        Assert.Equal(F9, settings.Hotkeys[HotkeyAction.EmergencyStop].Binding);
        Assert.True(settings.Hotkeys[HotkeyAction.EmergencyStop].Enabled);
        Assert.False(File.Exists(store.SettingsPath));
        Assert.False(Directory.Exists(dataDir));
    }

    [Fact]
    public void SaveAndLoad_RoundTripsCustomThemeLanguageAndHotkeys()
    {
        var dataDir = Path.Combine(_tempDir, "roundtrip");
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));
        var expected = new ApplicationSettings
        {
            Theme = AppTheme.Dark,
            Language = AppLanguage.Vietnamese,
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: false),
                [HotkeyAction.PauseResume] = new(CtrlAltF6, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F12, Enabled: true)
            }
        };

        store.Save(expected);
        var loaded = store.Load();

        Assert.True(File.Exists(store.SettingsPath));
        Assert.Equal(AppTheme.Dark, loaded.Theme);
        Assert.Equal(AppLanguage.Vietnamese, loaded.Language);
        Assert.Equal(expected.Hotkeys[HotkeyAction.StartStop], loaded.Hotkeys[HotkeyAction.StartStop]);
        Assert.Equal(expected.Hotkeys[HotkeyAction.PauseResume], loaded.Hotkeys[HotkeyAction.PauseResume]);
        Assert.Equal(expected.Hotkeys[HotkeyAction.EmergencyStop], loaded.Hotkeys[HotkeyAction.EmergencyStop]);
        Assert.Empty(Directory.GetFiles(dataDir, "*.tmp"));
    }

    [Theory]
    [InlineData("{ not-valid-json")]
    [InlineData("""{"Hotkeys": {"EmergencyStop": {"Binding": {"Modifiers": "None", "VirtualKey": 120}, "Enabled": false}}}""")]
    public void Load_WhenFileIsInvalid_ThrowsSettingsFormatExceptionAndPreservesExistingFile(string rawContent)
    {
        var dataDir = Path.Combine(_tempDir, "invalid-load");
        Directory.CreateDirectory(dataDir);
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));
        File.WriteAllText(store.SettingsPath, rawContent, Encoding.UTF8);

        Assert.Throws<SettingsFormatException>(() => store.Load());
        Assert.Equal(rawContent, File.ReadAllText(store.SettingsPath, Encoding.UTF8));
    }

    [Fact]
    public void Save_InvalidSettings_RejectsBeforeWritingAndPreservesPreviousValidFile()
    {
        var dataDir = Path.Combine(_tempDir, "invalid-save");
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));
        var valid = new ApplicationSettings { Theme = AppTheme.Dark };
        store.Save(valid);
        var beforeBytes = File.ReadAllBytes(store.SettingsPath);

        var invalid = valid with
        {
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: true),
                [HotkeyAction.PauseResume] = new(null, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F9, Enabled: false)
            }
        };

        Assert.Throws<SettingsFormatException>(() => store.Save(invalid));
        Assert.Equal(beforeBytes, File.ReadAllBytes(store.SettingsPath));
        Assert.Empty(Directory.GetFiles(dataDir, "*.tmp"));
    }

    [Fact]
    public void Save_WhenCommitFails_PreservesPreviousValidFileAndCleansUpTempFile()
    {
        var dataDir = Path.Combine(_tempDir, "commit-fail");
        var initialStore = new JsonSettingsStore(new TestPathProvider(dataDir));
        initialStore.Save(new ApplicationSettings { Theme = AppTheme.Light, Language = AppLanguage.English });
        var previousContent = File.ReadAllText(initialStore.SettingsPath, Encoding.UTF8);

        var failingStore = new JsonSettingsStore(
            new TestPathProvider(dataDir),
            (tempPath, json) => File.WriteAllText(tempPath, json, Encoding.UTF8),
            (_, _) => throw new IOException("Simulated atomic replace failure."));

        var updated = new ApplicationSettings { Theme = AppTheme.Dark, Language = AppLanguage.Vietnamese };

        var ex = Assert.Throws<IOException>(() => failingStore.Save(updated));
        Assert.Contains("Simulated atomic replace failure", ex.Message);
        Assert.Equal(previousContent, File.ReadAllText(initialStore.SettingsPath, Encoding.UTF8));
        Assert.Empty(Directory.GetFiles(dataDir, "*.tmp"));
    }

    [Fact]
    public void Save_WhenTempWriteFails_PreservesPreviousValidFileAndCleansUpTempFile()
    {
        var dataDir = Path.Combine(_tempDir, "write-fail");
        var initialStore = new JsonSettingsStore(new TestPathProvider(dataDir));
        initialStore.Save(new ApplicationSettings { Theme = AppTheme.Light });
        var previousContent = File.ReadAllText(initialStore.SettingsPath, Encoding.UTF8);

        var failingStore = new JsonSettingsStore(
            new TestPathProvider(dataDir),
            (tempPath, _) =>
            {
                File.WriteAllText(tempPath, "{\"partial\":", Encoding.UTF8);
                throw new IOException("Simulated disk write failure.");
            },
            (_, _) => throw new InvalidOperationException("Commit should not be reached."));

        Assert.Throws<IOException>(() => failingStore.Save(new ApplicationSettings { Theme = AppTheme.Dark }));
        Assert.Equal(previousContent, File.ReadAllText(initialStore.SettingsPath, Encoding.UTF8));
        Assert.Empty(Directory.GetFiles(dataDir, "*.tmp"));
    }

    [Fact]
    public void PortableAndInstalledModes_RemainIsolatedAndLeaveDatabaseAndMacroFilesUntouched()
    {
        var portableBaseDir = Path.Combine(_tempDir, "portable-app");
        var installedRootDir = Path.Combine(_tempDir, "installed-appdata");
        Directory.CreateDirectory(portableBaseDir);
        Directory.CreateDirectory(installedRootDir);
        File.WriteAllText(Path.Combine(portableBaseDir, "portable.flag"), string.Empty);

        var portablePaths = new StoragePathResolver(portableBaseDir, installedRootDir);
        var installedPaths = new StoragePathResolver(Path.Combine(_tempDir, "installed-app"), installedRootDir);

        Assert.True(portablePaths.IsPortable);
        Assert.False(installedPaths.IsPortable);
        Assert.Equal(Path.Combine(portableBaseDir, "data"), portablePaths.DataDirectory);
        Assert.Equal(installedRootDir, installedPaths.DataDirectory);

        var portableStore = new JsonSettingsStore(portablePaths);
        var installedStore = new JsonSettingsStore(installedPaths);

        Assert.Equal(Path.Combine(portableBaseDir, "data", "settings.json"), portableStore.SettingsPath);
        Assert.Equal(Path.Combine(installedRootDir, "settings.json"), installedStore.SettingsPath);

        Directory.CreateDirectory(portablePaths.DataDirectory);
        var portableDbPath = Path.Combine(portablePaths.DataDirectory, "autoclicker.db");
        var portableMacroPath = Path.Combine(portablePaths.DataDirectory, "sample.macro.json");
        File.WriteAllText(portableDbPath, "sqlite-sentinel", Encoding.UTF8);
        File.WriteAllText(portableMacroPath, "{\"macro\":1}", Encoding.UTF8);

        portableStore.Save(new ApplicationSettings
        {
            Theme = AppTheme.Dark,
            Language = AppLanguage.Vietnamese,
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: true),
                [HotkeyAction.PauseResume] = new(null, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F9, Enabled: true)
            }
        });

        Assert.False(File.Exists(installedStore.SettingsPath));
        Assert.Equal(AppTheme.Light, installedStore.Load().Theme);

        installedStore.Save(new ApplicationSettings
        {
            Theme = AppTheme.Light,
            Language = AppLanguage.English,
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlAltF6, Enabled: true),
                [HotkeyAction.PauseResume] = new(null, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F12, Enabled: true)
            }
        });

        var portableLoaded = portableStore.Load();
        var installedLoaded = installedStore.Load();

        Assert.Equal(AppTheme.Dark, portableLoaded.Theme);
        Assert.Equal(AppLanguage.Vietnamese, portableLoaded.Language);
        Assert.Equal(CtrlF5, portableLoaded.Hotkeys[HotkeyAction.StartStop].Binding);
        Assert.Equal(F9, portableLoaded.Hotkeys[HotkeyAction.EmergencyStop].Binding);

        Assert.Equal(AppTheme.Light, installedLoaded.Theme);
        Assert.Equal(AppLanguage.English, installedLoaded.Language);
        Assert.Equal(CtrlAltF6, installedLoaded.Hotkeys[HotkeyAction.StartStop].Binding);
        Assert.Equal(F12, installedLoaded.Hotkeys[HotkeyAction.EmergencyStop].Binding);

        Assert.Equal("sqlite-sentinel", File.ReadAllText(portableDbPath, Encoding.UTF8));
        Assert.Equal("{\"macro\":1}", File.ReadAllText(portableMacroPath, Encoding.UTF8));
    }
}
