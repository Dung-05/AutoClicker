using System.Globalization;
using AutoClicker.Application.Hotkeys;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.App.ViewModels;

/// <summary>Turns hotkey results and statuses into localized, user-readable text.</summary>
internal static class HotkeyText
{
    public static string ActionName(ILocalizationService localization, HotkeyAction action) =>
        localization.GetString($"Hotkeys.Action.{action}");

    public static string Describe(ILocalizationService localization, HotkeyOperationResult result) => result.Error switch
    {
        HotkeyError.None => result.TypingKeyWarning ? localization.GetString("Hotkeys.Warning.Typing") : string.Empty,
        HotkeyError.InvalidCombination => localization.GetString($"Hotkeys.Error.{result.Issue}"),
        HotkeyError.DuplicateInApplication => string.Format(
            CultureInfo.CurrentCulture,
            localization.GetString("Hotkeys.Error.Duplicate"),
            result.ConflictsWith is { } other ? ActionName(localization, other) : string.Empty),
        HotkeyError.RegistrationFailed => Failure(localization, result.Failure, result.NativeError),
        HotkeyError.CannotClearEmergencyStop => localization.GetString("Hotkeys.Error.CannotClearEmergency"),
        HotkeyError.CannotDisableEmergencyStop => localization.GetString("Hotkeys.Error.CannotDisableEmergency"),
        _ => string.Empty
    };

    public static string Failure(ILocalizationService localization, HotkeyRegistrationFailure failure, int nativeError) => failure switch
    {
        HotkeyRegistrationFailure.AlreadyRegistered => localization.GetString("Hotkeys.Error.AlreadyRegistered"),
        HotkeyRegistrationFailure.InvalidCombination => localization.GetString("Hotkeys.Error.InvalidCombination"),
        _ => string.Format(CultureInfo.CurrentCulture, localization.GetString("Hotkeys.Error.Unavailable"), nativeError)
    };
}
