namespace AutoClicker.Core.Navigation;

public sealed record PageDefinition(
    ApplicationPage Id,
    int PlannedPhase,
    string TitleResourceKey,
    string DescriptionResourceKey);
