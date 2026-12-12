using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.App.Views;

/// <summary>
/// A read-only box that records a key combination. It focuses itself when shown and reports every key press to
/// <see cref="CaptureCommand"/> as a <see cref="HotkeyCaptureResult"/>; the interpretation lives in <see cref="HotkeyCapture"/>.
/// </summary>
public sealed class HotkeyCaptureBox : TextBox
{
    public static readonly DependencyProperty CaptureCommandProperty =
        DependencyProperty.Register(nameof(CaptureCommand), typeof(ICommand), typeof(HotkeyCaptureBox));

    public HotkeyCaptureBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        Loaded += (_, _) => FocusWhenVisible();
        IsVisibleChanged += (_, _) => FocusWhenVisible();
    }

    private void FocusWhenVisible()
    {
        if (IsVisible)
        {
            Dispatcher.BeginInvoke(() => Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    public ICommand? CaptureCommand
    {
        get => (ICommand?)GetValue(CaptureCommandProperty);
        set => SetValue(CaptureCommandProperty, value);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };

        if (key == Key.None)
        {
            return;
        }

        e.Handled = true;
        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        var result = HotkeyCapture.Process(virtualKey, ToModifiers(Keyboard.Modifiers));
        if (CaptureCommand is { } command && command.CanExecute(result))
        {
            command.Execute(result);
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        e.Handled = true;
    }

    private static HotkeyModifiers ToModifiers(ModifierKeys keys)
    {
        var modifiers = HotkeyModifiers.None;
        if (keys.HasFlag(ModifierKeys.Control))
        {
            modifiers |= HotkeyModifiers.Control;
        }

        if (keys.HasFlag(ModifierKeys.Alt))
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if (keys.HasFlag(ModifierKeys.Shift))
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (keys.HasFlag(ModifierKeys.Windows))
        {
            modifiers |= HotkeyModifiers.Windows;
        }

        return modifiers;
    }
}
