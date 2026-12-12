using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Macros;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class MacroTimelineAndLibraryTests : IDisposable
{
    private readonly string _tempDir;

    public MacroTimelineAndLibraryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerAppTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeHook : IInputHook
    {
        public bool IsInstalled { get; private set; }
        public event EventHandler<RawInputEvent>? InputReceived;
        public void Install(bool mouse, bool keyboard) => IsInstalled = true;
        public void Uninstall() => IsInstalled = false;
        public void Raise(RawInputEvent input) => InputReceived?.Invoke(this, input);
        public void Dispose() => Uninstall();
    }

    private sealed class BlockingClock : IAutomationClock
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TimeSpan Elapsed => TimeSpan.Zero;
        public async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            using var reg = cancellationToken.Register(() => Gate.TrySetCanceled(cancellationToken));
            await Gate.Task;
        }

        public IDisposable EnterHighResolution() => new Nop();
        private sealed class Nop : IDisposable { public void Dispose() { } }
    }

    private sealed class InstantClock : IAutomationClock
    {
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable EnterHighResolution() => new Nop();
        private sealed class Nop : IDisposable { public void Dispose() { } }
    }

    private sealed class FakeMouse : IMouseInput
    {
        public List<ScreenPoint> Moves { get; } = [];
        public ScreenPoint GetCursorPosition() => default;
        public void MoveTo(ScreenPoint position) => Moves.Add(position);
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
    }

    private sealed class FakeKeys : IKeyboardInput
    {
        public void KeyDown(int virtualKey, bool extended) { }
        public void KeyUp(int virtualKey, bool extended) { }
    }

    private sealed class FakeDialogService : IMacroDialogService
    {
        public string? OpenPath { get; set; }
        public string? SavePath { get; set; }
        public bool ConfirmResult { get; set; } = true;
        public int ConfirmCalls { get; private set; }

        public string? PickOpenJsonFile() => OpenPath;
        public string? PickSaveJsonFile(string defaultName) => SavePath;
        public bool Confirm(string title, string message)
        {
            ConfirmCalls++;
            return ConfirmResult;
        }
    }

    private sealed class CountingMacroStore : IMacroStore
    {
        private readonly InMemoryMacroStore _inner = new();

        public int ListSummariesCalls { get; private set; }
        public int LoadCalls { get; private set; }

        public event EventHandler? Changed
        {
            add => _inner.Changed += value;
            remove => _inner.Changed -= value;
        }

        public void ResetCounts()
        {
            ListSummariesCalls = 0;
            LoadCalls = 0;
        }

        public IReadOnlyList<MacroSummary> ListSummaries(string? search = null)
        {
            ListSummariesCalls++;
            return _inner.ListSummaries(search);
        }

        public IReadOnlyList<MacroDocument> List() => _inner.List();

        public StoredMacro? Load(Guid id)
        {
            LoadCalls++;
            return _inner.Load(id);
        }

        public StoredMacro Create(MacroDocument document) => _inner.Create(document);
        public StoredMacro Save(StoredMacro macro) => _inner.Save(macro);
        public StoredMacro SaveAs(Guid sourceId, string newName) => _inner.SaveAs(sourceId, newName);
        public StoredMacro Rename(Guid id, string newName) => _inner.Rename(id, newName);
        public StoredMacro Duplicate(Guid id, string? newName = null) => _inner.Duplicate(id, newName);
        public bool Delete(Guid id) => _inner.Delete(id);
        public bool ExistsByName(string name, Guid? excludeId = null) => _inner.ExistsByName(name, excludeId);
    }

    private static (MacroRecorderViewModel Vm, InMemoryMacroStore Store, FakeDialogService Dialogs, BlockingClock Clock, MacroPlayer Player) Create()
    {
        var clock = new BlockingClock();
        var store = new InMemoryMacroStore();
        var dialogs = new FakeDialogService();
        var player = new MacroPlayer(new FakeMouse(), new FakeKeys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(new FakeHook(), clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(
            recorder,
            player,
            store,
            new LocalizationService(),
            context: null,
            transfer: new MacroTransferService(),
            picker: null,
            dialogs: dialogs);
        return (vm, store, dialogs, clock, player);
    }

    [Fact]
    public void Timeline_add_edit_duplicate_reorder_delete_and_undo_redo_work_end_to_end()
    {
        var (vm, _, _, _, _) = Create();

        // Add a KeyDown action with extended key & modifiers
        vm.Timeline.ActionType = MacroActionType.KeyDown;
        vm.Timeline.DelayBeforeMsText = "50";
        vm.Timeline.VirtualKeyText = "38"; // VK_UP
        vm.Timeline.IsExtendedKey = true;
        vm.Timeline.ModControl = true;
        vm.Timeline.ModShift = true;
        Assert.True(vm.Timeline.AddActionCommand.CanExecute(null));
        vm.Timeline.AddActionCommand.Execute(null);

        // Add a MouseClick action
        vm.Timeline.ActionType = MacroActionType.MouseClick;
        vm.Timeline.DelayBeforeMsText = "100";
        vm.Timeline.UseCursorPosition = false;
        vm.Timeline.XText = "-200";
        vm.Timeline.YText = "300";
        vm.Timeline.Button = MouseButton.Right;
        vm.Timeline.DurationMsText = "40";
        vm.Timeline.AddActionCommand.Execute(null);

        Assert.Equal(2, vm.Timeline.Rows.Count);
        Assert.Equal(1, vm.Timeline.SelectedIndex);
        vm.Timeline.SelectedIndex = 0;

        // Edit row 0
        vm.Timeline.DelayBeforeMsText = "75";
        vm.Timeline.ApplyActionCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(75), vm.Timeline.Rows[0].Action.DelayBefore);

        // Undo restores original 50ms delay and extended/modifiers
        Assert.True(vm.Timeline.UndoCommand.CanExecute(null));
        vm.Timeline.UndoCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(50), vm.Timeline.Rows[0].Action.DelayBefore);
        Assert.True(vm.Timeline.Rows[0].Action.IsExtendedKey);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Shift, vm.Timeline.Rows[0].Action.Modifiers);

        // Redo reapplies 75ms
        Assert.True(vm.Timeline.RedoCommand.CanExecute(null));
        vm.Timeline.RedoCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(75), vm.Timeline.Rows[0].Action.DelayBefore);

        // Duplicate & MoveDown
        vm.Timeline.DuplicateActionCommand.Execute(null);
        Assert.Equal(3, vm.Timeline.Rows.Count);
        vm.Timeline.MoveDownCommand.Execute(null);
        Assert.Equal(3, vm.Timeline.Rows.Count);
    }

    [Fact]
    public void Library_save_saveAs_rename_duplicate_delete_and_import_export_respect_id_and_safety_rules()
    {
        var (vm, store, dialogs, _, player) = Create();

        vm.Timeline.ActionType = MacroActionType.Delay;
        vm.Timeline.DelayBeforeMsText = "120";
        vm.Timeline.AddActionCommand.Execute(null);

        vm.Library.MacroName = "Original";
        vm.Library.SaveMacroCommand.Execute(null);
        var originalId = vm.Timeline.MacroId;
        Assert.NotNull(originalId);

        // Rename keeps same ID
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == originalId);
        vm.Library.MacroName = "Renamed";
        vm.Library.RenameMacroCommand.Execute(null);
        Assert.Equal(originalId, vm.Timeline.MacroId);
        Assert.Equal("Renamed", store.Load(originalId.Value)!.Document.Name);

        // Save As creates new ID
        vm.Library.MacroName = "SavedCopy";
        vm.Library.SaveAsMacroCommand.Execute(null);
        var copyId = vm.Timeline.MacroId;
        Assert.NotNull(copyId);
        Assert.NotEqual(originalId, copyId);

        // Duplicate creates new ID
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == originalId);
        vm.Library.DuplicateMacroCommand.Execute(null);
        Assert.Equal(3, vm.Library.LibraryMacros.Count);

        // Delete cancels when user declines confirmation
        dialogs.ConfirmResult = false;
        vm.Library.DeleteMacroCommand.Execute(null);
        Assert.Equal(1, dialogs.ConfirmCalls);
        Assert.Equal(3, vm.Library.LibraryMacros.Count);

        // Export JSON then Import JSON with colliding name -> does NOT overwrite, does NOT auto-play
        var jsonPath = Path.Combine(_tempDir, "export.json");
        dialogs.SavePath = jsonPath;
        vm.Library.ExportJsonCommand.Execute(null);
        Assert.True(File.Exists(jsonPath));

        dialogs.OpenPath = jsonPath;
        vm.Library.ImportJsonCommand.Execute(null);
        Assert.Equal(AutomationState.Idle, player.State);
        Assert.Equal(4, vm.Library.LibraryMacros.Count);
        Assert.Contains(vm.Library.LibraryMacros, m => m.Name == "SavedCopy (Imported)");
    }

    [Fact]
    public async Task Playback_locks_timeline_and_library_mutations()
    {
        var (vm, _, _, clock, player) = Create();
        vm.Timeline.ActionType = MacroActionType.Delay;
        vm.Timeline.DelayBeforeMsText = "5000";
        vm.Timeline.AddActionCommand.Execute(null);

        vm.PlayCommand.Execute(null);
        Assert.True(vm.IsPlaybackActive);
        Assert.True(vm.Timeline.IsLocked);
        Assert.True(vm.Library.IsLocked);
        Assert.False(vm.Library.IsInteractive);
        Assert.False(vm.Timeline.AddActionCommand.CanExecute(null));
        Assert.False(vm.Library.SaveMacroCommand.CanExecute(null));
        Assert.False(vm.Library.DeleteMacroCommand.CanExecute(null));
        Assert.False(vm.Library.NewMacroCommand.CanExecute(null));

        player.Stop();
        clock.Gate.TrySetResult();
        await Task.Delay(50);

        Assert.False(vm.Library.IsLocked);
        Assert.True(vm.Library.IsInteractive);
    }

    [Fact]
    public void Library_search_load_new_and_recording_lock_work_through_Library_viewmodel()
    {
        var (vm, store, dialogs, _, _) = Create();

        store.Create(new MacroDocument
        {
            Name = "Alpha Macro",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(25) }]
        });
        store.Create(new MacroDocument
        {
            Name = "Beta Macro",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(50) }]
        });

        Assert.Equal(2, vm.Library.LibraryMacros.Count);

        vm.Library.SearchText = "alpha";
        Assert.Single(vm.Library.LibraryMacros);
        Assert.Equal("Alpha Macro", vm.Library.LibraryMacros[0].Name);

        // Load selected macro into Timeline
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros[0];
        vm.Library.LoadMacroCommand.Execute(null);
        Assert.Single(vm.Timeline.Rows);
        Assert.Equal("Alpha Macro", vm.Library.MacroName);

        // Make timeline dirty, then cancel NewMacro via dialog
        vm.Timeline.ActionType = MacroActionType.Delay;
        vm.Timeline.DelayBeforeMsText = "10";
        vm.Timeline.AddActionCommand.Execute(null);
        Assert.True(vm.Timeline.IsDirty);

        dialogs.ConfirmResult = false;
        vm.Library.NewMacroCommand.Execute(null);
        Assert.Equal(2, vm.Timeline.Rows.Count);

        // Recording locks both Library and Timeline
        vm.StartRecordingCommand.Execute(null);
        Assert.True(vm.IsRecordingActive);
        Assert.True(vm.Library.IsLocked);
        Assert.True(vm.Timeline.IsLocked);
        vm.StopRecordingCommand.Execute(null);
        Assert.False(vm.Library.IsLocked);
    }

    [Fact]
    public void SaveMacro_after_timeline_edit_updates_actions_and_preserves_MacroId()
    {
        var (vm, store, _, _, _) = Create();

        vm.Timeline.ActionType = MacroActionType.Delay;
        vm.Timeline.DelayBeforeMsText = "100";
        vm.Timeline.AddActionCommand.Execute(null);

        vm.Library.MacroName = "Persistent Macro";
        vm.Library.SaveMacroCommand.Execute(null);
        var originalId = vm.Timeline.MacroId;
        Assert.NotNull(originalId);
        Assert.Single(store.Load(originalId.Value)!.Document.Actions);

        // Modify Timeline actions and save again
        vm.Timeline.ActionType = MacroActionType.MouseMove;
        vm.Timeline.UseCursorPosition = false;
        vm.Timeline.XText = "150";
        vm.Timeline.YText = "250";
        vm.Timeline.DelayBeforeMsText = "25";
        vm.Timeline.AddActionCommand.Execute(null);

        Assert.True(vm.Library.SaveMacroCommand.CanExecute(null));
        vm.Library.SaveMacroCommand.Execute(null);

        Assert.Equal(originalId, vm.Timeline.MacroId);
        var reloaded = store.Load(originalId.Value);
        Assert.NotNull(reloaded);
        Assert.Equal(2, reloaded.Document.Actions.Count);
        Assert.Equal(MacroActionType.MouseMove, reloaded.Document.Actions[1].Type);
        Assert.Equal(new ScreenPoint(150, 250), reloaded.Document.Actions[1].Position);
    }

    [Fact]
    public void SaveMacro_from_latest_recording_creates_stored_macro_without_timeline_edit()
    {
        var hook = new FakeHook();
        var clock = new BlockingClock();
        var store = new InMemoryMacroStore();
        var dialogs = new FakeDialogService();
        var player = new MacroPlayer(new FakeMouse(), new FakeKeys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(
            recorder,
            player,
            store,
            new LocalizationService(),
            context: null,
            transfer: new MacroTransferService(),
            picker: null,
            dialogs: dialogs);

        vm.StartRecordingCommand.Execute(null);
        hook.Raise(new RawInputEvent(RawInputKind.MouseDown, TimeSpan.FromMilliseconds(10), new ScreenPoint(50, 60), MouseButton.Left));
        hook.Raise(new RawInputEvent(RawInputKind.MouseUp, TimeSpan.FromMilliseconds(30), new ScreenPoint(50, 60), MouseButton.Left));
        vm.StopRecordingCommand.Execute(null);

        Assert.Null(vm.Timeline.MacroId);
        Assert.True(vm.Library.SaveMacroCommand.CanExecute(null));

        vm.Library.MacroName = "Recorded Clip";
        vm.Library.SaveMacroCommand.Execute(null);

        Assert.NotNull(vm.Timeline.MacroId);
        var stored = store.Load(vm.Timeline.MacroId.Value);
        Assert.NotNull(stored);
        Assert.Equal("Recorded Clip", stored.Document.Name);
        Assert.Single(stored.Document.Actions);
        Assert.Equal(MacroActionType.MouseClick, stored.Document.Actions[0].Type);
    }

    [Fact]
    public void LoadMacro_with_dirty_timeline_respects_discard_confirmation()
    {
        var (vm, store, dialogs, _, _) = Create();

        var first = store.Create(new MacroDocument
        {
            Name = "First",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(100) }]
        });
        var second = store.Create(new MacroDocument
        {
            Name = "Second",
            Actions =
            [
                new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(200) },
                new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(300) }
            ]
        });

        // Load First and dirty its Timeline
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == first.Id);
        vm.Library.LoadMacroCommand.Execute(null);
        Assert.Equal(first.Id, vm.Timeline.MacroId);

        vm.Timeline.ActionType = MacroActionType.Delay;
        vm.Timeline.DelayBeforeMsText = "50";
        vm.Timeline.AddActionCommand.Execute(null);
        Assert.True(vm.Timeline.IsDirty);
        Assert.Equal(2, vm.Timeline.Rows.Count);

        // ConfirmResult = false: Load is cancelled, Timeline remains on First with 2 rows
        dialogs.ConfirmResult = false;
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == second.Id);
        vm.Library.LoadMacroCommand.Execute(null);
        Assert.Equal(1, dialogs.ConfirmCalls);
        Assert.Equal(first.Id, vm.Timeline.MacroId);
        Assert.Equal(2, vm.Timeline.Rows.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(100), vm.Timeline.Rows[0].Action.DelayBefore);

        // ConfirmResult = true: Load proceeds and Second becomes active
        dialogs.ConfirmResult = true;
        vm.Library.LoadMacroCommand.Execute(null);
        Assert.Equal(2, dialogs.ConfirmCalls);
        Assert.Equal(second.Id, vm.Timeline.MacroId);
        Assert.False(vm.Timeline.IsDirty);
        Assert.Equal(2, vm.Timeline.Rows.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(200), vm.Timeline.Rows[0].Action.DelayBefore);
    }

    [Fact]
    public void DeleteMacro_on_currently_loaded_macro_removes_from_store_and_resets_timeline()
    {
        var (vm, store, dialogs, _, _) = Create();

        var created = store.Create(new MacroDocument
        {
            Name = "ToDelete",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(150) }]
        });

        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == created.Id);
        vm.Library.LoadMacroCommand.Execute(null);
        Assert.Equal(created.Id, vm.Timeline.MacroId);
        Assert.Single(vm.Timeline.Rows);

        dialogs.ConfirmResult = true;
        vm.Library.DeleteMacroCommand.Execute(null);

        Assert.Equal(1, dialogs.ConfirmCalls);
        Assert.Null(store.Load(created.Id));
        Assert.Empty(vm.Library.LibraryMacros);
        Assert.Null(vm.Timeline.MacroId);
        Assert.Empty(vm.Timeline.Rows);
        Assert.False(vm.Timeline.IsDirty);
    }

    [Fact]
    public async Task Playback_after_importing_multiple_macros_always_executes_selected_macro()
    {
        var mouse = new FakeMouse();
        var clock = new InstantClock();
        var store = new InMemoryMacroStore();
        var dialogs = new FakeDialogService();
        var player = new MacroPlayer(mouse, new FakeKeys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(new FakeHook(), clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(
            recorder,
            player,
            store,
            new LocalizationService(),
            context: null,
            transfer: new MacroTransferService(),
            picker: null,
            dialogs: dialogs);

        var pointA = new ScreenPoint(111, 222);
        var pointB = new ScreenPoint(777, 888);
        var pathA = Path.Combine(_tempDir, "macroA.json");
        var pathB = Path.Combine(_tempDir, "macroB.json");
        File.WriteAllText(pathA, MacroSerializer.Serialize(new MacroDocument
        {
            Name = "Macro A",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = pointA }]
        }));
        File.WriteAllText(pathB, MacroSerializer.Serialize(new MacroDocument
        {
            Name = "Macro B",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = pointB }]
        }));

        // 1. Import Macro A, select it, and play -> executes A
        dialogs.OpenPath = pathA;
        vm.Library.ImportJsonCommand.Execute(null);
        var idA = store.ListSummaries().Single(m => m.Name == "Macro A").Id;
        vm.SelectedMacro = vm.Macros.Single(m => m.Id == idA);
        vm.PlayCommand.Execute(null);
        await WaitForIdleAsync(player);
        Assert.Equal([pointA], mouse.Moves);

        // 2. Import Macro B -> SelectedMacro remains on Macro A (does not silently hijack selection)
        dialogs.OpenPath = pathB;
        vm.Library.ImportJsonCommand.Execute(null);
        var idB = store.ListSummaries().Single(m => m.Name == "Macro B").Id;
        Assert.Equal(idA, vm.SelectedMacro?.Id);

        // 3. Select and play Macro B -> executes B
        mouse.Moves.Clear();
        vm.SelectedMacro = vm.Macros.Single(m => m.Id == idB);
        vm.PlayCommand.Execute(null);
        await WaitForIdleAsync(player);
        Assert.Equal([pointB], mouse.Moves);

        // 4. Select Macro A again in Playback ComboBox while Timeline still holds Macro B -> executes A!
        mouse.Moves.Clear();
        vm.SelectedMacro = vm.Macros.Single(m => m.Id == idA);
        Assert.Equal(idB, vm.Timeline.MacroId);
        vm.PlayCommand.Execute(null);
        await WaitForIdleAsync(player);
        Assert.Equal([pointA], mouse.Moves);
    }

    [Fact]
    public async Task RebuildMacros_preserves_selected_macro_by_stable_id_without_stale_reference()
    {
        var mouse = new FakeMouse();
        var clock = new InstantClock();
        var store = new InMemoryMacroStore();
        var player = new MacroPlayer(mouse, new FakeKeys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(new FakeHook(), clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(recorder, player, store, new LocalizationService(), context: null);

        var macroA = store.Create(new MacroDocument
        {
            Name = "Alpha",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(10, 20) }]
        });
        var macroB = store.Create(new MacroDocument
        {
            Name = "Beta",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(30, 40) }]
        });

        vm.SelectedMacro = vm.Macros.Single(m => m.Id == macroA.Id);

        // Update macroA in store and rename it -> triggers store.Changed -> RebuildMacros()
        var updatedPoint = new ScreenPoint(99, 88);
        store.Save(new StoredMacro(macroA.Id, new MacroDocument
        {
            Name = "Alpha Renamed",
            CreatedUtc = macroA.Document.CreatedUtc,
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = updatedPoint }]
        }, DateTimeOffset.UtcNow));

        Assert.Equal(macroA.Id, vm.SelectedMacro?.Id);
        Assert.NotEqual(macroB.Id, vm.SelectedMacro?.Id);

        vm.PlayCommand.Execute(null);
        await WaitForIdleAsync(player);
        Assert.Equal([updatedPoint], mouse.Moves);
    }

    private static async Task WaitForIdleAsync(MacroPlayer player)
    {
        for (var i = 0; i < 50 && player.State is AutomationState.Running or AutomationState.Paused; i++)
        {
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task RebuildMacros_uses_ListSummaries_and_loads_full_document_only_on_demand_for_playback()
    {
        var store = new CountingMacroStore();
        var m1 = store.Create(new MacroDocument
        {
            Name = "One",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(11, 22) }]
        });
        var m2 = store.Create(new MacroDocument
        {
            Name = "Two",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(33, 44) }]
        });
        var m3 = store.Create(new MacroDocument
        {
            Name = "Three",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(55, 66) }]
        });

        store.ResetCounts();

        var mouse = new FakeMouse();
        var clock = new InstantClock();
        var player = new MacroPlayer(mouse, new FakeKeys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(new FakeHook(), clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(recorder, player, store, new LocalizationService(), context: null);

        // Construction rebuilt Macros + Library using ListSummaries() with ZERO Load() calls.
        Assert.True(store.ListSummariesCalls >= 1);
        Assert.Equal(0, store.LoadCalls);
        Assert.Equal(3, vm.Macros.Count);
        Assert.Contains(vm.Macros, o => o.Id == m1.Id && o.Label == "One (1)" && o.Document is null);

        // Adding another macro triggers rebuild without calling Load().
        store.ResetCounts();
        var m4 = store.Create(new MacroDocument
        {
            Name = "Four",
            Actions = [new MacroAction { Type = MacroActionType.MouseMove, Position = new ScreenPoint(77, 88) }]
        });
        Assert.Equal(0, store.LoadCalls);
        Assert.Equal(4, vm.Macros.Count);

        // Selecting m2 and pressing Play loads ONLY m2 on demand.
        store.ResetCounts();
        vm.SelectedMacro = vm.Macros.Single(o => o.Id == m2.Id);
        vm.PlayCommand.Execute(null);
        await WaitForIdleAsync(player);

        Assert.Equal(1, store.LoadCalls);
        Assert.Equal([new ScreenPoint(33, 44)], mouse.Moves);
    }

    [Fact]
    public void Deleted_selected_macro_and_empty_library_are_handled_safely()
    {
        var (vm, store, dialogs, _, _) = Create();

        Assert.Empty(vm.Macros);
        Assert.Null(vm.SelectedMacro);
        Assert.False(vm.CanPlay);

        var created = store.Create(new MacroDocument
        {
            Name = "Ephemeral",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(20) }]
        });

        vm.SelectedMacro = vm.Macros.Single(m => m.Id == created.Id);
        Assert.True(vm.CanPlay);

        dialogs.ConfirmResult = true;
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == created.Id);
        vm.Library.DeleteMacroCommand.Execute(null);

        Assert.Empty(vm.Macros);
        Assert.Null(vm.SelectedMacro);
        Assert.False(vm.CanPlay);
    }

    [Fact]
    public void Switching_playback_selection_or_rebuilding_library_preserves_dirty_timeline()
    {
        var (vm, store, _, _, _) = Create();

        var macroA = store.Create(new MacroDocument
        {
            Name = "Macro A",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(100) }]
        });
        var macroB = store.Create(new MacroDocument
        {
            Name = "Macro B",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(200) }]
        });

        // Load Macro A into Timeline and make unsaved edits
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == macroA.Id);
        vm.Library.LoadMacroCommand.Execute(null);
        vm.Timeline.ActionType = MacroActionType.MouseMove;
        vm.Timeline.UseCursorPosition = false;
        vm.Timeline.XText = "42";
        vm.Timeline.YText = "84";
        vm.Timeline.AddActionCommand.Execute(null);
        Assert.True(vm.Timeline.IsDirty);
        Assert.Equal(2, vm.Timeline.Rows.Count);

        // Switching Playback ComboBox and Library selection must NOT discard dirty Timeline
        vm.SelectedMacro = vm.Macros.Single(m => m.Id == macroB.Id);
        vm.Library.SelectedLibraryMacro = vm.Library.LibraryMacros.Single(m => m.Id == macroB.Id);

        // Rebuilding the library via store change must NOT discard dirty Timeline
        store.Create(new MacroDocument
        {
            Name = "Macro C",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(300) }]
        });

        Assert.True(vm.Timeline.IsDirty);
        Assert.Equal(macroA.Id, vm.Timeline.MacroId);
        Assert.Equal(2, vm.Timeline.Rows.Count);
        Assert.Equal(new ScreenPoint(42, 84), vm.Timeline.Rows[1].Action.Position);
    }
}
