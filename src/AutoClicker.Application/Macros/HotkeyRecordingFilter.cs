using AutoClicker.Application.Hotkeys;

namespace AutoClicker.Application.Macros;

/// <summary>
/// Keeps this application's own global hotkeys (Start/Stop, Pause/Resume, Emergency Stop) out of recordings,
/// so playing a macro can never re-trigger them. A factory is used to avoid a dependency cycle through the controller.
/// </summary>
public sealed class HotkeyRecordingFilter(Func<IHotkeyManager> manager) : IRecordingFilter
{
    public bool ShouldIgnore(RawInputEvent input)
    {
        if (input.Kind is not (RawInputKind.KeyDown or RawInputKind.KeyUp))
        {
            return false;
        }

        foreach (var entry in manager().Entries)
        {
            if (entry.Binding is { } binding && binding.VirtualKey == input.VirtualKey)
            {
                return true;
            }
        }

        return false;
    }
}
