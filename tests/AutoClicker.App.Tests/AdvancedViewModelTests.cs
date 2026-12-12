using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Enums;

namespace AutoClicker.App.Tests;

public sealed class AdvancedViewModelTests
{
    private sealed class FakeSequenceEngine : ISequenceEngine
    {
        public AutomationState State { get; private set; } = AutomationState.Idle;

        public string? LastError => null;

        public SequenceRunSettings? Started { get; private set; }

        public event EventHandler<AutomationStateChangedEventArgs>? StateChanged;

        public Task StartAsync(SequenceRunSettings settings)
        {
            Started = settings;
            Change(AutomationState.Running);
            return Task.CompletedTask;
        }

        public bool Pause() { Change(AutomationState.Paused); return true; }

        public bool Resume() { Change(AutomationState.Running); return true; }

        public bool Stop() { Change(AutomationState.Stopped); return true; }

        public SequenceProgress GetProgress() => SequenceProgress.Empty;

        public void Dispose() { }

        public void Change(AutomationState state)
        {
            var previous = State;
            State = state;
            StateChanged?.Invoke(this, new AutomationStateChangedEventArgs(previous, state, null));
        }
    }

    private sealed class FakeScreen : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    private sealed class FakePicker(ScreenPoint? result) : IPositionPicker
    {
        public Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class RecordingPreview : IPositionPreview
    {
        public List<ScreenPoint> Shown { get; } = [];

        public Task ShowAsync(ScreenPoint position, CancellationToken cancellationToken = default)
        {
            Shown.Add(position);
            return Task.CompletedTask;
        }
    }

    private static (AdvancedViewModel Vm, FakeSequenceEngine Engine, RecordingPreview Preview, LocalizationService Localization, AutomationSessionGate Gate) Create(
        ScreenPoint? pick = null)
    {
        var engine = new FakeSequenceEngine();
        var preview = new RecordingPreview();
        var localization = new LocalizationService();
        var gate = new AutomationSessionGate();
        var vm = new AdvancedViewModel(
            engine, new FakeScreen(), new FakePicker(pick), preview, localization, gate,
            context: null, refreshInterval: Timeout.InfiniteTimeSpan);
        return (vm, engine, preview, localization, gate);
    }

    private static void AddClick(StepEditorViewModel editor, string x, string y, string delay = "0")
    {
        editor.SelectedType = SequenceActionType.Click;
        editor.UseCursor = false;
        editor.PositionX = x;
        editor.PositionY = y;
        editor.Delay.Text = delay;
        editor.AddCommand.Execute(null);
    }

    [Fact]
    public void EmptySequence_DisablesStartAndShowsError()
    {
        var (vm, _, _, _, _) = Create();

        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.True(vm.HasError);
        Assert.True(vm.IsPreviewEmpty);
    }

    [Fact]
    public void Editor_AddEditDuplicateMoveDeleteAndClear()
    {
        var (vm, _, _, _, _) = Create();
        var editor = vm.SequenceEditor;

        AddClick(editor, "10", "20");
        AddClick(editor, "30", "40");
        Assert.Equal(2, editor.Rows.Count);
        Assert.Equal(new ScreenPoint(30, 40), editor.Steps[1].Position);

        editor.PositionX = "35";
        editor.ApplyCommand.Execute(null);
        Assert.Equal(new ScreenPoint(35, 40), editor.Steps[1].Position);

        editor.DuplicateCommand.Execute(null);
        Assert.Equal(3, editor.Steps.Count);
        Assert.Equal(editor.Steps[1], editor.Steps[2]);

        editor.SelectedIndex = 2;
        editor.MoveUpCommand.Execute(null);
        editor.SelectedIndex = 0;
        editor.MoveDownCommand.Execute(null);
        Assert.Equal(new ScreenPoint(10, 20), editor.Steps[1].Position);
        Assert.Equal([1, 2, 3], editor.Rows.Select(r => r.Index));

        editor.DeleteCommand.Execute(null);
        Assert.Equal(2, editor.Steps.Count);

        editor.ClearCommand.Execute(null);
        Assert.Empty(editor.Steps);
        Assert.True(editor.IsEmpty);
    }

    [Fact]
    public void InvalidForm_BlocksAddWithMessage()
    {
        var (vm, _, _, _, _) = Create();
        var editor = vm.SequenceEditor;
        editor.UseCursor = false;
        editor.PositionX = "abc";

        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.HasFormError);
    }

    [Fact]
    public void Start_SendsImmutableSnapshotOfEditorAndOptions()
    {
        var (vm, engine, _, _, _) = Create();
        AddClick(vm.SequenceEditor, "100", "200", "50");
        vm.SelectedRepeat = RepeatMode.Count;
        vm.RepeatCountText = "3";
        vm.StartSeconds = "5";

        vm.StartCommand.Execute(null);

        var started = engine.Started!;
        Assert.Equal(RepeatMode.Count, started.RepeatMode);
        Assert.Equal(3, started.RepeatCount);
        Assert.Equal(TimeSpan.FromSeconds(5), started.StartDelay);
        Assert.Single(started.Sequence.Actions);

        engine.Change(AutomationState.Stopped);
        AddClick(vm.SequenceEditor, "1", "2");
        vm.RepeatCountText = "9";

        Assert.Single(started.Sequence.Actions);
        Assert.Equal(3, started.RepeatCount);
    }

