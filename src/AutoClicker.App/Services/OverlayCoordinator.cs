using System.Windows;
using System.Windows.Threading;
using AutoClicker.App.ViewModels;
using AutoClicker.App.Views;
using AutoClicker.Core.Settings;

namespace AutoClicker.App.Services;

internal interface IOverlayWindowHost
{
    bool IsVisible { get; }
    double Left { get; set; }
    double Top { get; set; }
    double ActualWidth { get; }
    double ActualHeight { get; }
    event EventHandler? DragCompleted;
    event EventHandler? UserClosedOrHidden;
    void Show();
    void Hide();
    void CloseForShutdown();
}

/// <summary>
/// Singleton coordinator owning the single <see cref="OverlayWindow"/> lifecycle,
/// UI-Dispatcher marshaling, and multi-monitor/DPI-safe position recovery.
/// </summary>
public sealed class OverlayCoordinator : IDisposable
{
    private const double DefaultOverlayWidth = 320;
    private const double DefaultOverlayHeight = 140;
    private const double DefaultScreenMargin = 24;
    private const double MinVisibleWidth = 48;
    private const double MinVisibleHeight = 36;

    private readonly OverlayViewModel _viewModel;
    private readonly ApplicationSettingsCoordinator _settingsCoordinator;
    private readonly Func<IOverlayWindowHost> _windowFactory;
    private readonly Func<(Rect VirtualBounds, Rect PrimaryWorkArea)> _screenBoundsProvider;
    private readonly Dispatcher? _dispatcher;
    private readonly object _sync = new();

    private IOverlayWindowHost? _window;
    private bool _applyingPosition;
    private bool _disposed;

    public OverlayCoordinator(
        OverlayViewModel viewModel,
        ApplicationSettingsCoordinator settingsCoordinator)
        : this(
            viewModel,
            settingsCoordinator,
            windowFactory: () => new WpfOverlayWindowHost(new OverlayWindow(viewModel)),
            screenBoundsProvider: GetWpfScreenBounds,
            dispatcher: System.Windows.Application.Current?.Dispatcher)
    {
    }

    internal OverlayCoordinator(
        OverlayViewModel viewModel,
        ApplicationSettingsCoordinator settingsCoordinator,
        Func<IOverlayWindowHost> windowFactory,
        Func<(Rect VirtualBounds, Rect PrimaryWorkArea)> screenBoundsProvider,
        Dispatcher? dispatcher = null)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _settingsCoordinator = settingsCoordinator ?? throw new ArgumentNullException(nameof(settingsCoordinator));
        _windowFactory = windowFactory ?? throw new ArgumentNullException(nameof(windowFactory));
        _screenBoundsProvider = screenBoundsProvider ?? throw new ArgumentNullException(nameof(screenBoundsProvider));
        _dispatcher = dispatcher;

