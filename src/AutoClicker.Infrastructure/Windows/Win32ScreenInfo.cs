using System.Diagnostics;
using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;

namespace AutoClicker.Infrastructure.Windows;

public sealed class Win32ScreenInfo : IScreenInfo
{
    public ScreenBounds GetVirtualScreenBounds() => new(
        NativeMethods.GetSystemMetrics(NativeMethods.SystemMetricVirtualScreenLeft),
        NativeMethods.GetSystemMetrics(NativeMethods.SystemMetricVirtualScreenTop),
        NativeMethods.GetSystemMetrics(NativeMethods.SystemMetricVirtualScreenWidth),
        NativeMethods.GetSystemMetrics(NativeMethods.SystemMetricVirtualScreenHeight));
}

/// <summary>
/// Monotonic clock whose delays combine <see cref="Task.Delay(TimeSpan, CancellationToken)"/> with a short
/// spin for the final stretch so that short intervals are not rounded up to the OS timer tick.
/// </summary>
public sealed class SystemAutomationClock : IAutomationClock
{
    private static readonly TimeSpan SpinWindow = TimeSpan.FromMilliseconds(2);

    private readonly long _origin = Stopwatch.GetTimestamp();

    public TimeSpan Elapsed => Stopwatch.GetElapsedTime(_origin);

    public async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var target = Elapsed + delay;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = target - Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            if (remaining > SpinWindow)
            {
                await Task.Delay(remaining - SpinWindow, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                Thread.SpinWait(50);
            }
        }
    }

    public IDisposable EnterHighResolution() => new TimerResolutionScope();

    private sealed class TimerResolutionScope : IDisposable
    {
        private const uint Period = 1;
        private bool _active = TryBegin();

        private static bool TryBegin()
        {
            try
            {
                return NativeMethods.TimeBeginPeriod(Period) == 0;
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_active)
            {
                _active = false;
                NativeMethods.TimeEndPeriod(Period);
            }
        }
    }
}
