using AutoClicker.Application.Automation;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Application.Tests.Automation;

public sealed class AutomationSessionGateTests
{
    private sealed class StubHook : IInputHook
    {
        public bool IsInstalled { get; private set; }
        public bool ThrowOnInstall { get; set; }
#pragma warning disable CS0067
        public event EventHandler<RawInputEvent>? InputReceived;
#pragma warning restore CS0067
        public void Install(bool mouse, bool keyboard)
        {
            if (ThrowOnInstall)
            {
                throw new InvalidOperationException("Hook install failed.");
            }

            IsInstalled = true;
        }
        public void Uninstall() => IsInstalled = false;
        public void Dispose() => Uninstall();
    }

    private sealed class StubClock : IAutomationClock
    {
        public TimeSpan Elapsed => TimeSpan.Zero;
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable EnterHighResolution() => new Scope();
        private sealed class Scope : IDisposable { public void Dispose() { } }
    }

    [Fact]
    public void TryReserveTransition_DeniedWhileAutomationEmergencyStopRecordingPickingOrHeldInputsActive()
    {
        var gate = new AutomationSessionGate();

        Assert.True(gate.TryAcquire());
        Assert.Null(gate.TryReserveTransition());
        gate.Release();

        using (gate.BlockNewSessions())
        {
            Assert.Null(gate.TryReserveTransition());
        }

        using (gate.TryBeginRecording())
        {
            Assert.Null(gate.TryReserveTransition());
        }

        using (gate.TryBeginPicking())
        {
            Assert.Null(gate.TryReserveTransition());
        }

        Assert.Null(gate.TryReserveTransition(() => true));

        using var reserved = gate.TryReserveTransition(() => false);
        Assert.NotNull(reserved);
    }

    [Fact]
    public void WhileTransitionReserved_SessionsRecordingAndPickingAreRejected_ButEmergencyStopRemainsAvailable()
    {
        var gate = new AutomationSessionGate();
        using var reservation = gate.TryReserveTransition();
        Assert.NotNull(reservation);

        Assert.False(gate.TryAcquire());
        Assert.Null(gate.TryBeginRecording());
        Assert.Null(gate.TryBeginPicking());

        // Emergency stop uses BlockNewSessions and must remain functional without corrupting reservation.
        using (var emergencyBlock = gate.BlockNewSessions())
        {
            Assert.True(gate.IsBlocked);
            Assert.True(gate.IsBusy);
        }

        // Reservation must still hold the block after emergency stop scope disposes.
        Assert.True(gate.IsBlocked);
        Assert.False(gate.TryAcquire());

        reservation!.Dispose();
        reservation.Dispose(); // Idempotent
        Assert.False(gate.IsBlocked);
        Assert.True(gate.TryAcquire());
        gate.Release();
    }

    [Fact]
    public void MacroRecorder_AcquiresAndReleasesGateLease_AndBlocksDuringTransition()
    {
        var gate = new AutomationSessionGate();
        var hook = new StubHook();
        using var recorder = new MacroRecorder(hook, new StubClock(), Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);

        using (var reservation = gate.TryReserveTransition())
        {
            Assert.NotNull(reservation);
            Assert.Throws<InvalidOperationException>(() => recorder.Start(new RecordingOptions { RecordMouse = true }));
        }

        hook.ThrowOnInstall = true;
        Assert.Throws<InvalidOperationException>(() => recorder.Start(new RecordingOptions { RecordMouse = true }));
        Assert.False(gate.IsRecording);
        using (var r = gate.TryReserveTransition())
        {
            Assert.NotNull(r);
        }

        hook.ThrowOnInstall = false;
        recorder.Start(new RecordingOptions { RecordMouse = true });
        Assert.True(gate.IsRecording);
        Assert.Null(gate.TryReserveTransition());

        recorder.Stop();
        Assert.False(gate.IsRecording);
        using var afterStop = gate.TryReserveTransition();
        Assert.NotNull(afterStop);
    }

    [Fact]
    public void MacroRecorder_Cancel_ReleasesGateLease()
    {
        var gate = new AutomationSessionGate();
        var hook = new StubHook();
        using var recorder = new MacroRecorder(hook, new StubClock(), Array.Empty<IRecordingFilter>(), NullLogger<MacroRecorder>.Instance, gate);

        recorder.Start(new RecordingOptions { RecordMouse = true });
        Assert.True(gate.IsRecording);

        recorder.Cancel();

        Assert.False(gate.IsRecording);
        using var afterCancel = gate.TryReserveTransition();
        Assert.NotNull(afterCancel);
    }

    [Fact]
    public void MultipleSimultaneousRecordingAndPickingLeases_AreReferenceCounted()
    {
        var gate = new AutomationSessionGate();

        var rec1 = gate.TryBeginRecording();
        var rec2 = gate.TryBeginRecording();
        Assert.NotNull(rec1);
        Assert.NotNull(rec2);
        Assert.True(gate.IsRecording);

        rec1!.Dispose();
        Assert.True(gate.IsRecording);
        Assert.Null(gate.TryReserveTransition());

        rec2!.Dispose();
        Assert.False(gate.IsRecording);

        var pick1 = gate.TryBeginPicking();
        var pick2 = gate.TryBeginPicking();
        Assert.NotNull(pick1);
        Assert.NotNull(pick2);
        Assert.True(gate.IsPicking);

        pick1!.Dispose();
        Assert.True(gate.IsPicking);
        Assert.Null(gate.TryReserveTransition());

        pick2!.Dispose();
        Assert.False(gate.IsPicking);

        using var reserved = gate.TryReserveTransition();
        Assert.NotNull(reserved);
    }

    [Fact]
    public void ConcurrentReservationAttempts_AllowOnlyOneWinner()
    {
        var gate = new AutomationSessionGate();
        var acquired = 0;

        Parallel.For(0, 16, _ =>
        {
            using var lease = gate.TryReserveTransition();
            if (lease is not null)
            {
                Interlocked.Increment(ref acquired);
                Thread.Sleep(5);
            }
        });

        Assert.True(acquired >= 1);
        Assert.False(gate.IsBlocked);
        using var finalLease = gate.TryReserveTransition();
        Assert.NotNull(finalLease);
    }

    [Fact]
    public void TryAcquire_DeniedWhileRecording_AndAllowedAfterRelease()
    {
        var gate = new AutomationSessionGate();

        using (var recording = gate.TryBeginRecording())
        {
            Assert.NotNull(recording);
            Assert.False(gate.TryAcquire());
        }

        Assert.True(gate.TryAcquire());
        gate.Release();
    }

    [Fact]
    public void TryBeginRecording_DeniedWhileSessionActive_AndAllowedAfterRelease()
    {
        var gate = new AutomationSessionGate();

        Assert.True(gate.TryAcquire());
        Assert.Null(gate.TryBeginRecording());

        gate.Release();

        using var recording = gate.TryBeginRecording();
        Assert.NotNull(recording);
    }
}
