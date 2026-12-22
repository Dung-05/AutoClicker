using System.Drawing;
using System.Windows.Threading;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using WinForms = System.Windows.Forms;

namespace AutoClicker.App.Services;

internal enum TrayMenuCommand
{
    ShowMainWindow,
    ToggleOverlay,
    StartOrResume,
    Pause,
    StopAutomation,
    StartRecording,
    Settings,
    Exit
}

internal interface ITrayIconHost : IDisposable
{
    event EventHandler? DoubleClicked;
    event EventHandler? MenuOpening;
    event EventHandler<TrayMenuCommand>? CommandInvoked;
    void SetTooltip(string text);
    void SetMenuItem(TrayMenuCommand command, string text, bool enabled);
    void Show();
}

/// <summary>
/// Owns the single Windows notification-area icon and localized context menu for Background Mode.
/// </summary>
public sealed class SystemTrayService : IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly DashboardViewModel _dashboard;
    private readonly MacroRecorderViewModel _macroRecorder;
    private readonly OverlayViewModel _overlayViewModel;
    private readonly IAutomationController _automationController;
    private readonly IAutomationSessionGate _sessionGate;
    private readonly Action _showMainWindow;
    private readonly Action _openSettings;
    private readonly Action _toggleOverlay;
    private readonly Action _requestExit;
    private readonly Func<ITrayIconHost> _hostFactory;
    private readonly Dispatcher? _dispatcher;
    private readonly object _sync = new();

    private ITrayIconHost? _host;
    private bool _initialized;
    private bool _disposed;

    public SystemTrayService(
        ILocalizationService localization,
        DashboardViewModel dashboard,
        MacroRecorderViewModel macroRecorder,
        OverlayViewModel overlayViewModel,
        OverlayCoordinator overlayCoordinator,
        IAutomationController automationController,
        IAutomationSessionGate sessionGate,
        Action showMainWindow,
        Action openSettings,
        Action requestExit)
        : this(
            localization,
            dashboard,
            macroRecorder,
            overlayViewModel,
            automationController,
            sessionGate,
            showMainWindow,
            openSettings,
            () => overlayCoordinator.Toggle(),
            requestExit,
            () => new WinFormsTrayIconHost(),
            System.Windows.Application.Current?.Dispatcher)
    {
    }

    internal SystemTrayService(
        ILocalizationService localization,
        DashboardViewModel dashboard,
        MacroRecorderViewModel macroRecorder,
        OverlayViewModel overlayViewModel,
        IAutomationController automationController,
        IAutomationSessionGate sessionGate,
        Action showMainWindow,
        Action openSettings,
        Action toggleOverlay,
        Action requestExit,
        Func<ITrayIconHost> hostFactory,
        Dispatcher? dispatcher = null)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
        _macroRecorder = macroRecorder ?? throw new ArgumentNullException(nameof(macroRecorder));
        _overlayViewModel = overlayViewModel ?? throw new ArgumentNullException(nameof(overlayViewModel));
        _automationController = automationController ?? throw new ArgumentNullException(nameof(automationController));
        _sessionGate = sessionGate ?? throw new ArgumentNullException(nameof(sessionGate));
        _showMainWindow = showMainWindow ?? throw new ArgumentNullException(nameof(showMainWindow));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        _toggleOverlay = toggleOverlay ?? throw new ArgumentNullException(nameof(toggleOverlay));
        _requestExit = requestExit ?? throw new ArgumentNullException(nameof(requestExit));
        _hostFactory = hostFactory ?? throw new ArgumentNullException(nameof(hostFactory));
        _dispatcher = dispatcher;
    }

    public bool IsInitialized
    {
        get { lock (_sync) { return _initialized && !_disposed; } }
    }

    public void Initialize()
    {
        lock (_sync)
        {
            if (_disposed || _initialized)
            {
                return;
            }

            _initialized = true;
            _host = _hostFactory();
        }

        _host.DoubleClicked += OnDoubleClicked;
        _host.MenuOpening += OnMenuOpening;
        _host.CommandInvoked += OnCommandInvoked;
        _localization.LanguageChanged += OnLanguageChanged;

        RefreshMenu();
        _host.Show();
    }

    public void RefreshMenu()
    {
        ITrayIconHost? host;
        lock (_sync)
        {
            if (_disposed || !_initialized || _host is null)
            {
                return;
            }

            host = _host;
        }

        host.SetTooltip(_localization.GetString("Application.Title"));
        host.SetMenuItem(TrayMenuCommand.ShowMainWindow, _localization.GetString("Tray.ShowMainWindow"), true);
        host.SetMenuItem(
            TrayMenuCommand.ToggleOverlay,
            _overlayViewModel.IsVisible
                ? _localization.GetString("Tray.HideOverlay")
                : _localization.GetString("Tray.ShowOverlay"),
            true);

        var canStartOrResume = CanStartOrResume();
        host.SetMenuItem(TrayMenuCommand.StartOrResume, _localization.GetString("Tray.StartResume"), canStartOrResume);

        var canPause = _dashboard.PauseCommand.CanExecute(null)
            || _macroRecorder.PausePlaybackCommand.CanExecute(null)
            || _macroRecorder.PauseRecordingCommand.CanExecute(null);
        host.SetMenuItem(TrayMenuCommand.Pause, _localization.GetString("Tray.Pause"), canPause);

        var canStop = _sessionGate.HasActiveSession
            || _sessionGate.IsRecording
            || _dashboard.IsSessionActive
            || _macroRecorder.IsRecordingActive
            || _macroRecorder.IsPlaybackActive;
        host.SetMenuItem(TrayMenuCommand.StopAutomation, _localization.GetString("Tray.StopAutomation"), canStop);

        var canRecord = !_sessionGate.IsBusy
            && !_sessionGate.IsRecording
            && _macroRecorder.StartRecordingCommand.CanExecute(null);
        host.SetMenuItem(TrayMenuCommand.StartRecording, _localization.GetString("Tray.StartRecording"), canRecord);

        host.SetMenuItem(TrayMenuCommand.Settings, _localization.GetString("Tray.Settings"), true);
        host.SetMenuItem(TrayMenuCommand.Exit, _localization.GetString("Tray.Exit"), true);
    }

    internal void ExecuteCommand(TrayMenuCommand command)
    {
        if (_disposed)
        {
            return;
        }

        switch (command)
        {
            case TrayMenuCommand.ShowMainWindow:
                _showMainWindow();
                break;

            case TrayMenuCommand.ToggleOverlay:
                _toggleOverlay();
                break;

            case TrayMenuCommand.StartOrResume:
                ExecuteStartOrResume();
                break;

            case TrayMenuCommand.Pause:
                ExecutePause();
                break;

            case TrayMenuCommand.StopAutomation:
                _ = _automationController.EmergencyStopAsync();
                break;

            case TrayMenuCommand.StartRecording:
                if (!_sessionGate.IsBusy && !_sessionGate.IsRecording && _macroRecorder.StartRecordingCommand.CanExecute(null))
                {
                    _macroRecorder.StartRecordingCommand.Execute(null);
                }
                break;

            case TrayMenuCommand.Settings:
                _openSettings();
                break;

            case TrayMenuCommand.Exit:
                _requestExit();
                break;
        }
    }

    public void Dispose()
    {
        ITrayIconHost? host;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            host = _host;
            _host = null;
        }

        _localization.LanguageChanged -= OnLanguageChanged;
        if (host is not null)
        {
            host.DoubleClicked -= OnDoubleClicked;
            host.MenuOpening -= OnMenuOpening;
            host.CommandInvoked -= OnCommandInvoked;
            host.Dispose();
        }
    }

    private bool CanStartOrResume()
    {
        if (_dashboard.IsSessionActive)
        {
            return _dashboard.ResumeCommand.CanExecute(null);
        }

        if (_macroRecorder.IsPlaybackActive)
        {
            return _macroRecorder.ResumePlaybackCommand.CanExecute(null);
        }

        if (_macroRecorder.IsRecordingActive)
        {
            return _macroRecorder.ResumeRecordingCommand.CanExecute(null);
        }

        if (_sessionGate.IsBusy || _sessionGate.IsRecording)
        {
            return false;
        }

        return _overlayViewModel.IsMacroMode
            ? _macroRecorder.PlayCommand.CanExecute(null)
            : _dashboard.StartCommand.CanExecute(null);
    }

    private void ExecuteStartOrResume()
    {
        if (_dashboard.IsSessionActive)
        {
            if (_dashboard.ResumeCommand.CanExecute(null))
            {
                _dashboard.ResumeCommand.Execute(null);
            }
            return;
        }

        if (_macroRecorder.IsPlaybackActive)
        {
            if (_macroRecorder.ResumePlaybackCommand.CanExecute(null))
            {
                _macroRecorder.ResumePlaybackCommand.Execute(null);
            }
            return;
        }

        if (_macroRecorder.IsRecordingActive)
        {
            if (_macroRecorder.ResumeRecordingCommand.CanExecute(null))
            {
                _macroRecorder.ResumeRecordingCommand.Execute(null);
            }
            return;
        }

        if (_sessionGate.IsBusy || _sessionGate.IsRecording)
        {
            return;
        }

        if (_overlayViewModel.IsMacroMode)
        {
            if (_macroRecorder.PlayCommand.CanExecute(null))
            {
                _macroRecorder.PlayCommand.Execute(null);
            }
        }
        else if (_dashboard.StartCommand.CanExecute(null))
        {
            _dashboard.StartCommand.Execute(null);
        }
    }

    private void ExecutePause()
    {
        if (_dashboard.PauseCommand.CanExecute(null))
        {
            _dashboard.PauseCommand.Execute(null);
        }
        else if (_macroRecorder.PausePlaybackCommand.CanExecute(null))
        {
            _macroRecorder.PausePlaybackCommand.Execute(null);
        }
        else if (_macroRecorder.PauseRecordingCommand.CanExecute(null))
        {
            _macroRecorder.PauseRecordingCommand.Execute(null);
        }
    }

    private void OnDoubleClicked(object? sender, EventArgs e) => RunOnDispatcher(_showMainWindow);

    private void OnMenuOpening(object? sender, EventArgs e) => RunOnDispatcher(RefreshMenu);

    private void OnCommandInvoked(object? sender, TrayMenuCommand command) => RunOnDispatcher(() => ExecuteCommand(command));

    private void OnLanguageChanged(object? sender, EventArgs e) => RunOnDispatcher(RefreshMenu);

    private void RunOnDispatcher(Action action)
    {
        if (_disposed)
        {
            return;
        }

        if (_dispatcher is null || _dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(action);
        }
    }

    private sealed class WinFormsTrayIconHost : ITrayIconHost
    {
        private readonly WinForms.NotifyIcon _notifyIcon;
        private readonly WinForms.ContextMenuStrip _menu;
        private readonly Dictionary<TrayMenuCommand, WinForms.ToolStripMenuItem> _items = [];
        private bool _disposed;

        public WinFormsTrayIconHost()
        {
            _menu = new WinForms.ContextMenuStrip();
            _menu.Opening += (_, _) => MenuOpening?.Invoke(this, EventArgs.Empty);

            AddItem(TrayMenuCommand.ShowMainWindow);
            AddItem(TrayMenuCommand.ToggleOverlay);
            _menu.Items.Add(new WinForms.ToolStripSeparator());
            AddItem(TrayMenuCommand.StartOrResume);
            AddItem(TrayMenuCommand.Pause);
            AddItem(TrayMenuCommand.StopAutomation);
            AddItem(TrayMenuCommand.StartRecording);
            _menu.Items.Add(new WinForms.ToolStripSeparator());
            AddItem(TrayMenuCommand.Settings);
            AddItem(TrayMenuCommand.Exit);

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = ResolveAppIcon(),
                ContextMenuStrip = _menu,
                Visible = false
            };
            _notifyIcon.DoubleClick += (_, _) => DoubleClicked?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? DoubleClicked;
        public event EventHandler? MenuOpening;
        public event EventHandler<TrayMenuCommand>? CommandInvoked;

        public void SetTooltip(string text)
        {
            if (!_disposed)
            {
                // NotifyIcon.Text has a 63-character limit on Windows.
                _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
            }
        }

        public void SetMenuItem(TrayMenuCommand command, string text, bool enabled)
        {
            if (!_disposed && _items.TryGetValue(command, out var item))
            {
                item.Text = text;
                item.Enabled = enabled;
            }
        }

        public void Show()
        {
            if (!_disposed)
            {
                _notifyIcon.Visible = true;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
        }

        private void AddItem(TrayMenuCommand command)
        {
            var item = new WinForms.ToolStripMenuItem();
            item.Click += (_, _) => CommandInvoked?.Invoke(this, command);
            _items[command] = item;
            _menu.Items.Add(item);
        }

        private static Icon ResolveAppIcon()
        {
            try
            {
                var processPath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(processPath))
                {
                    return Icon.ExtractAssociatedIcon(processPath) ?? SystemIcons.Application;
                }
            }
            catch
            {
                // Fallback to default system application icon.
            }

            return SystemIcons.Application;
        }
    }
}
