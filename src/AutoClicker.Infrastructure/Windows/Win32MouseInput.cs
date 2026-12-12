using System.ComponentModel;
using System.Runtime.InteropServices;
using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;

namespace AutoClicker.Infrastructure.Windows;

/// <summary>Sends mouse input through the Windows <c>SendInput</c> API using physical virtual-screen coordinates.</summary>
public sealed class Win32MouseInput : IMouseInput, IHeldInputReleaser
{
    private static readonly int InputSize = Marshal.SizeOf<NativeMethods.Input>();

    private readonly IScreenInfo _screen;
    private readonly Action<uint, int, int> _send;
    private readonly object _heldLock = new();

    public bool HasHeldInputs
    {
        get { lock (_heldLock) { return _held.Count > 0; } }
    }
    private readonly HashSet<MouseButton> _held = [];

    public Win32MouseInput(IScreenInfo screen)
        : this(screen, Send)
    {
    }

    internal Win32MouseInput(IScreenInfo screen, Action<uint, int, int> send)
    {
        _screen = screen ?? throw new ArgumentNullException(nameof(screen));
        _send = send ?? throw new ArgumentNullException(nameof(send));
    }

    public ScreenPoint GetCursorPosition()
    {
        if (!NativeMethods.GetCursorPos(out var point))
        {
            throw new MouseInputException("The cursor position could not be read.", new Win32Exception(Marshal.GetLastWin32Error()));
        }

        return new ScreenPoint(point.X, point.Y);
    }

    public void MoveTo(ScreenPoint position)
    {
        var bounds = _screen.GetVirtualScreenBounds();
        var (dx, dy) = ToAbsolute(position, bounds);
        _send(NativeMethods.MouseEventMove | NativeMethods.MouseEventAbsolute | NativeMethods.MouseEventVirtualDesk, dx, dy);
    }

    public void ButtonDown(MouseButton button)
    {
        _send(GetFlag(button, down: true), 0, 0);
        lock (_heldLock)
        {
            _held.Add(button);
        }
    }

    public void ButtonUp(MouseButton button)
    {
        _send(GetFlag(button, down: false), 0, 0);
        lock (_heldLock)
        {
            _held.Remove(button);
        }
    }

    internal MouseButton[] GetHeldButtonsSnapshot()
    {
        lock (_heldLock)
        {
            return [.. _held];
        }
    }

    /// <summary>Sends a button-up for every button this instance pressed and has not released yet.</summary>
    public int ReleaseAll() => HeldInputReleaser.ReleaseAll(GetHeldButtonsSnapshot(), ButtonUp);

    /// <summary>
    /// Converts a pixel to the 0..65535 range of an absolute virtual-desktop move. The coordinate targets the pixel
    /// centre, which Windows maps back to the requested pixel whether it rounds or truncates (verified on a
    /// two-monitor desktop in a per-monitor DPI-aware process).
    /// </summary>
    internal static (int Dx, int Dy) ToAbsolute(ScreenPoint position, ScreenBounds bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new MouseInputException("The virtual screen size is not available.");
        }

        return (Scale(position.X - bounds.Left, bounds.Width), Scale(position.Y - bounds.Top, bounds.Height));

        static int Scale(int offset, int size)
        {
            var clamped = Math.Clamp(offset, 0, size - 1);
            return (int)((((long)clamped * 2 + 1) * 65536) / (2L * size));
        }
    }

    private static uint GetFlag(MouseButton button, bool down) => (button, down) switch
    {
        (MouseButton.Left, true) => NativeMethods.MouseEventLeftDown,
        (MouseButton.Left, false) => NativeMethods.MouseEventLeftUp,
        (MouseButton.Right, true) => NativeMethods.MouseEventRightDown,
        (MouseButton.Right, false) => NativeMethods.MouseEventRightUp,
        (MouseButton.Middle, true) => NativeMethods.MouseEventMiddleDown,
        (MouseButton.Middle, false) => NativeMethods.MouseEventMiddleUp,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Unsupported mouse button.")
    };

    private static void Send(uint flags, int dx, int dy)
    {
        var inputs = new[]
        {
            new NativeMethods.Input
            {
                Type = NativeMethods.InputMouse,
                Mouse = new NativeMethods.MouseInput { Dx = dx, Dy = dy, Flags = flags }
            }
        };

        var sent = NativeMethods.SendInput(1, inputs, InputSize);
        if (sent != 1)
        {
            throw new MouseInputException(
                "Windows rejected the mouse input. It may be blocked by a higher-privileged or protected window.",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }
}
