using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;

namespace AutoClicker.App.Tests;

public sealed class DashboardViewModelTests
{
    private sealed class FakeEngine : IAutoClickEngine
    {
        public AutomationState State { get; set; } = AutomationState.Idle;

        public string? LastError { get; set; }

        public ClickSettings? Started { get; private set; }

        public int StopCalls { get; private set; }

        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

        public Task StartAsync(ClickSettings settings)
        {
            Started = settings;
            Change(AutomationState.Running);
            return Task.CompletedTask;
        }

        public bool Pause() { Change(AutomationState.Paused); return true; }

        public bool Resume() { Change(AutomationState.Running); return true; }

        public bool Stop() { StopCalls++; Change(AutomationState.Stopped); return true; }

        public ClickStatistics GetStatistics() => new(0, 0, TimeSpan.Zero);

        public void Dispose() { }

        public void Change(AutomationState state)
        {
            var previous = State;
            State = state;
            StateChanged?.Invoke(this, new AutomationStateChangedEventArgs(previous, state, LastError));
        }
    }

    private sealed class FakeMouse : IMouseInput
    {
        public ScreenPoint GetCursorPosition() => new(10, 20);
        public void MoveTo(ScreenPoint position) { }
        public void ButtonDown(MouseButton button) { }
        public void ButtonUp(MouseButton button) { }
    }

    private sealed class FakeScreen : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class FakePicker(ScreenPoint? result) : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private static (DashboardViewModel Vm, FakeEngine Engine, LocalizationService Localization) Create(ScreenPoint? pick = null)
    {
        var engine = new FakeEngine();
        var localization = new LocalizationService();
        var vm = new DashboardViewModel(
            engine, new FakeMouse(), new FakeScreen(), new FakePicker(pick), localization,
            context: null, refreshInterval: Timeout.InfiniteTimeSpan);
        return (vm, engine, localization);
    }

    [Fact]
    public void FreshViewModel_DefaultsRepeatUntilStoppedToTrue()
    {
        var (vm, engine, _) = Create();

        Assert.True(vm.IsInfinite);
        Assert.False(vm.IsCountEditable);

        vm.StartCommand.Execute(null);

        Assert.NotNull(engine.Started);
        Assert.Null(engine.Started!.ClickCount);
    }

    [Fact]
    public void Start_UsesEnteredSettings()
    {
        var (vm, engine, _) = Create();
        vm.Seconds = "2";
        vm.Milliseconds = "500";
        vm.IsInfinite = false;
        vm.ClickCountText = "7";
        vm.SelectedButton = MouseButton.Right;
        vm.SelectedClickType = ClickType.Double;

        vm.StartCommand.Execute(null);

        Assert.NotNull(engine.Started);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), engine.Started!.Interval);
        Assert.Equal(7, engine.Started.ClickCount);
        Assert.Equal(MouseButton.Right, engine.Started.Button);
        Assert.Equal(ClickType.Double, engine.Started.ClickType);
        Assert.Equal(AutomationState.Running, vm.State);
    }

    [Fact]
    public void Infinite_StartsWithoutCount()
    {
        var (vm, engine, _) = Create();
        vm.IsInfinite = true;

        vm.StartCommand.Execute(null);

        Assert.Null(engine.Started!.ClickCount);
    }

    [Fact]
    public void InvalidInput_DisablesStartAndShowsError()
    {
        var (vm, _, _) = Create();
        vm.Hours = "0";
        vm.Minutes = "0";
        vm.Seconds = "0";
        vm.Milliseconds = "0";

        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.True(vm.HasError);
        Assert.False(string.IsNullOrWhiteSpace(vm.ErrorText));
    }

    [Fact]
    public void ButtonsFollowSessionState()
    {
        var (vm, engine, _) = Create();
        Assert.True(vm.StartCommand.CanExecute(null));
        Assert.False(vm.StopCommand.CanExecute(null));
        Assert.False(vm.PauseCommand.CanExecute(null));

        vm.StartCommand.Execute(null);
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.True(vm.PauseCommand.CanExecute(null));
        Assert.True(vm.StopCommand.CanExecute(null));
        Assert.False(vm.CanEditSettings);

        vm.PauseCommand.Execute(null);
        Assert.True(vm.ResumeCommand.CanExecute(null));
        Assert.False(vm.PauseCommand.CanExecute(null));

        vm.StopCommand.Execute(null);
        Assert.Equal(1, engine.StopCalls);
        Assert.True(vm.CanEditSettings);
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public void PickPosition_FillsCoordinates()
    {
        var (vm, _, _) = Create(new ScreenPoint(300, 400));
        vm.SelectedPositionMode = ClickPositionMode.Fixed;

        vm.PickPositionCommand.Execute(null);

        Assert.Equal("300", vm.PositionX);
        Assert.Equal("400", vm.PositionY);
    }

    [Fact]
    public void LanguageChange_UpdatesLocalizedText()
    {
        var (vm, _, localization) = Create();
        var english = vm["Dashboard.Start"];

        localization.SetLanguage(AppLanguage.Vietnamese);

        Assert.NotEqual(english, vm["Dashboard.Start"]);
        Assert.Equal("Đang chạy", vm["State.Running"]);
    }
}
