using System.Globalization;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Macros;

namespace AutoClicker.App.ViewModels;

public static class MacroActionFormatter
{
    public static string Describe(MacroAction action, ILocalizationService localization, string nullPositionFallback = "-")
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(nullPositionFallback);

        string Format(string key, params object[] args) =>
            string.Format(CultureInfo.CurrentCulture, localization.GetString(key), args);

        var pos = action.Position is { } p
            ? $"({p.X}, {p.Y})"
            : nullPositionFallback;
        var buttonName = action.Button is { } btn
            ? localization.GetString($"Mouse.{btn}")
            : string.Empty;

        return action.Type switch
        {
            MacroActionType.MouseMove => Format("Macro.Action.MouseMove", pos),
            MacroActionType.MouseDown => Format("Macro.Action.MouseDown", buttonName, pos),
            MacroActionType.MouseUp => Format("Macro.Action.MouseUp", buttonName, pos),
            MacroActionType.MouseClick => Format("Macro.Action.MouseClick", buttonName, pos),
            MacroActionType.KeyDown => Format("Macro.Action.KeyDown", action.VirtualKey ?? 0),
            MacroActionType.KeyUp => Format("Macro.Action.KeyUp", action.VirtualKey ?? 0),
            MacroActionType.Delay => Format("Macro.Action.Delay", (int)Math.Round(action.DelayBefore.TotalMilliseconds)),
            _ => action.Type.ToString()
        };
    }
}
