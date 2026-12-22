using PadForge.Domain;

namespace PadForge.Application.Services;

public static class DefaultProfilesFactory
{
    public const string DefaultProfileId = "predeterminado";
    public const string XboxStandardProfileId = "xbox-estandar";
    public const string PlayStationClassicProfileId = "playstation-clasico";
    public const string EFootballExampleProfileId = "efootball-personalizado";

    public static IReadOnlyList<MappingProfile> CreateSeedProfiles() =>
    [
        MappingProfile.Identity(DefaultProfileId, "Predeterminado", string.Empty),
        MappingProfile.Identity(XboxStandardProfileId, "Xbox estándar", string.Empty),
        MappingProfile.Identity(PlayStationClassicProfileId, "PlayStation clásico", string.Empty),
        new MappingProfile(
            EFootballExampleProfileId,
            "eFootball personalizado",
            string.Empty,
            [
                new ButtonMappingRule(GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder),
                new ButtonMappingRule(GamepadButtons.RightShoulder, GamepadButtons.LeftShoulder),
                new ButtonMappingRule(GamepadButtons.X, GamepadButtons.Y),
                new ButtonMappingRule(GamepadButtons.Y, GamepadButtons.X)
            ],
            [])
    ];
}
