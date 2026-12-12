using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Infrastructure.Windows;
using Microsoft.Extensions.Logging;

namespace AutoClicker.Infrastructure.Hotkeys;

/// <summary>
/// Registers global hotkeys with <c>RegisterHotKey</c>. All registrations live on one dedicated thread that owns a
/// message queue, so <c>WM_HOTKEY</c> is received independently of the UI thread (and of any window state such as
/// minimised or unfocused). No keyboard hook is installed.
/// </summary>
public sealed class Win32HotkeyRegistrar : IHotkeyRegistrar
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(3);

    private readonly ILogger<Win32HotkeyRegistrar> _logger;
    private readonly ConcurrentQueue<Operation> _operations = new();
    private readonly HashSet<int> _registered = [];
    private readonly ManualResetEventSlim _ready = new();
    private readonly Thread _thread;
    private uint _threadId;
    private volatile bool _disposed;

    public Win32HotkeyRegistrar(ILogger<Win32HotkeyRegistrar> logger)
    {
        _logger = logger;
        _thread = new Thread(Run) { IsBackground = true, Name = "AutoClicker hotkeys" };
        _thread.Start();
        if (!_ready.Wait(OperationTimeout))
        {
            throw new InvalidOperationException("The hotkey thread did not start.");
        }
    }

    public event EventHandler<int>? HotkeyPressed;

    public HotkeyRegistrationResult Register(int id, HotkeyBinding binding) =>
        Invoke(() => RegisterCore(id, binding), new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.Unavailable));

    public bool Unregister(int id) => Invoke(() => UnregisterCore(id), false);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessage(_threadId, 0x0012 /* WM_QUIT */, 0, 0);
        }

        if (Thread.CurrentThread != _thread && !_thread.Join(OperationTimeout))
        {
            _logger.LogWarning("The hotkey thread did not stop in time.");
        }

        _ready.Dispose();
    }

    private HotkeyRegistrationResult RegisterCore(int id, HotkeyBinding binding)
    {
        if (_registered.Contains(id))
        {
            return new HotkeyRegistrationResult(false, HotkeyRegistrationFailure.AlreadyRegistered);
        }

        var modifiers = (uint)binding.Modifiers | NativeMethods.ModNoRepeat;
        if (NativeMethods.RegisterHotKey(0, id, modifiers, (uint)binding.VirtualKey))
        {
            _registered.Add(id);
            return HotkeyRegistrationResult.Ok;
        }

        var error = Marshal.GetLastWin32Error();
        var failure = error switch
        {
            NativeMethods.ErrorHotkeyAlreadyRegistered => HotkeyRegistrationFailure.AlreadyRegistered,
            NativeMethods.ErrorInvalidParameter => HotkeyRegistrationFailure.InvalidCombination,
            _ => HotkeyRegistrationFailure.Unavailable
        };
        return new HotkeyRegistrationResult(false, failure, error);
    }

    private bool UnregisterCore(int id)
    {
        if (!_registered.Remove(id))
        {
            return false;
        }

        return NativeMethods.UnregisterHotKey(0, id);
    }

    // Runs the operation on the hotkey thread (RegisterHotKey is bound to the calling thread's queue).
    private T Invoke<T>(Func<T> operation, T fallback)
    {
        if (_disposed)
        {
            return fallback;
        }

        if (Thread.CurrentThread == _thread)
        {
            return operation();
        }

        var item = new Operation(() => operation()!);
        _operations.Enqueue(item);
        if (!NativeMethods.PostThreadMessage(_threadId, NativeMethods.WmApp, 0, 0))
        {
            return fallback;
        }

        if (!item.Done.Wait(OperationTimeout))
        {
            _logger.LogError("A hotkey operation timed out.");
            return fallback;
        }

        return item.Error is null ? (T)item.Result! : fallback;
    }

    private void Run()
    {
        // Touching the queue creates it, so PostThreadMessage from other threads cannot fail.
        NativeMethods.PeekMessage(out _, 0, 0, 0, NativeMethods.PmNoRemove);
        _threadId = NativeMethods.GetCurrentThreadId();
        _ready.Set();

        while (NativeMethods.GetMessage(out var message, 0, 0, 0) > 0)
        {
            if (message.Message == NativeMethods.WmHotkey)
            {
                try
                {
                    HotkeyPressed?.Invoke(this, (int)message.WParam);
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "A hotkey handler failed.");
                }
            }
            else if (message.Message == NativeMethods.WmApp)
            {
                Drain();
            }
        }

        foreach (var id in _registered.ToArray())
        {
            UnregisterCore(id);
        }

        Drain();
    }

    private void Drain()
    {
        while (_operations.TryDequeue(out var item))
        {
            try
            {
                item.Result = item.Work();
            }
            catch (Exception exception)
            {
                item.Error = exception;
                _logger.LogError(exception, "A hotkey operation failed.");
            }
            finally
            {
                item.Done.Set();
            }
        }
    }

    private sealed class Operation(Func<object> work)
    {
        public Func<object> Work { get; } = work;

        public ManualResetEventSlim Done { get; } = new();

        public object? Result { get; set; }

        public Exception? Error { get; set; }
    }
}
