using System.ComponentModel;
using System.Runtime.InteropServices;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Macros;

namespace AutoClicker.Infrastructure.Windows;

/// <summary>Sends keyboard input through <c>SendInput</c> by virtual-key code and tracks the keys it holds.</summary>
public sealed class Win32KeyboardInput : IKeyboardInput, IHeldInputReleaser
{
    private static readonly int InputSize = Marshal.SizeOf<NativeMethods.Input>();

    private readonly Action<int, bool, bool> _send;
    private readonly object _heldLock = new();

    public bool HasHeldInputs
    {
        get { lock (_heldLock) { return _held.Count > 0; } }
    }
    private readonly HashSet<(int Key, bool Extended)> _held = [];

    public Win32KeyboardInput()
        : this(Send)
    {
    }

    internal Win32KeyboardInput(Action<int, bool, bool> send)
    {
        _send = send ?? throw new ArgumentNullException(nameof(send));
    }

    public void KeyDown(int virtualKey, bool extended)
    {
        _send(virtualKey, extended, false);
        lock (_heldLock)
        {
            _held.Add((virtualKey, extended));
        }
    }

    public void KeyUp(int virtualKey, bool extended)
    {
        _send(virtualKey, extended, true);
        lock (_heldLock)
        {
            _held.Remove((virtualKey, extended));
        }
    }

    internal (int Key, bool Extended)[] GetHeldKeysSnapshot()
    {
        lock (_heldLock)
        {
            return [.. _held];
        }
    }

    public int ReleaseAll() => HeldInputReleaser.ReleaseAll(GetHeldKeysSnapshot(), item => KeyUp(item.Key, item.Extended));

    private static void Send(int virtualKey, bool extended, bool up)
    {
        var flags = (up ? NativeMethods.KeyEventKeyUp : 0u) | (extended ? NativeMethods.KeyEventExtendedKey : 0u);
        var inputs = new[]
        {
            new NativeMethods.Input
            {
                Type = NativeMethods.InputKeyboard,
                Keyboard = new NativeMethods.KeyboardInput
                {
                    VirtualKey = (ushort)virtualKey,
                    ScanCode = (ushort)NativeMethods.MapVirtualKey((uint)virtualKey, NativeMethods.MapVkToVsc),
                    Flags = flags
                }
            }
        };

        if (NativeMethods.SendInput(1, inputs, InputSize) != 1)
        {
            throw new MouseInputException(
                "Windows rejected the keyboard input. It may be blocked by a higher-privileged or protected window.",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }
}
