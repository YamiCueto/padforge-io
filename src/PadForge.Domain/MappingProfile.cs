namespace PadForge.Domain;

public sealed record MappingProfile(
    string ProfileId,
    string Name,
    string TargetDeviceKey,
    IReadOnlyList<ButtonMappingRule> ButtonRules,
    IReadOnlyList<TriggerMappingRule> TriggerRules)
{
    public static MappingProfile Identity(string profileId, string name, string targetDeviceKey) =>
        new(profileId, name, targetDeviceKey, [], []);
}
