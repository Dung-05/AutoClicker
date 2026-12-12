using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoClicker.Core.Macros;

public sealed class MacroFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Versioned JSON boundary for macro documents. Storage (Phase 6) builds on this.</summary>
public static class MacroSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize(MacroDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, Options);
    }

    public static MacroDocument Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        MacroDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<MacroDocument>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new MacroFormatException("The macro document is not valid.", exception);
        }

        if (document is null)
        {
            throw new MacroFormatException("The macro document is empty.");
        }

        if (document.Version != MacroDocument.CurrentVersion)
        {
            throw new MacroFormatException($"Unsupported macro version {document.Version}.");
        }

        return document;
    }
}
