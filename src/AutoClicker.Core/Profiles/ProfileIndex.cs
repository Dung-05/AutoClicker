namespace AutoClicker.Core.Profiles;

/// <summary>
/// Tracks the active and fallback default profile identifiers.
/// </summary>
public sealed record ProfileIndex
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public Guid ActiveProfileId { get; init; }

    public Guid DefaultProfileId { get; init; }

    public ProfileIndex NormalizeAndValidate()
    {
        if (Version != CurrentVersion)
        {
            throw new ProfileFormatException($"Unsupported profile index version {Version}.");
        }

        if (ActiveProfileId == Guid.Empty)
        {
            throw new ProfileFormatException("ActiveProfileId cannot be empty.");
        }

        if (DefaultProfileId == Guid.Empty)
        {
            throw new ProfileFormatException("DefaultProfileId cannot be empty.");
        }

        return this;
    }
}
