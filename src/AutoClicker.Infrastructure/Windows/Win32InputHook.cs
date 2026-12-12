using System.ComponentModel;
using System.Runtime.InteropServices;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Infrastructure.Windows;

/// <summary>
/// Low-level mouse/keyboard hooks (<c>WH_MOUSE_LL</c>/<c>WH_KEYBOARD_LL</c>) hosted on a dedicated message-loop thread.
/// Hooks exist only between <see cref="Install"/> and <see cref="Uninstall"/>. The callbacks only raise an event;
/// the recorder immediately queues the data, so the hook thread never does I/O or heavy work.
/// </summary>
public sealed class Win32InputHook : IInputHook
{
    private readonly IAutomationClock _clock;
    private readonly ILogger<Win32InputHook> _logger;
    private readonly object _sync = new();

    // Delegates are fields so the GC cannot collect them while native code holds the pointers.
    private readonly NativeMethods.HookProc _mouseProc;
    private readonly NativeMethods.HookProc _keyboardProc;

    private Thread? _thread;
    private uint _threadId;
    private nint _mouseHook;
    private nint _keyboardHook;
    private bool _disposed;

    public Win32InputHook(IAutomationClock clock, ILogger<Win32InputHook> logger)
    {
        _clock = clock;
        _logger = logger;
        _mouseProc = MouseCallback;
        _keyboardProc = KeyboardCallback;
    }

    public event EventHandler<RawInputEvent>? InputReceived;

    public bool IsInstalled
    {
        get
        {
            lock (_sync)
            {
                return _thread is not null;
            }
        }
    }

    public void Install(bool mouse, bool keyboard)
    {
        if (!mouse && !keyboard)
        {
            throw new ArgumentException("At least one input kind must be hooked.");
        }

        Thread thread;
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is not null)
            {
                throw new InvalidOperationException("The input hook is already installed.");
            }

            thread = new Thread(() => Run(mouse, keyboard, ready, ex => failure = ex))
            {
                IsBackground = true,
                Name = "AutoClicker.InputHook"
            };
            _thread = thread;
        }

        thread.Start();
        ready.Wait();

        if (failure is not null)
        {
            lock (_sync)
            {
                _thread = null;
            }

            thread.Join();
            throw new InvalidOperationException("The input hook could not be installed.", failure);
        }
    }

    public void Uninstall()
    {
        Thread? thread;
        uint threadId;
        lock (_sync)
        {
            thread = _thread;
            threadId = _threadId;
            _thread = null;
            _threadId = 0;
        }

        if (thread is null)
        {
            return;
        }

        NativeMethods.PostThreadMessage(threadId, NativeMethods.WmQuit, 0, 0);
        if (Thread.CurrentThread != thread)
        {
            thread.Join(TimeSpan.FromSeconds(2));
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Uninstall();
    }

    private void Run(bool mouse, bool keyboard, ManualResetEventSlim ready, Action<Exception> fail)
    {
        try
        {
            // Force the thread's message queue to exist before reporting its id.
            NativeMethods.PeekMessage(out _, 0, 0, 0, NativeMethods.PmNoRemove);
            var module = NativeMethods.GetModuleHandle(null);

            if (mouse)
            {
                _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WhMouseLl, _mouseProc, module, 0);
                if (_mouseHook == 0)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }

            if (keyboard)
            {
                _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WhKeyboardLl, _keyboardProc, module, 0);
                if (_keyboardHook == 0)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }

            lock (_sync)
            {
                _threadId = NativeMethods.GetCurrentThreadId();
            }
        }
        catch (Exception ex)
        {
            RemoveHooks();
            fail(ex);
            ready.Set();
            return;
        }

        ready.Set();

        try
        {
            while (NativeMethods.GetMessage(out _, 0, 0, 0) > 0)
            {
            }
        }
        finally
        {
            RemoveHooks();
        }
    }

    private void RemoveHooks()
    {
        if (_mouseHook != 0)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = 0;
        }

        if (_keyboardHook != 0)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = 0;
        }
    }

    private nint MouseCallback(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<NativeMethods.MouseHookData>(lParam);
                var position = new ScreenPoint(data.Pt.X, data.Pt.Y);
                var injected = (data.Flags & NativeMethods.LlmhfInjected) != 0;
                var message = (int)wParam;

                RawInputEvent? raised = message switch
                {
                    NativeMethods.WmMouseMove => new RawInputEvent(RawInputKind.MouseMove, _clock.Elapsed, position, Injected: injected),
                    NativeMethods.WmLButtonDown => Button(RawInputKind.MouseDown, MouseButton.Left),
                    NativeMethods.WmLButtonUp => Button(RawInputKind.MouseUp, MouseButton.Left),
                    NativeMethods.WmRButtonDown => Button(RawInputKind.MouseDown, MouseButton.Right),
                    NativeMethods.WmRButtonUp => Button(RawInputKind.MouseUp, MouseButton.Right),
                    NativeMethods.WmMButtonDown => Button(RawInputKind.MouseDown, MouseButton.Middle),
                    NativeMethods.WmMButtonUp => Button(RawInputKind.MouseUp, MouseButton.Middle),
                    _ => null
                };

                if (raised is { } value)
                {
                    InputReceived?.Invoke(this, value);
                }

                RawInputEvent Button(RawInputKind kind, MouseButton button) =>
                    new(kind, _clock.Elapsed, position, button, Injected: injected);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Mouse hook callback failed.");
            }
        }

        return NativeMethods.CallNextHookEx(0, code, wParam, lParam);
    }

    private nint KeyboardCallback(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<NativeMethods.KeyboardHookData>(lParam);
                var message = (int)wParam;
                var kind = message switch
                {
                    NativeMethods.WmKeyDown or NativeMethods.WmSysKeyDown => (RawInputKind?)RawInputKind.KeyDown,
                    NativeMethods.WmKeyUp or NativeMethods.WmSysKeyUp => RawInputKind.KeyUp,
                    _ => null
                };

                if (kind is { } value)
                {
                    var injected = (data.Flags & (NativeMethods.LlkhfInjected | NativeMethods.LlkhfLowerIlInjected)) != 0;
                    InputReceived?.Invoke(this, new RawInputEvent(
                        value,
                        _clock.Elapsed,
                        VirtualKey: (int)data.VirtualKey,
                        IsExtended: (data.Flags & NativeMethods.LlkhfExtended) != 0,
                        Injected: injected));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Keyboard hook callback failed.");
            }
        }

        return NativeMethods.CallNextHookEx(0, code, wParam, lParam);
    }
}

/// <summary>Ignores input aimed at this application's own windows, so its Stop buttons and text boxes are never recorded.</summary>
public sealed class OwnWindowRecordingFilter : IRecordingFilter
{
    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;

    public bool ShouldIgnore(RawInputEvent input)
    {
        var window = input.Kind is RawInputKind.MouseDown or RawInputKind.MouseUp
            ? NativeMethods.WindowFromPoint(new NativeMethods.Point { X = input.Position.X, Y = input.Position.Y })
            : input.Kind is RawInputKind.KeyDown or RawInputKind.KeyUp
                ? NativeMethods.GetForegroundWindow()
                : 0;

        if (window == 0)
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        return processId == OwnProcessId;
    }
}
