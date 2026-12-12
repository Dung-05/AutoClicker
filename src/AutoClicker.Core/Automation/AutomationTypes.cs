namespace AutoClicker.Core.Automation;

public enum MouseButton
{
    Left,
    Right,
    Middle
}

public enum ClickType
{
    Single,
    Double
}

public enum ClickPositionMode
{
    CurrentCursor,
    Fixed
}

public enum AutomationState
{
    Idle,
    Waiting,
    Running,
    Paused,
    Stopped,
    Completed,
    Error
}

/// <summary>A position in physical virtual-screen pixels.</summary>
public readonly record struct ScreenPoint(int X, int Y);

public readonly record struct ScreenBounds(int Left, int Top, int Width, int Height)
{
    public bool Contains(ScreenPoint point) =>
        point.X >= Left && point.X < Left + Width && point.Y >= Top && point.Y < Top + Height;
}
