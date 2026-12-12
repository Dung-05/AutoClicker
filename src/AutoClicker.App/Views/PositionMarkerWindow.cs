using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using AutoClicker.Core.Automation;

namespace AutoClicker.App.Views;

/// <summary>
/// Transparent, click-through ring drawn over a screen position. It never moves or clicks the cursor and never
/// takes focus, so it is safe to use as a preview.
/// </summary>
public sealed class PositionMarkerWindow : Window
{
    public const int SizeInPixels = 64;

    private const int WmDpiChanged = 0x02E0;
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoActivate = 0x0010;
    private static readonly nint HwndTopmost = new(-1);

    private readonly ScreenPoint _center;

    public PositionMarkerWindow(ScreenPoint center)
    {
        _center = center;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        Width = SizeInPixels;
        Height = SizeInPixels;
        Content = BuildContent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        var style = GetWindowLong(handle, GwlExStyle);
        _ = SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);
        SetWindowPos(
            handle,
            HwndTopmost,
            _center.X - SizeInPixels / 2,
            _center.Y - SizeInPixels / 2,
            SizeInPixels,
            SizeInPixels,
            SwpNoActivate);
    }

    private UIElement BuildContent()
    {
        var accent = TryFindResource("Brush.Accent") as Brush ?? Brushes.DodgerBlue;
        var grid = new Grid { IsHitTestVisible = false };
        grid.Children.Add(new Ellipse
        {
            Stroke = accent,
            StrokeThickness = 3,
            Margin = new Thickness(4),
            Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))
        });
        grid.Children.Add(new Line { X1 = 0, X2 = 1, Y1 = 0, Y2 = 0, Stretch = Stretch.Fill, Stroke = accent, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 18, 0) });
        grid.Children.Add(new Line { X1 = 0, X2 = 0, Y1 = 0, Y2 = 1, Stretch = Stretch.Fill, Stroke = accent, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 18) });
        return grid;
    }

    // Sized in physical pixels; ignore DPI-change resizing so the ring stays centered on the target.
    private static nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmDpiChanged)
        {
            handled = true;
        }

        return 0;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}
