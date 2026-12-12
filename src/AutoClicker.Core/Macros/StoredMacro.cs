namespace AutoClicker.Core.Macros;

/// <summary>
/// A persisted macro with a stable <see cref="Id"/> that survives renames, edits, and saves.
/// </summary>
public sealed record StoredMacro(
    Guid Id,
    MacroDocument Document,
    DateTimeOffset UpdatedUtc)
{
    public MacroSummary ToSummary() => new(
        Id,
        Document.Name,
        Document.CreatedUtc,
        UpdatedUtc,
        Document.Actions.Count,
        Document.TotalDuration);
}

/// <summary>
/// Lightweight metadata for listing and searching macros in the library without loading all actions.
/// </summary>
public sealed record MacroSummary(
    Guid Id,
    string Name,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    int ActionCount,
    TimeSpan TotalDuration);
