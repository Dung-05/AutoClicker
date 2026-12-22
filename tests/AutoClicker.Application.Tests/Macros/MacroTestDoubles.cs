using AutoClicker.Application.Automation;
using AutoClicker.Application.Macros;
using AutoClicker.Application.Tests.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Macros;

namespace AutoClicker.Application.Tests.Macros;

/// <summary>Mock hook: no native hook is ever installed and nothing is read from the real desktop.</summary>
internal sealed class FakeInputHook : IInputHook
{
    public int InstallCount { get; private set; }

    public int UninstallCount { get; private set; }

    public bool? LastMouse { get; private set; }

    public bool? LastKeyboard { get; private set; }

    public bool IsInstalled { get; private set; }

    public Func<bool>? FailInstall { get; set; }

    public event EventHandler<RawInputEvent>? InputReceived;

    public void Install(bool mouse, bool keyboard)
    {
        if (IsInstalled)
        {
            throw new InvalidOperationException("Already installed.");
        }

        if (FailInstall?.Invoke() == true)
        {
            throw new InvalidOperationException("Hook install failed.");
        }

        IsInstalled = true;
        InstallCount++;
        LastMouse = mouse;
        LastKeyboard = keyboard;
    }

    public void Uninstall()
    {
        if (!IsInstalled)
        {
            return;
        }

        IsInstalled = false;
        UninstallCount++;
    }

    public void Raise(RawInputEvent input) => InputReceived?.Invoke(this, input);

    public void Dispose() => Uninstall();
}

internal sealed class FakeKeyboardInput : IKeyboardInput
{
    private readonly object _lock = new();
    private readonly List<string> _events = [];
    private readonly HashSet<int> _held = [];

    public IReadOnlyList<string> Events
    {
        get { lock (_lock) { return _events.ToArray(); } }
    }

    public int HeldCount
    {
        get { lock (_lock) { return _held.Count; } }
    }

    public void KeyDown(int virtualKey, bool extended)
    {
        lock (_lock)
        {
            _events.Add($"kdown:{virtualKey}");
            _held.Add(virtualKey);
        }
    }

    public void KeyUp(int virtualKey, bool extended)
    {
        lock (_lock)
        {
            _events.Add($"kup:{virtualKey}");
            _held.Remove(virtualKey);
        }
    }
}

internal sealed class DelegateFilter(Func<RawInputEvent, bool> predicate) : IRecordingFilter
{
    public bool ShouldIgnore(RawInputEvent input) => predicate(input);
}

internal sealed class FakeHotkeyManagerForFilter : AutoClicker.Application.Hotkeys.IHotkeyManager
{
    public FakeHotkeyManagerForFilter(int virtualKey)
        : this([new(AutoClicker.Core.Hotkeys.HotkeyAction.EmergencyStop, new AutoClicker.Core.Hotkeys.HotkeyBinding(AutoClicker.Core.Hotkeys.HotkeyModifiers.None, virtualKey), true, AutoClicker.Application.Hotkeys.HotkeyStatus.Registered)])
    {
    }

    public FakeHotkeyManagerForFilter(IReadOnlyList<AutoClicker.Application.Hotkeys.HotkeyEntry> entries)
    {
        Entries = entries;
    }

    public IReadOnlyList<AutoClicker.Application.Hotkeys.HotkeyEntry> Entries { get; }

#pragma warning disable CS0067
    public event EventHandler? Changed;
#pragma warning restore CS0067

    public AutoClicker.Application.Hotkeys.HotkeyEntry Get(AutoClicker.Core.Hotkeys.HotkeyAction action) => Entries[0];

    public void Initialize() { }

    public void Initialize(AutoClicker.Core.Settings.ApplicationSettings settings) { }

    public AutoClicker.Application.Hotkeys.HotkeyOperationResult Assign(AutoClicker.Core.Hotkeys.HotkeyAction action, AutoClicker.Core.Hotkeys.HotkeyBinding binding) => throw new NotSupportedException();

    public AutoClicker.Application.Hotkeys.HotkeyOperationResult Clear(AutoClicker.Core.Hotkeys.HotkeyAction action) => throw new NotSupportedException();

    public AutoClicker.Application.Hotkeys.HotkeyOperationResult SetEnabled(AutoClicker.Core.Hotkeys.HotkeyAction action, bool enabled) => throw new NotSupportedException();

    public void ResetDefaults() { }

    public AutoClicker.Application.Hotkeys.HotkeyOperationResult Retry(AutoClicker.Core.Hotkeys.HotkeyAction action) => throw new NotSupportedException();

    public void BeginCapture(AutoClicker.Core.Hotkeys.HotkeyAction editing) { }

    public void EndCapture() { }

    public void Dispose() { }
}

internal static class MacroTestData
{
    public static MacroAction Move(int x, int y, int delayMs = 0) =>
        new() { Type = MacroActionType.MouseMove, Position = new ScreenPoint(x, y), DelayBefore = TimeSpan.FromMilliseconds(delayMs) };

    public static MacroAction Click(int x, int y, MouseButton button = MouseButton.Left, int delayMs = 0, int holdMs = 0) =>
        new()
        {
            Type = MacroActionType.MouseClick,
            Position = new ScreenPoint(x, y),
            Button = button,
            DelayBefore = TimeSpan.FromMilliseconds(delayMs),
            Duration = TimeSpan.FromMilliseconds(holdMs)
        };

    public static MacroAction Down(MouseButton button, int delayMs = 0) =>
        new() { Type = MacroActionType.MouseDown, Position = new ScreenPoint(1, 1), Button = button, DelayBefore = TimeSpan.FromMilliseconds(delayMs) };

    public static MacroAction Up(MouseButton button, int delayMs = 0) =>
        new() { Type = MacroActionType.MouseUp, Position = new ScreenPoint(1, 1), Button = button, DelayBefore = TimeSpan.FromMilliseconds(delayMs) };

    public static MacroAction KeyDown(int vk, int delayMs = 0) =>
        new() { Type = MacroActionType.KeyDown, VirtualKey = vk, DelayBefore = TimeSpan.FromMilliseconds(delayMs) };

    public static MacroAction KeyUp(int vk, int delayMs = 0) =>
        new() { Type = MacroActionType.KeyUp, VirtualKey = vk, DelayBefore = TimeSpan.FromMilliseconds(delayMs) };

    public static MacroDocument Doc(params MacroAction[] actions) => new() { Name = "t", Actions = actions };
}
