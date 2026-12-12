using AutoClicker.Core.Macros;

namespace AutoClicker.Application.Macros;

/// <summary>
/// Validated JSON v1 import/export for macros.
/// Imported macros are never executed automatically and never overwrite existing library entries.
/// </summary>
public interface IMacroTransferService
{
    string ExportJson(MacroDocument document);

    MacroDocument ParseAndValidateImport(string json);
}

public sealed class MacroTransferService : IMacroTransferService
{
    public string ExportJson(MacroDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var issues = document.Validate();
        if (issues.Count > 0)
        {
            throw new MacroFormatException($"Cannot export an invalid macro ({issues[0].Code}).");
        }

        return MacroSerializer.Serialize(document);
    }

    public MacroDocument ParseAndValidateImport(string json)
    {
        var document = MacroSerializer.Deserialize(json);
        var issues = document.Validate();
        if (issues.Count > 0)
        {
            throw new MacroFormatException($"The imported macro is invalid ({issues[0].Code} at index {issues[0].Index}).");
        }

        return document;
    }
}
