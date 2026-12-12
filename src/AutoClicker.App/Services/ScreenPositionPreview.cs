using AutoClicker.App.Views;
using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;

namespace AutoClicker.App.Services;

/// <summary>Shows a click-through marker at a screen position for a short time. Sends no input.</summary>
public sealed class ScreenPositionPreview : IPositionPreview
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(1500);

    public async Task ShowAsync(ScreenPoint point, CancellationToken cancellationToken = default)
    {
        var application = System.Windows.Application.Current
            ?? throw new InvalidOperationException("The WPF application is not available.");

        PositionMarkerWindow window = null!;
        await application.Dispatcher.InvokeAsync(() =>
        {
            window = new PositionMarkerWindow(point);
            window.Show();
        });

        try
        {
            await Task.Delay(Duration, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await application.Dispatcher.InvokeAsync(window.Close);
        }
    }
}
