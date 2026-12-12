using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace AutoClicker.App.Services;

public interface IMacroDialogService
{
    string? PickOpenJsonFile();

    string? PickSaveJsonFile(string defaultName);

    bool Confirm(string title, string message);
}

public sealed class MacroDialogService : IMacroDialogService
{
    public string? PickOpenJsonFile()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Macro JSON (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickSaveJsonFile(string defaultName)
    {
        var sanitized = SanitizeFileName(defaultName);
        var dialog = new SaveFileDialog
        {
            Filter = "Macro JSON (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            FileName = string.IsNullOrWhiteSpace(sanitized) ? "macro.json" : $"{sanitized}.json"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool Confirm(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(name.Trim().Select(ch => invalid.Contains(ch) ? '_' : ch));
    }
}
