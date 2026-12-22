using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.App.Tests;

public sealed class MacroRecorderViewModelTests
{
    private sealed class Hook : IInputHook
    {
        public bool IsInstalled { get; private set; }

        public int Installs { get; private set; }

#pragma warning disable CS0067
        public event EventHandler<RawInputEvent>? InputReceived;
#pragma warning restore CS0067

        public void Install(bool mouse, bool keyboard)
        {
            IsInstalled = true;
            Installs++;
        }

        public void Uninstall() => IsInstalled = false;

        public void Dispose() => Uninstall();
    }

    private sealed class Clock : IAutomationClock
    {
        public TimeSpan Elapsed => TimeSpan.Zero;

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;

        public IDisposable EnterHighResolution() => new Nop();

        private sealed class Nop : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class Mouse : IMouseInput
    {
        public ScreenPoint GetCursorPosition() => default;

        public void MoveTo(ScreenPoint position)
        {
        }

        public void ButtonDown(MouseButton button)
        {
        }

        public void ButtonUp(MouseButton button)
        {
        }
    }

    private sealed class Keys : IKeyboardInput
    {
        public void KeyDown(int virtualKey, bool extended)
        {
        }

        public void KeyUp(int virtualKey, bool extended)
        {
        }
    }

    private static (MacroRecorderViewModel Vm, Hook Hook) Create()
    {
        var hook = new Hook();
        var clock = new Clock();
        var vm = new MacroRecorderViewModel(
            new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance),
            new MacroPlayer(new Mouse(), new Keys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance),
            new InMemoryMacroStore(),
            new LocalizationService(),
            new SynchronizationContext());
        return (vm, hook);
    }

    [Fact]
    public void Keyboard_recording_needs_the_privacy_acknowledgement()
    {
        var (vm, hook) = Create();
        vm.RecordKeyboard = true;

        Assert.True(vm.ShowKeyboardWarning);
        Assert.False(vm.StartRecordingCommand.CanExecute(null));

        vm.KeyboardAcknowledged = true;
        Assert.True(vm.StartRecordingCommand.CanExecute(null));
        Assert.Equal(0, hook.Installs);
        vm.Dispose();
    }

    [Fact]
    public void Recording_shows_the_indicator_and_stop_hides_it()
    {
        var (vm, hook) = Create();
        Assert.False(vm.IsIndicatorVisible);

        vm.StartRecordingCommand.Execute(null);
        Assert.True(vm.IsIndicatorVisible);
        Assert.True(hook.IsInstalled);
        Assert.False(vm.CanEditOptions);

        vm.StopRecordingCommand.Execute(null);
        Assert.False(vm.IsIndicatorVisible);
        Assert.False(hook.IsInstalled);
        vm.Dispose();
    }

    [Fact]
    public void Playing_without_a_macro_is_not_possible()
    {
        var (vm, _) = Create();

        Assert.False(vm.PlayCommand.CanExecute(null));
        vm.Dispose();
    }

    [Fact]
    public async Task Dispose_is_idempotent_even_under_concurrent_calls()
    {
        var (vm, _) = Create();

        vm.Dispose();
        vm.Dispose();
        await Task.WhenAll(Task.Run(vm.Dispose), Task.Run(vm.Dispose));
    }

