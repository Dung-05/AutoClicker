using System.IO;
using System.Text;
using AutoClicker.App.Services;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class ApplicationSettingsCoordinatorTests : IDisposable
{
    private static readonly HotkeyBinding CtrlF5 = new(HotkeyModifiers.Control, 0x74);
    private static readonly HotkeyBinding CtrlAltF6 = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x75);
    private static readonly HotkeyBinding F9 = new(HotkeyModifiers.None, HotkeyDefaults.VkF9);
    private static readonly HotkeyBinding F12 = new(HotkeyModifiers.None, HotkeyDefaults.VkF12);

    private readonly string _tempDir;

    public ApplicationSettingsCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerCoordinatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dataDirectory) : IStoragePathProvider
    {
        public bool IsPortable => false;

        public string DataDirectory => dataDirectory;

        public string GetDatabasePath() => Path.Combine(dataDirectory, "autoclicker.db");
    }

    private sealed class FakeThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

        public event EventHandler? ThemeChanged;

        public void SetTheme(AppTheme theme)
        {
            if (CurrentTheme == theme)
            {
                return;
            }

            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class FakeHotkeyRegistrar : IHotkeyRegistrar
    {
        public Dictionary<int, HotkeyBinding> Registered { get; } = [];

        public HashSet<HotkeyBinding> Taken { get; } = [];

        public event EventHandler<int>? HotkeyPressed;

        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding)
        {
            if (Taken.Contains(binding))
            {
                return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.AlreadyRegistered, 1409);
            }

            Registered[id] = binding;
            return new HotkeyRegistrationResult(true);
        }

        public bool Unregister(int id) => Registered.Remove(id);

        public void Dispose() => Registered.Clear();

        public void Raise(int id) => HotkeyPressed?.Invoke(this, id);
    }

    private sealed class FakeAutomationController : IAutomationController
    {
        public bool IsEmergencyStopInProgress => false;
        public event EventHandler<AutomationNotice>? NoticePublished { add { } remove { } }
        public ControlOutcome ToggleStartStop() => ControlOutcome.NothingActive;
        public ControlOutcome TogglePauseResume() => ControlOutcome.NothingActive;
        public Task<AutomationNotice> EmergencyStopAsync() => Task.FromResult(new AutomationNotice(ControlOutcome.EmergencyStopped));
    }

    private sealed class ThrowingSettingsStore(string settingsPath, Exception? loadException = null, Exception? saveException = null) : ISettingsStore
    {
        public string SettingsPath => settingsPath;

        public int SaveCalls { get; private set; }

        public ApplicationSettings Load() =>
            loadException is not null ? throw loadException : ApplicationSettings.CreateDefault();

        public void Save(ApplicationSettings settings)
        {
            SaveCalls++;
            if (saveException is not null)
            {
                throw saveException;
            }
        }
    }

    private static (ApplicationSettingsCoordinator Coordinator, FakeThemeService Theme, LocalizationService Localization, HotkeyManager Hotkeys, FakeHotkeyRegistrar Registrar, JsonSettingsStore Store) CreateHarness(
        string dataDir,
        FakeHotkeyRegistrar? registrar = null)
    {
        var store = new JsonSettingsStore(new TestPathProvider(dataDir));
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var reg = registrar ?? new FakeHotkeyRegistrar();
        var hotkeys = new HotkeyManager(reg, new FakeAutomationController(), NullLogger<HotkeyManager>.Instance);
        var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        return (coordinator, theme, localization, hotkeys, reg, store);
    }

    [Fact]
    public void Startup_WhenSettingsExist_LoadsAndAppliesThemeLanguageAndCustomHotkeys()
    {
        var dataDir = Path.Combine(_tempDir, "existing");
        var seedStore = new JsonSettingsStore(new TestPathProvider(dataDir));
        seedStore.Save(new ApplicationSettings
        {
            Theme = AppTheme.Dark,
            Language = AppLanguage.Vietnamese,
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: false),
                [HotkeyAction.PauseResume] = new(CtrlAltF6, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F12, Enabled: true)
            }
        });

        var (coordinator, theme, localization, hotkeys, _, _) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();

        Assert.Equal(AppTheme.Dark, theme.CurrentTheme);
        Assert.Equal(AppLanguage.Vietnamese, localization.CurrentLanguage);
        Assert.Equal(CtrlF5, hotkeys.Get(HotkeyAction.StartStop).Binding);
        Assert.False(hotkeys.Get(HotkeyAction.StartStop).IsEnabled);
        Assert.Equal(CtrlAltF6, hotkeys.Get(HotkeyAction.PauseResume).Binding);
        Assert.Equal(F12, hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.Null(coordinator.LastError);
    }

    [Fact]
    public void Startup_WhenSettingsMissing_AppliesDefaultsIncludingF9AndDoesNotCreateFile()
    {
        var dataDir = Path.Combine(_tempDir, "missing");
        var (coordinator, theme, localization, hotkeys, registrar, store) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();

        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(AppLanguage.English, localization.CurrentLanguage);
        Assert.Equal(F9, hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.True(hotkeys.Get(HotkeyAction.EmergencyStop).IsEnabled);
        Assert.Contains(F9, registrar.Registered.Values);
        Assert.False(File.Exists(store.SettingsPath));
    }

    [Fact]
    public void Startup_WhenSettingsInvalid_PreservesInvalidFileReportsErrorAndUsesSafeF9Defaults()
    {
        var dataDir = Path.Combine(_tempDir, "invalid");
        Directory.CreateDirectory(dataDir);
        var settingsPath = Path.Combine(dataDir, JsonSettingsStore.SettingsFileName);
        const string invalidJson = "{ corrupt-json";
        File.WriteAllText(settingsPath, invalidJson, Encoding.UTF8);

        var (coordinator, theme, localization, hotkeys, registrar, _) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;
        SettingsPersistenceErrorEventArgs? reported = null;
        coordinator.PersistenceFailed += (_, e) => reported = e;

        coordinator.Initialize();

        Assert.NotNull(reported);
        Assert.Equal(SettingsPersistenceOperation.Load, reported!.Operation);
        Assert.IsType<SettingsFormatException>(reported.Exception);
        Assert.Equal(invalidJson, File.ReadAllText(settingsPath, Encoding.UTF8));
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(AppLanguage.English, localization.CurrentLanguage);
        Assert.Equal(F9, hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.Contains(F9, registrar.Registered.Values);
    }

    [Fact]
    public void Startup_WhenStorageInaccessible_ReportsErrorAndRegistersSafeF9Defaults()
    {
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new FakeHotkeyRegistrar();
        using var hotkeys = new HotkeyManager(registrar, new FakeAutomationController(), NullLogger<HotkeyManager>.Instance);
        var store = new ThrowingSettingsStore("settings.json", loadException: new IOException("Access denied."));
        using var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        SettingsPersistenceErrorEventArgs? reported = null;
        coordinator.PersistenceFailed += (_, e) => reported = e;

        coordinator.Initialize();

        Assert.NotNull(reported);
        Assert.Equal(SettingsPersistenceOperation.Load, reported!.Operation);
        Assert.IsType<IOException>(reported.Exception);
        Assert.Equal(F9, hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.Contains(F9, registrar.Registered.Values);
        Assert.Equal(0, store.SaveCalls);
    }

    [Fact]
    public async Task RuntimeChanges_ThemeLanguageAndValidHotkey_AutoSaveAndSurviveReload()
    {
        var dataDir = Path.Combine(_tempDir, "autosave");
        var (coordinator, theme, localization, hotkeys, _, store) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();

        theme.SetTheme(AppTheme.Dark);
        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.True(hotkeys.Assign(HotkeyAction.PauseResume, CtrlAltF6).Success);
        Assert.Equal(HotkeyError.CannotDisableEmergencyStop, hotkeys.SetEnabled(HotkeyAction.EmergencyStop, false).Error);

        await coordinator.FlushAsync();

        var reloaded = store.Load();
        Assert.Equal(AppTheme.Dark, reloaded.Theme);
        Assert.Equal(AppLanguage.Vietnamese, reloaded.Language);
        Assert.Equal(CtrlAltF6, reloaded.Hotkeys[HotkeyAction.PauseResume].Binding);
        Assert.True(reloaded.Hotkeys[HotkeyAction.EmergencyStop].Enabled);
        Assert.Equal(F9, reloaded.Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    [Fact]
    public async Task RuntimeChange_FailedHotkeyRegistration_DoesNotPersistFailedBinding()
    {
        var dataDir = Path.Combine(_tempDir, "failed-hotkey");
        var registrar = new FakeHotkeyRegistrar();
        registrar.Taken.Add(CtrlAltF6);
        var (coordinator, _, _, hotkeys, _, store) = CreateHarness(dataDir, registrar);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();
        Assert.True(hotkeys.Assign(HotkeyAction.PauseResume, CtrlF5).Success);
        await coordinator.FlushAsync();

        var result = hotkeys.Assign(HotkeyAction.PauseResume, CtrlAltF6);
        await coordinator.FlushAsync();

        Assert.False(result.Success);
        Assert.Equal(HotkeyError.RegistrationFailed, result.Error);
        var persisted = store.Load();
        Assert.Equal(CtrlF5, persisted.Hotkeys[HotkeyAction.PauseResume].Binding);
    }

    [Fact]
    public async Task RuntimeChanges_RapidConsecutiveUpdates_DoNotLoseEarlierChanges()
    {
        var dataDir = Path.Combine(_tempDir, "rapid");
        var (coordinator, theme, localization, hotkeys, _, store) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();

        theme.SetTheme(AppTheme.Dark);
        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.True(hotkeys.Assign(HotkeyAction.StartStop, CtrlF5).Success);

        await coordinator.FlushAsync();

        var persisted = store.Load();
        Assert.Equal(AppTheme.Dark, persisted.Theme);
        Assert.Equal(AppLanguage.Vietnamese, persisted.Language);
        Assert.Equal(CtrlF5, persisted.Hotkeys[HotkeyAction.StartStop].Binding);
        Assert.Equal(F9, persisted.Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    [Fact]
    public async Task RuntimeChange_WhenSaveFails_ReportsErrorAndKeepsRuntimeStateConsistent()
    {
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        var registrar = new FakeHotkeyRegistrar();
        using var hotkeys = new HotkeyManager(registrar, new FakeAutomationController(), NullLogger<HotkeyManager>.Instance);
        var store = new ThrowingSettingsStore("settings.json", saveException: new IOException("Disk full."));
        using var coordinator = new ApplicationSettingsCoordinator(store, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        SettingsPersistenceErrorEventArgs? reported = null;
        coordinator.PersistenceFailed += (_, e) => reported = e;

        coordinator.Initialize();
        theme.SetTheme(AppTheme.Dark);

        await coordinator.FlushAsync();

        Assert.NotNull(reported);
        Assert.Equal(SettingsPersistenceOperation.Save, reported!.Operation);
        Assert.IsType<IOException>(reported.Exception);
        Assert.Equal(AppTheme.Dark, theme.CurrentTheme);
        Assert.Equal(AppTheme.Dark, coordinator.CurrentSettings.Theme);
    }

    [Fact]
    public void RepeatedInitialize_DoesNotDuplicateHotkeyRegistrations()
    {
        var dataDir = Path.Combine(_tempDir, "reinit");
        var (coordinator, _, _, hotkeys, registrar, _) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();
        coordinator.Initialize();

        Assert.Equal(6, registrar.Registered.Count);
        Assert.Contains(F9, registrar.Registered.Values);
    }

    [Fact]
    public async Task ResetDefaultsAsync_RestoresDefaults_DoesNotOverwriteByPendingSave_AndLeavesMacrosAndDbUntouched()
    {
        var dataDir = Path.Combine(_tempDir, "reset-data");
        Directory.CreateDirectory(dataDir);
        var dbPath = Path.Combine(dataDir, "autoclicker.db");
        var macroPath = Path.Combine(dataDir, "macro1.json");
        File.WriteAllText(dbPath, "sqlite-data", Encoding.UTF8);
        File.WriteAllText(macroPath, "{\"Name\":\"KeepMe\"}", Encoding.UTF8);

        var (coordinator, theme, localization, hotkeys, registrar, store) = CreateHarness(dataDir);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();
        theme.SetTheme(AppTheme.Dark);
        localization.SetLanguage(AppLanguage.Vietnamese);
        Assert.True(hotkeys.Assign(HotkeyAction.StartStop, CtrlF5).Success);
        Assert.True(hotkeys.Assign(HotkeyAction.PauseResume, CtrlAltF6).Success);
        Assert.True(hotkeys.Assign(HotkeyAction.EmergencyStop, F12).Success);

        // Immediately reset without flushing the prior Dark/Vietnamese/custom-hotkey save first.
        var result = await coordinator.ResetDefaultsAsync();

        Assert.True(result.Succeeded);
        Assert.False(result.HasHotkeyFailures);
        Assert.False(result.PersistenceFailed);
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(AppLanguage.English, localization.CurrentLanguage);
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkOemPlus), hotkeys.Get(HotkeyAction.StartStop).Binding);
        Assert.Null(hotkeys.Get(HotkeyAction.PauseResume).Binding);
        Assert.Equal(F9, hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.True(hotkeys.Get(HotkeyAction.EmergencyStop).IsEnabled);
        Assert.Contains(F9, registrar.Registered.Values);

        var persisted = store.Load();
        Assert.Equal(AppTheme.Light, persisted.Theme);
        Assert.Equal(AppLanguage.English, persisted.Language);
        Assert.Equal(F9, persisted.Hotkeys[HotkeyAction.EmergencyStop].Binding);

        Assert.Equal("sqlite-data", File.ReadAllText(dbPath, Encoding.UTF8));
        Assert.Equal("{\"Name\":\"KeepMe\"}", File.ReadAllText(macroPath, Encoding.UTF8));
    }

    [Fact]
    public async Task ResetDefaultsAsync_WhenDefaultHotkeyFailsRegistration_ReportsFailureAndDoesNotPersistFailedBinding()
    {
        var dataDir = Path.Combine(_tempDir, "reset-hotkey-fail");
        var registrar = new FakeHotkeyRegistrar();
        var (coordinator, theme, localization, hotkeys, _, store) = CreateHarness(dataDir, registrar);
        using var _ = coordinator;
        using var __ = hotkeys;

        coordinator.Initialize();
        Assert.True(hotkeys.Assign(HotkeyAction.EmergencyStop, F12).Success);
        await coordinator.FlushAsync();

        registrar.Taken.Add(F9);
        var result = await coordinator.ResetDefaultsAsync();

        Assert.False(result.Succeeded);
        Assert.True(result.HasHotkeyFailures);
        Assert.False(result.CriticalEmergencyStopFailure);
        Assert.False(result.PersistenceFailed);
        Assert.Equal(AppTheme.Light, theme.CurrentTheme);
        Assert.Equal(AppLanguage.English, localization.CurrentLanguage);
        Assert.Equal(F12, hotkeys.Get(HotkeyAction.EmergencyStop).Binding);
        Assert.Equal(HotkeyStatus.Registered, hotkeys.Get(HotkeyAction.EmergencyStop).Status);
        Assert.Contains(F12, registrar.Registered.Values);
        Assert.Equal(F12, store.Load().Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }
}
