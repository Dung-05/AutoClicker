using System.IO;
using System.Text;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using AutoClicker.Core.Profiles;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class PersistenceRecoveryIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public PersistenceRecoveryIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage72Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dir, bool isPortable = false) : IStoragePathProvider
    {
        public bool IsPortable => isPortable;
        public string DataDirectory => dir;
        public string GetDatabasePath()
        {
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "autoclicker.db");
        }
    }

    private sealed class FakeThemeService : IThemeService
    {
        public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;
        public event EventHandler? ThemeChanged;
        public void SetTheme(AppTheme theme)
        {
            if (CurrentTheme != theme)
            {
                CurrentTheme = theme;
                ThemeChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private sealed class StubClickEngine : IAutoClickEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public ClickStatistics GetStatistics() => default!;
        public Task StartAsync(ClickSettings settings) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public void Dispose() { }
    }

    private sealed class StubSequenceEngine : ISequenceEngine
    {
        public AutomationState State => AutomationState.Idle;
        public string? LastError => null;
#pragma warning disable CS0067
        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;
#pragma warning restore CS0067
        public SequenceProgress GetProgress() => default!;
        public Task StartAsync(SequenceRunSettings settings) => Task.CompletedTask;
        public bool Pause() => false;
        public bool Resume() => false;
        public bool Stop() => false;
        public void Dispose() { }
    }

    private sealed class StubMouseInput : IMouseInput
    {
        public ScreenPoint GetCursorPosition() => new(0, 0);
        public void MoveTo(ScreenPoint point) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
    }

    private sealed class StubScreenInfo : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class StubPicker : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult<ScreenPoint?>(null);
    }

    private sealed class StubPreview : IPositionPreview
    {
        public Task ShowAsync(ScreenPoint point, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubRegistrar : IHotkeyRegistrar
    {
#pragma warning disable CS0067
        public event EventHandler<int>? HotkeyPressed;
#pragma warning restore CS0067
        public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) => HotkeyRegistrationResult.Ok;
        public bool Unregister(int id) => true;
        public void Dispose() { }
    }

    private sealed class StubController : IAutomationController
    {
        public bool IsEmergencyStopInProgress => false;
#pragma warning disable CS0067
        public event EventHandler<AutomationNotice>? NoticePublished;
#pragma warning restore CS0067
        public ControlOutcome ToggleStartStop() => ControlOutcome.NothingActive;
        public ControlOutcome TogglePauseResume() => ControlOutcome.NothingActive;
        public Task<AutomationNotice> EmergencyStopAsync() => Task.FromResult(new AutomationNotice(ControlOutcome.EmergencyStopped));
    }

    private sealed class StubReleaser : IHeldInputReleaser
    {
        public bool HasHeldInputs => false;
        public int ReleaseAll() => 0;
    }

    private sealed class FakeInputHook : IInputHook
    {
        public bool IsInstalled { get; private set; }
        public event EventHandler<RawInputEvent>? InputReceived;
        public void Install(bool mouse, bool keyboard) => IsInstalled = true;
        public void Uninstall() => IsInstalled = false;
        public void Emit(RawInputEvent ev) => InputReceived?.Invoke(this, ev);
        public void Dispose() => Uninstall();
    }

    private sealed class FakeClock : IAutomationClock
    {
        private sealed class NoopScope : IDisposable { public void Dispose() { } }
        public TimeSpan Elapsed { get; set; } = TimeSpan.Zero;
        public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable EnterHighResolution() => new NoopScope();
    }

    [Fact]
    public void SqliteMacroStore_CrudAllActionTypesAndEmptyBoundary_SurvivesRestart()
    {
        var dbDir = Path.Combine(_tempDir, "sqlite-crud");
        var provider = new TestPathProvider(dbDir);
        var store1 = new SqliteMacroStore(provider);

        Assert.Equal(SqliteMacroStore.CurrentSchemaVersion, store1.GetSchemaVersion());
        Assert.True(File.Exists(provider.GetDatabasePath()));

        var allActionsDoc = new MacroDocument
        {
            Name = "AllActions",
            Actions =
            [
                new MacroAction { Type = MacroActionType.MouseMove, DelayBefore = TimeSpan.FromMilliseconds(10), Position = new ScreenPoint(100, 200) },
                new MacroAction { Type = MacroActionType.MouseDown, DelayBefore = TimeSpan.FromMilliseconds(20), Position = new ScreenPoint(100, 200), Button = MouseButton.Left },
                new MacroAction { Type = MacroActionType.MouseUp, DelayBefore = TimeSpan.FromMilliseconds(30), Position = new ScreenPoint(100, 200), Button = MouseButton.Left },
                new MacroAction { Type = MacroActionType.MouseClick, DelayBefore = TimeSpan.FromMilliseconds(40), Position = new ScreenPoint(300, 400), Button = MouseButton.Right, Duration = TimeSpan.FromMilliseconds(15) },
                new MacroAction { Type = MacroActionType.KeyDown, DelayBefore = TimeSpan.FromMilliseconds(50), VirtualKey = 0x41, IsExtendedKey = false },
                new MacroAction { Type = MacroActionType.KeyUp, DelayBefore = TimeSpan.FromMilliseconds(60), VirtualKey = 0x41, IsExtendedKey = false },
                new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(75) }
            ]
        };
        var emptyDoc = new MacroDocument { Name = "EmptyBoundary", Actions = [] };
        var deleteDoc = new MacroDocument
        {
            Name = "ToDelete",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(5) }]
        };

        var savedAll = store1.Create(allActionsDoc);
        var savedEmpty = store1.Create(emptyDoc);
        var savedDelete = store1.Create(deleteDoc);

        // Update existing macro & delete another
        var updatedAll = savedAll with
        {
            Document = new MacroDocument
            {
                Name = "AllActionsUpdated",
                CreatedUtc = savedAll.Document.CreatedUtc,
                Actions = [.. savedAll.Document.Actions, new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(99) }]
            }
        };
        store1.Save(updatedAll);
        Assert.True(store1.Delete(savedDelete.Id));

        // Reconstruct store on same DB and verify all persisted state
        var store2 = new SqliteMacroStore(provider);
        Assert.Equal(SqliteMacroStore.CurrentSchemaVersion, store2.GetSchemaVersion());
        Assert.Null(store2.Load(savedDelete.Id));

        var reloadedEmpty = store2.Load(savedEmpty.Id);
        Assert.NotNull(reloadedEmpty);
        Assert.Empty(reloadedEmpty!.Document.Actions);

        var reloadedAll = store2.Load(savedAll.Id);
        Assert.NotNull(reloadedAll);
        Assert.Equal("AllActionsUpdated", reloadedAll!.Document.Name);
        Assert.Equal(8, reloadedAll.Document.Actions.Count);
        Assert.Equal(MacroActionType.MouseMove, reloadedAll.Document.Actions[0].Type);
        Assert.Equal(new ScreenPoint(300, 400), reloadedAll.Document.Actions[3].Position);
        Assert.Equal(MouseButton.Right, reloadedAll.Document.Actions[3].Button);
        Assert.Equal(TimeSpan.FromMilliseconds(15), reloadedAll.Document.Actions[3].Duration);
        Assert.Equal(0x41, reloadedAll.Document.Actions[4].VirtualKey);
        Assert.Equal(TimeSpan.FromMilliseconds(99), reloadedAll.Document.Actions[7].DelayBefore);
    }

    [Fact]
    public void MacroRecorder_TimelineUndoRedo_RestartAndJsonV1ImportExport_WorksAndRejectsInvalid()
    {
        var dbDir1 = Path.Combine(_tempDir, "macro-workflow-1");
        var dbDir2 = Path.Combine(_tempDir, "macro-workflow-2");
        var hook = new FakeInputHook();
        var clock = new FakeClock();
        using var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance);

        recorder.Start(new RecordingOptions { RecordMouse = true, RecordKeyboard = true, KeyboardAcknowledged = true, RecordMovement = false });
        clock.Elapsed = TimeSpan.FromMilliseconds(50);
        hook.Emit(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(50), new ScreenPoint(120, 240), MouseButton.Left));
        clock.Elapsed = TimeSpan.FromMilliseconds(120);
        hook.Emit(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(120), new ScreenPoint(120, 240), MouseButton.Left));
        clock.Elapsed = TimeSpan.FromMilliseconds(200);
        hook.Emit(new RawInputEvent(RawInputKind.KeyDown, TimeSpan.FromMilliseconds(200), VirtualKey: 0x42));
        clock.Elapsed = TimeSpan.FromMilliseconds(250);
        hook.Emit(new RawInputEvent(RawInputKind.KeyUp, TimeSpan.FromMilliseconds(250), VirtualKey: 0x42));

        var recorded = recorder.Stop();
        Assert.NotNull(recorded);
        Assert.True(recorded!.Actions.Count >= 3);

        var store1 = new SqliteMacroStore(new TestPathProvider(dbDir1));
        var saved = store1.Create(new MacroDocument
        {
            Name = "RecordedMacro",
            CreatedUtc = recorded.CreatedUtc,
            Actions = recorded.Actions
        });

        // Reconstruct store and edit via MacroTimelineEditor with Undo/Redo
        var store2 = new SqliteMacroStore(new TestPathProvider(dbDir1));
        var reloaded = store2.Load(saved.Id)!;
        var editor = new MacroTimelineEditor();
        editor.Load(reloaded);
        var originalCount = editor.Actions.Count;

        editor.AddAction(new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(500) }, insertIndex: 0);
        Assert.Equal(originalCount + 1, editor.Actions.Count);
        Assert.True(editor.CanUndo);

        Assert.True(editor.Undo());
        Assert.Equal(originalCount, editor.Actions.Count);
        Assert.True(editor.CanRedo);

        Assert.True(editor.Redo());
        Assert.Equal(originalCount + 1, editor.Actions.Count);

        var editedDoc = editor.ToDocument();
        store2.Save(reloaded with { Document = editedDoc });

        // Restart & reload modified document
        var store3 = new SqliteMacroStore(new TestPathProvider(dbDir1));
        var afterRestart = store3.Load(saved.Id)!;
        Assert.Equal(editedDoc.Actions.Count, afterRestart.Document.Actions.Count);
        Assert.Equal(MacroActionType.Delay, afterRestart.Document.Actions[0].Type);
        Assert.Equal(TimeSpan.FromMilliseconds(500), afterRestart.Document.Actions[0].DelayBefore);

        // Export JSON v1 and import into fresh library
        var transfer = new MacroTransferService();
        var json = transfer.ExportJson(afterRestart.Document);
        var importedDoc = transfer.ParseAndValidateImport(json);
        var freshStore = new SqliteMacroStore(new TestPathProvider(dbDir2));
        var importedSaved = freshStore.Create(importedDoc);

        Assert.Equal(afterRestart.Document.Actions.Count, importedSaved.Document.Actions.Count);
        Assert.Equal(afterRestart.Document.Actions, importedSaved.Document.Actions);

        // Invalid JSON, unsupported version, and invalid action data rejected cleanly
        Assert.Throws<MacroFormatException>(() => transfer.ParseAndValidateImport("{corrupt-json"));
        Assert.Throws<MacroFormatException>(() => transfer.ParseAndValidateImport("""{"Version":99,"Name":"Bad","Actions":[]}"""));
        Assert.Throws<MacroFormatException>(() => transfer.ParseAndValidateImport("""{"Version":1,"Name":"Bad","Actions":[{"Type":"Delay","DelayBefore":"-00:00:01"}]}"""));
    }

    [Fact]
    public async Task ProfilePersistence_CorruptIndexSiblingAndMismatchedId_PreservesCorruptAndRecoversValid()
    {
        var dataDir = Path.Combine(_tempDir, "profile-recovery");
        var provider = new TestPathProvider(dataDir);
        var store = new JsonProfileStore(provider);

        var p1 = AutomationProfile.CreateDefault("Alpha", new DateTimeOffset(2026, 12, 12, 1, 0, 0, TimeSpan.Zero));
        var p2 = AutomationProfile.CreateDefault("Beta", new DateTimeOffset(2026, 12, 12, 2, 0, 0, TimeSpan.Zero));
        store.SaveProfile(p1);
        store.SaveProfile(p2);

        // Corrupt index.json + corrupt sibling file + mismatched embedded ID file
        var corruptSiblingPath = store.GetProfilePath(Guid.NewGuid());
        File.WriteAllText(corruptSiblingPath, "{not-valid-json", Encoding.UTF8);
        var mismatchedId = Guid.NewGuid();
        var mismatchedJson = ProfileSerializer.Serialize(p1);
        var mismatchedPath = store.GetProfilePath(mismatchedId);
        File.WriteAllText(mismatchedPath, mismatchedJson, Encoding.UTF8);
        File.WriteAllText(store.IndexPath, "{corrupt-index", Encoding.UTF8);

        var gate = new AutomationSessionGate();
        var localization = new LocalizationService();
        var theme = new FakeThemeService();
        using var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        using var settingsCoord = new ApplicationSettingsCoordinator(new JsonSettingsStore(provider), theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoord.Initialize();
        using var dashboard = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), localization, gate: gate);
        using var advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
        using var profileCoord = new ProfileCoordinator(store, gate, [new StubReleaser()], dashboard, advanced, settingsCoord, NullLogger<ProfileCoordinator>.Instance);
        profileCoord.Initialize();

        Assert.Equal(2, profileCoord.Profiles.Count);
        Assert.Equal(p1.Id, profileCoord.ActiveProfileId);
        Assert.Equal("{not-valid-json", File.ReadAllText(corruptSiblingPath, Encoding.UTF8));
        Assert.Equal(mismatchedJson, File.ReadAllText(mismatchedPath, Encoding.UTF8));
        Assert.Equal(p1.Id, store.LoadIndex()!.ActiveProfileId);

        await settingsCoord.FlushAsync();
        await profileCoord.FlushAsync();
    }

    [Fact]
    public async Task SettingsPersistence_RestartCorruptFallbackAndMandatoryF9_WorksSafely()
    {
        var dataDir = Path.Combine(_tempDir, "settings-recovery");
        var provider = new TestPathProvider(dataDir);
        var store = new JsonSettingsStore(provider);
        var theme = new FakeThemeService();
        var localization = new LocalizationService();
        using var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);

        using (var coord1 = new ApplicationSettingsCoordinator(store, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance))
        {
            coord1.Initialize();
            theme.SetTheme(AppTheme.Dark);
            localization.SetLanguage(AppLanguage.Vietnamese);
            await coord1.FlushAsync();
        }

        // Restart coordinator and verify persistence + F9 mandatory
        var theme2 = new FakeThemeService();
        var loc2 = new LocalizationService();
        using (var coord2 = new ApplicationSettingsCoordinator(store, theme2, loc2, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance))
        {
            coord2.Initialize();
            Assert.Equal(AppTheme.Dark, theme2.CurrentTheme);
            Assert.Equal(AppLanguage.Vietnamese, loc2.CurrentLanguage);
            Assert.Equal(HotkeyDefaults.VkF9, hotkeys.Get(HotkeyAction.EmergencyStop).Binding!.Value.VirtualKey);
            await coord2.FlushAsync();
        }

        // Corrupt settings.json triggers safe fallback while preserving original corrupt file
        File.WriteAllText(store.SettingsPath, "{corrupt-settings", Encoding.UTF8);
        var theme3 = new FakeThemeService();
        var loc3 = new LocalizationService();
        using var coord3 = new ApplicationSettingsCoordinator(store, theme3, loc3, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
        coord3.Initialize();
        Assert.Equal(AppTheme.Light, theme3.CurrentTheme);
        Assert.Equal(AppLanguage.English, loc3.CurrentLanguage);
        Assert.Equal("{corrupt-settings", File.ReadAllText(store.SettingsPath, Encoding.UTF8));
        await coord3.FlushAsync();
    }

    [Fact]
    public async Task CrossStoreRestart_ProfilesSettingsAndMacros_SurviveRestartIndependently()
    {
        var dataDir = Path.Combine(_tempDir, "cross-store");
        var provider = new TestPathProvider(dataDir, isPortable: true);

        Guid secondProfileId;
        Guid savedMacroId;

        {
            var profileStore = new JsonProfileStore(provider);
            var settingsStore = new JsonSettingsStore(provider);
            var macroStore = new SqliteMacroStore(provider);
            var theme = new FakeThemeService();
            var localization = new LocalizationService();
            var gate = new AutomationSessionGate();
            using var hotkeys = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
            using var settingsCoord = new ApplicationSettingsCoordinator(settingsStore, theme, localization, hotkeys, NullLogger<ApplicationSettingsCoordinator>.Instance);
            settingsCoord.Initialize();

            using var dashboard = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), localization, gate: gate);
            using var advanced = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization, gate);
            using var profileCoord = new ProfileCoordinator(profileStore, gate, [new StubReleaser()], dashboard, advanced, settingsCoord, NullLogger<ProfileCoordinator>.Instance);
            profileCoord.Initialize();

            var created = await profileCoord.CreateProfileAsync("Raid");
            Assert.True(created.Succeeded);
            secondProfileId = created.Profile!.Id;
            dashboard.Milliseconds = "450";
            advanced.SelectedRepeat = RepeatMode.Infinite;
            theme.SetTheme(AppTheme.Dark);
            localization.SetLanguage(AppLanguage.Vietnamese);

            savedMacroId = macroStore.Create(new MacroDocument
            {
                Name = "CrossStoreMacro",
                Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(250) }]
            }).Id;

            await settingsCoord.FlushAsync();
            await profileCoord.FlushAsync();
        }

        // Reconstruct all stores & coordinators on same root
        var profileStore2 = new JsonProfileStore(provider);
        var settingsStore2 = new JsonSettingsStore(provider);
        var macroStore2 = new SqliteMacroStore(provider);
        var theme2 = new FakeThemeService();
        var localization2 = new LocalizationService();
        var gate2 = new AutomationSessionGate();
        using var hotkeys2 = new HotkeyManager(new StubRegistrar(), new StubController(), NullLogger<HotkeyManager>.Instance);
        using var settingsCoord2 = new ApplicationSettingsCoordinator(settingsStore2, theme2, localization2, hotkeys2, NullLogger<ApplicationSettingsCoordinator>.Instance);
        settingsCoord2.Initialize();

        using var dashboard2 = new DashboardViewModel(new StubClickEngine(), new StubMouseInput(), new StubScreenInfo(), new StubPicker(), localization2, gate: gate2);
        using var advanced2 = new AdvancedViewModel(new StubSequenceEngine(), new StubScreenInfo(), new StubPicker(), new StubPreview(), localization2, gate2);
        using var profileCoord2 = new ProfileCoordinator(profileStore2, gate2, [new StubReleaser()], dashboard2, advanced2, settingsCoord2, NullLogger<ProfileCoordinator>.Instance);
        profileCoord2.Initialize();

        Assert.Equal(secondProfileId, profileCoord2.ActiveProfileId);
        Assert.Equal(2, profileCoord2.Profiles.Count);
        Assert.Equal("450", dashboard2.Milliseconds);
        Assert.Equal(RepeatMode.Infinite, advanced2.SelectedRepeat);
        Assert.Equal(AppTheme.Dark, theme2.CurrentTheme);
        Assert.Equal(AppLanguage.Vietnamese, localization2.CurrentLanguage);

        var reloadedMacro = macroStore2.Load(savedMacroId);
        Assert.NotNull(reloadedMacro);
        Assert.Equal("CrossStoreMacro", reloadedMacro!.Document.Name);
        Assert.Single(reloadedMacro.Document.Actions);

        await settingsCoord2.FlushAsync();
        await profileCoord2.FlushAsync();
    }
}
