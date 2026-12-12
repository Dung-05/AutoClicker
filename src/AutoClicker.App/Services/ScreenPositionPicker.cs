using System.Windows;
using AutoClicker.App.Views;
using AutoClicker.Application.Automation;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Automation;

namespace AutoClicker.App.Services;

public sealed class ScreenPositionPicker(
    IMouseInput mouse,
    IScreenInfo screen,
    ILocalizationService localization,
    IAutomationSessionGate? sessionGate = null) : IPositionPicker
{
    public async Task<ScreenPoint?> PickAsync(CancellationToken cancellationToken = default)
    {
        var lease = sessionGate?.TryBeginPicking();
        if (sessionGate is not null && lease is null)
        {
            return null;
        }

        try
        {
            var application = System.Windows.Application.Current
                ?? throw new InvalidOperationException("The WPF application is not available.");

            PositionPickerWindow window = null!;
            await application.Dispatcher.InvokeAsync(() =>
            {
                window = new PositionPickerWindow(mouse, screen.GetVirtualScreenBounds(), localization.GetString("Picker.Hint"));
                window.Show();
                window.Activate();
            });

            using var registration = cancellationToken.Register(() => window.Dispatcher.InvokeAsync(() => window.Complete(null)));
            try
            {
                return await window.Result;
            }
            finally
            {
                await application.Dispatcher.InvokeAsync(() =>
                {
                    window.Complete(null);
                    application.MainWindow?.Activate();
                });
            }
        }
        finally
        {
            lease?.Dispose();
        }
    }
}