    [Fact]
    public void Queued_ui_callbacks_do_not_update_state_after_dispose()
    {
        var syncContext = new QueuedSynchronizationContext();
        var hook = new Hook();
        var clock = new Clock();
        var store = new InMemoryMacroStore();
        var localization = new LocalizationService();
        var player = new MacroPlayer(new Mouse(), new Keys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(recorder, player, store, localization, syncContext);

        // Queue OnStoreChanged -> Post(() => RebuildMacros()) and OnRecorderChanged -> Post(Refresh)
        store.Create(new Core.Macros.MacroDocument
        {
            Name = "Queued",
            Actions = [new Core.Macros.MacroAction { Type = Core.Macros.MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(10) }]
        });
        vm.StartRecordingCommand.Execute(null);
        Assert.True(syncContext.Count >= 2);

        vm.Dispose();

        var propertyChangesAfterDispose = 0;
        var collectionChangesAfterDispose = 0;
        vm.PropertyChanged += (_, _) => propertyChangesAfterDispose++;
        vm.Macros.CollectionChanged += (_, _) => collectionChangesAfterDispose++;

        // Execute all queued callbacks after Dispose()
        syncContext.Drain();

        Assert.Equal(0, propertyChangesAfterDispose);
        Assert.Equal(0, collectionChangesAfterDispose);
        Assert.Empty(vm.Macros);
    }

    [Fact]
    public void Refresh_and_shared_events_after_dispose_do_not_update_viewmodel()
    {
        var hook = new Hook();
        var clock = new Clock();
        var store = new InMemoryMacroStore();
        var localization = new LocalizationService();
        var player = new MacroPlayer(new Mouse(), new Keys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(recorder, player, store, localization, new SynchronizationContext());

        vm.Dispose();

        var propertyChanges = 0;
        vm.PropertyChanged += (_, _) => propertyChanges++;

        vm.Refresh();
        store.Create(new Core.Macros.MacroDocument
        {
            Name = "AfterDispose",
            Actions = [new Core.Macros.MacroAction { Type = Core.Macros.MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(10) }]
        });
        localization.SetLanguage(Core.Enums.AppLanguage.Vietnamese);

        Assert.Equal(0, propertyChanges);
        Assert.Empty(vm.Macros);
        // Shared store remains usable after ViewModel disposal
        Assert.Single(store.ListSummaries());
    }

    [Fact]
    public void Language_switch_updates_library_action_unit_and_notifies_indexer_binding()
    {
        var hook = new Hook();
        var clock = new Clock();
        var store = new InMemoryMacroStore();
        var localization = new LocalizationService();
        var player = new MacroPlayer(new Mouse(), new Keys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance);
        var vm = new MacroRecorderViewModel(recorder, player, store, localization, new SynchronizationContext());

        Assert.Equal("action", vm["Macro.Library.ActionUnit"]);
        Assert.Equal("actions", vm["Macro.Library.ActionsUnit"]);

        var changedProperties = new List<string?>();
        vm.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        localization.SetLanguage(Core.Enums.AppLanguage.Vietnamese);

        Assert.Equal("thao tác", vm["Macro.Library.ActionUnit"]);
        Assert.Equal("thao tác", vm["Macro.Library.ActionsUnit"]);
        Assert.Contains("Item[]", changedProperties);
        vm.Dispose();
    }

    [Fact]
    public async Task StepCommand_IsEnabledWheneverPlaybackIsPaused_EvenWithoutStepModePreselected()
    {
        var hook = new Hook();
        var clock = new Clock();
        var store = new InMemoryMacroStore();
        var localization = new LocalizationService();
        var player = new MacroPlayer(new Mouse(), new Keys(), clock, new AutomationSessionGate(), NullLogger<MacroPlayer>.Instance);
        var recorder = new MacroRecorder(hook, clock, [], NullLogger<MacroRecorder>.Instance);
        using var vm = new MacroRecorderViewModel(recorder, player, store, localization);

        store.Create(new Core.Macros.MacroDocument
        {
            Name = "TwoMoves",
            Actions =
            [
                new Core.Macros.MacroAction { Type = Core.Macros.MacroActionType.MouseMove, Position = new Core.Automation.ScreenPoint(1, 1) },
                new Core.Macros.MacroAction { Type = Core.Macros.MacroActionType.MouseMove, Position = new Core.Automation.ScreenPoint(2, 2), DelayBefore = TimeSpan.FromSeconds(5) }
            ]
        });

        Assert.False(vm.StepMode);
        Assert.False(vm.StepCommand.CanExecute(null));

        vm.PlayCommand.Execute(null);
        await Task.Delay(30);
        vm.PausePlaybackCommand.Execute(null);

        Assert.Equal(Core.Automation.AutomationState.Paused, player.State);
        Assert.True(vm.StepCommand.CanExecute(null));

        vm.StopPlaybackCommand.Execute(null);
        await Task.Delay(30);
        Assert.False(vm.StepCommand.CanExecute(null));
    }

    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public int Count => _queue.Count;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

        public void Drain()
        {
            while (_queue.Count > 0)
            {
                var (callback, state) = _queue.Dequeue();
                callback(state);
            }
        }
    }
}
