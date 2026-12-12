using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoClicker.Core.Settings;

public sealed class SettingsFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Versioned JSON serialization boundary for <see cref="ApplicationSettings"/>.</summary>
public static class SettingsSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.NormalizeAndValidate();
        return JsonSerializer.Serialize(normalized, Options);
    }

    public static ApplicationSettings Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        ApplicationSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<ApplicationSettings>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new SettingsFormatException("The application settings JSON is not valid.", exception);
        }

        if (settings is null)
        {
            throw new SettingsFormatException("The application settings document is empty.");
        }

        return settings.NormalizeAndValidate();
    }
}