        _viewModel.HideRequested += OnViewModelHideRequested;
        _settingsCoordinator.OverlaySettingsChanged += OnOverlaySettingsChanged;
    }

    public bool IsVisible
    {
        get { lock (_sync) { return _window?.IsVisible == true; } }
    }

    public void Initialize()
    {
        RunOnDispatcher(() =>
        {
            if (_disposed)
            {
                return;
            }

            var overlay = _settingsCoordinator.CurrentSettings.Overlay;
            _viewModel.SyncFromSettings(overlay);
            if (overlay.Enabled && !overlay.StartHidden)
            {
                ShowCore();
            }
        });
    }

    public void Show() => RunOnDispatcher(ShowCore);

    public void Hide() => RunOnDispatcher(HideCore);

    public void Toggle() => RunOnDispatcher(() =>
    {
        if (_disposed)
        {
            return;
        }

        if (_window?.IsVisible == true)
        {
            HideCore();
        }
        else
        {
            ShowCore();
        }
    });

    public void CloseForShutdown()
    {
        RunOnDispatcher(() =>
        {
            IOverlayWindowHost? window;
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                window = _window;
                _window = null;
            }

            _viewModel.HideRequested -= OnViewModelHideRequested;
            _settingsCoordinator.OverlaySettingsChanged -= OnOverlaySettingsChanged;
            if (window is not null)
            {
                window.DragCompleted -= OnWindowDragCompleted;
                window.UserClosedOrHidden -= OnWindowUserClosedOrHidden;
                window.CloseForShutdown();
            }

            _viewModel.IsVisible = false;
            _viewModel.Dispose();
        });
    }

    public void Dispose() => CloseForShutdown();

    private void ShowCore()
    {
        if (_disposed)
        {
            return;
        }

        var settings = _settingsCoordinator.CurrentSettings.Overlay;
        _viewModel.SyncFromSettings(settings);

        var window = EnsureWindow();
        var (virtualBounds, workArea) = _screenBoundsProvider();
        var width = window.ActualWidth > 0 ? window.ActualWidth : DefaultOverlayWidth;
        var height = window.ActualHeight > 0 ? window.ActualHeight : DefaultOverlayHeight;
        var resolved = ResolvePosition(
            settings.Left,
            settings.Top,
            settings.RememberPosition,
            width,
            height,
            virtualBounds,
            workArea);

        _applyingPosition = true;
        try
        {
            window.Left = resolved.X;
            window.Top = resolved.Y;
        }
        finally
        {
            _applyingPosition = false;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        _viewModel.IsVisible = true;
    }

    private void HideCore()
    {
        if (_disposed)
        {
            return;
        }

        IOverlayWindowHost? window;
        lock (_sync)
        {
            window = _window;
        }

        if (window is not null && window.IsVisible)
        {
            window.Hide();
        }

        _viewModel.IsVisible = false;
    }

    private IOverlayWindowHost EnsureWindow()
    {
        lock (_sync)
        {
            if (_window is not null)
            {
                return _window;
            }

            var created = _windowFactory();
            created.DragCompleted += OnWindowDragCompleted;
            created.UserClosedOrHidden += OnWindowUserClosedOrHidden;
            _window = created;
            return created;
        }
    }

    private void OnViewModelHideRequested(object? sender, EventArgs e) => Hide();

    private void OnWindowUserClosedOrHidden(object? sender, EventArgs e) => _viewModel.IsVisible = false;

    private void OnOverlaySettingsChanged(object? sender, EventArgs e) => RunOnDispatcher(() =>
    {
        if (_disposed)
        {
            return;
        }

        _viewModel.SyncFromSettings(_settingsCoordinator.CurrentSettings.Overlay);
    });

    private void OnWindowDragCompleted(object? sender, EventArgs e)
    {
        if (_disposed || _applyingPosition)
        {
            return;
        }

        IOverlayWindowHost? window;
        lock (_sync)
        {
            window = _window;
        }

        if (window is null || !window.IsVisible || !_settingsCoordinator.CurrentSettings.Overlay.RememberPosition)
        {
            return;
        }

        var left = window.Left;
        var top = window.Top;
        if (double.IsNaN(left) || double.IsInfinity(left) || double.IsNaN(top) || double.IsInfinity(top))
        {
            return;
        }

        _settingsCoordinator.UpdateOverlay(o => o with { Left = left, Top = top });
    }

    private void RunOnDispatcher(Action action)
    {
        if (_dispatcher is null || _dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.BeginInvoke(action);
    }

    internal static Point ResolvePosition(
        double? savedLeft,
        double? savedTop,
        bool rememberPosition,
        double overlayWidth,
        double overlayHeight,
        Rect virtualBounds,
        Rect primaryWorkArea)
    {
        var width = overlayWidth > 0 ? overlayWidth : DefaultOverlayWidth;
        var height = overlayHeight > 0 ? overlayHeight : DefaultOverlayHeight;

        if (rememberPosition
            && savedLeft is { } x && !double.IsNaN(x) && !double.IsInfinity(x)
            && savedTop is { } y && !double.IsNaN(y) && !double.IsInfinity(y)
            && virtualBounds.Width > 0 && virtualBounds.Height > 0)
        {
            var candidate = new Rect(x, y, width, height);
            var intersection = Rect.Intersect(candidate, virtualBounds);
            if (!intersection.IsEmpty
                && intersection.Width >= Math.Min(MinVisibleWidth, width)
                && intersection.Height >= Math.Min(MinVisibleHeight, height))
            {
                var clampedX = Math.Clamp(x, virtualBounds.Left, Math.Max(virtualBounds.Left, virtualBounds.Right - MinVisibleWidth));
                var clampedY = Math.Clamp(y, virtualBounds.Top, Math.Max(virtualBounds.Top, virtualBounds.Bottom - MinVisibleHeight));
                return new Point(clampedX, clampedY);
            }
        }

        var fallbackLeft = primaryWorkArea.Right - width - DefaultScreenMargin;
        var fallbackTop = primaryWorkArea.Top + DefaultScreenMargin;
        fallbackLeft = Math.Clamp(fallbackLeft, primaryWorkArea.Left, Math.Max(primaryWorkArea.Left, primaryWorkArea.Right - width));
        fallbackTop = Math.Clamp(fallbackTop, primaryWorkArea.Top, Math.Max(primaryWorkArea.Top, primaryWorkArea.Bottom - height));
        return new Point(fallbackLeft, fallbackTop);
    }

    private static (Rect VirtualBounds, Rect PrimaryWorkArea) GetWpfScreenBounds() =>
        (new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight),
         SystemParameters.WorkArea);

    private sealed class WpfOverlayWindowHost(OverlayWindow window) : IOverlayWindowHost
    {
        public bool IsVisible => window.IsVisible;
        public double Left { get => window.Left; set => window.Left = value; }
        public double Top { get => window.Top; set => window.Top = value; }
        public double ActualWidth => window.ActualWidth;
        public double ActualHeight => window.ActualHeight;
        public event EventHandler? DragCompleted { add => window.DragCompleted += value; remove => window.DragCompleted -= value; }
        public event EventHandler? UserClosedOrHidden { add => window.UserClosedOrHidden += value; remove => window.UserClosedOrHidden -= value; }
        public void Show() => window.Show();
        public void Hide() => window.Hide();
        public void CloseForShutdown() => window.CloseForShutdown();
    }
}
