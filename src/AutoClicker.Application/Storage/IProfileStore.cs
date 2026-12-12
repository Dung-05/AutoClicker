using AutoClicker.Core.Profiles;

namespace AutoClicker.Application.Storage;

/// <summary>
/// Loads and persists <see cref="AutomationProfile"/> documents and <see cref="ProfileIndex"/>
/// in the active application data directory.
/// </summary>
public interface IProfileStore
{
    string ProfilesDirectory { get; }

    string IndexPath { get; }

    string GetProfilePath(Guid profileId);

    ProfileIndex? LoadIndex();

    void SaveIndex(ProfileIndex index);

    IReadOnlyList<AutomationProfile> ListProfiles();

    AutomationProfile? LoadProfile(Guid profileId);

    void SaveProfile(AutomationProfile profile);

    bool DeleteProfile(Guid profileId);
}