    [Fact]
    public void ActiveSession_LocksEditorsAndStartCommand()
    {
        var (vm, engine, _, _, _) = Create();
        AddClick(vm.SequenceEditor, "1", "2");

        vm.StartCommand.Execute(null);

        Assert.True(vm.IsSessionActive);
        Assert.False(vm.CanEdit);
        Assert.False(vm.SequenceEditor.IsEditable);
        Assert.False(vm.PositionsEditor.IsEditable);
        Assert.False(vm.SequenceEditor.ClearCommand.CanExecute(null));
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.True(vm.StopCommand.CanExecute(null));

        engine.Change(AutomationState.Stopped);
        Assert.True(vm.SequenceEditor.IsEditable);
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public void OtherSession_BlocksStart()
    {
        var (vm, _, _, _, gate) = Create();
        AddClick(vm.SequenceEditor, "1", "2");
        Assert.True(vm.StartCommand.CanExecute(null));

        Assert.True(gate.TryAcquire());

        Assert.True(vm.IsOtherSessionActive);
        Assert.False(vm.StartCommand.CanExecute(null));

        gate.Release();
        Assert.False(vm.IsOtherSessionActive);
        Assert.True(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public void PositionsMode_BuildsClickActionsInOrder()
    {
        var (vm, engine, _, _, _) = Create();
        vm.SelectedSource = AutomationSource.Positions;
        var editor = vm.PositionsEditor;
        Assert.Same(editor, vm.ActiveEditor);

        editor.PositionX = "5";
        editor.PositionY = "6";
        editor.SelectedButton = MouseButton.Right;
        editor.Delay.Text = "100";
        editor.AddCommand.Execute(null);
        editor.PositionX = "7";
        editor.PositionY = "8";
        editor.AddCommand.Execute(null);

        Assert.Equal(2, vm.PreviewRows.Count);
        vm.StartCommand.Execute(null);

        var actions = engine.Started!.Sequence.Actions;
        Assert.All(actions, a => Assert.Equal(SequenceActionType.Click, a.Type));
        Assert.Equal(new ScreenPoint(5, 6), actions[0].Position);
        Assert.Equal(MouseButton.Right, actions[0].Button);
        Assert.Equal(TimeSpan.FromMilliseconds(100), actions[0].DelayAfter);
        Assert.Equal(new ScreenPoint(7, 8), actions[1].Position);
    }

    [Fact]
    public async Task PickPosition_FillsCoordinates()
    {
        var (vm, _, _, _, _) = Create(new ScreenPoint(321, 654));
        vm.SequenceEditor.PickCommand.Execute(null);
        await Task.Delay(50);

        Assert.Equal("321", vm.SequenceEditor.PositionX);
        Assert.Equal("654", vm.SequenceEditor.PositionY);
        Assert.False(vm.SequenceEditor.UseCursor);
    }

    [Fact]
    public async Task PreviewPosition_ShowsMarkerWithoutStartingEngine()
    {
        var (vm, engine, preview, _, _) = Create();
        vm.SequenceEditor.UseCursor = false;
        vm.SequenceEditor.PositionX = "11";
        vm.SequenceEditor.PositionY = "22";

        vm.SequenceEditor.PreviewPositionCommand.Execute(null);
        await Task.Delay(50);

        Assert.Equal([new ScreenPoint(11, 22)], preview.Shown);
        Assert.Null(engine.Started);
        Assert.Equal(AutomationState.Idle, vm.State);
    }

    [Fact]
    public void LanguageChange_RelocalizesRowsAndMessages()
    {
        var (vm, _, _, localization, _) = Create();
        AddClick(vm.SequenceEditor, "1", "2");
        var english = vm.PreviewRows[0].TypeText;

        localization.SetLanguage(AppLanguage.Vietnamese);

        Assert.NotEqual(english, vm.PreviewRows[0].TypeText);
        Assert.NotEqual(english, vm.SequenceEditor.Rows[0].TypeText);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("x")]
    public void InvalidRepeatCount_DisablesStart(string text)
    {
        var (vm, _, _, _, _) = Create();
        AddClick(vm.SequenceEditor, "1", "2");
        vm.SelectedRepeat = RepeatMode.Count;
        vm.RepeatCountText = text;

        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.True(vm.HasError);
    }

    [Fact]
    public void DurationInput_ConvertsMillisecondsAndSeconds()
    {
        var localization = new LocalizationService();
        var changes = 0;
        var input = new DurationInputViewModel(localization, () => changes++) { Text = "250" };

        Assert.True(input.TryGetValue(out var ms));
        Assert.Equal(TimeSpan.FromMilliseconds(250), ms);

        input.Unit = DurationUnit.Seconds;
        input.Text = "1.5";
        Assert.True(input.TryGetValue(out var seconds));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), seconds);

        input.Text = "-1";
        Assert.False(input.TryGetValue(out _));
        Assert.True(changes >= 3);
    }
}
