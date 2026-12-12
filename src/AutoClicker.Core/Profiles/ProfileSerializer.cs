using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoClicker.Core.Profiles;

public sealed class ProfileFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Versioned JSON serialization boundary for <see cref="AutomationProfile"/> and <see cref="ProfileIndex"/>.
/// </summary>
public static class ProfileSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize(AutomationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var normalized = profile.NormalizeAndValidate();
        return JsonSerializer.Serialize(normalized, Options);
    }

    public static AutomationProfile Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        AutomationProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<AutomationProfile>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new ProfileFormatException("The profile JSON is not valid.", exception);
        }

        if (profile is null)
        {
            throw new ProfileFormatException("The profile document is empty.");
        }

        return profile.NormalizeAndValidate();
    }

    public static string SerializeIndex(ProfileIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var normalized = index.NormalizeAndValidate();
        return JsonSerializer.Serialize(normalized, Options);
    }

    public static ProfileIndex DeserializeIndex(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        ProfileIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<ProfileIndex>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new ProfileFormatException("The profile index JSON is not valid.", exception);
        }

        if (index is null)
        {
            throw new ProfileFormatException("The profile index document is empty.");
        }

        return index.NormalizeAndValidate();
    }
}
