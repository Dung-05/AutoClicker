using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;

namespace AutoClicker.App.Views;

/// <summary>
/// Full-virtual-screen overlay that reports the physical pixel under the cursor when the user clicks.
/// Esc, right-click, or losing focus cancels without a result.
/// </summary>
public partial class PositionPickerWindow : Window
{
    private const int WmDpiChanged = 0x02E0;
    private const uint SwpNoActivate = 0x0010;
    private static readonly nint HwndTopmost = new(-1);

    private readonly IMouseInput _mouse;
    private readonly ScreenBounds _bounds;
    private readonly TaskCompletionSource<ScreenPoint?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _wasActivated;

    public PositionPickerWindow(IMouseInput mouse, ScreenBounds bounds, string hint)
    {
        InitializeComponent();
        _mouse = mouse;
        _bounds = bounds;
        HintText.Text = hint;
        Tooltip.Visibility = Visibility.Collapsed;
    }

    public Task<ScreenPoint?> Result => _result.Task;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        SetWindowPos(handle, HwndTopmost, _bounds.Left, _bounds.Top, _bounds.Width, _bounds.Height, SwpNoActivate);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _wasActivated = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_wasActivated)
        {
            Complete(null);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        try
        {
            var position = _mouse.GetCursorPosition();
            CoordinateText.Text = $"{position.X}, {position.Y}";
        }
        catch (MouseInputException)
        {
            return;
        }

        var local = e.GetPosition(this);
        var x = Math.Min(local.X + 18, Math.Max(0, ActualWidth - 260));
        var y = Math.Min(local.Y + 18, Math.Max(0, ActualHeight - 80));
        Tooltip.Margin = new Thickness(Math.Max(0, x), Math.Max(0, y), 0, 0);
        Tooltip.Visibility = Visibility.Visible;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        try
        {
            Complete(_mouse.GetCursorPosition());
        }
        catch (MouseInputException)
        {
            Complete(null);
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Complete(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Complete(null);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _result.TrySetResult(null);
    }

    public void Complete(ScreenPoint? point)
    {
        if (_result.TrySetResult(point))
        {
            Close();
        }
    }

    // The overlay is sized in physical pixels; ignore DPI-change resizing so it keeps covering every monitor.
    private static nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmDpiChanged)
        {
            handled = true;
        }

        return 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}
