using PadForge.Domain;

namespace PadForge.Application.Services;

public static class DefaultProfilesFactory
{
    public const string DefaultProfileId = "predeterminado";
    public const string XboxStandardProfileId = "xbox-estandar";
    public const string PlayStationClassicProfileId = "playstation-clasico";
    public const string EFootballExampleProfileId = "efootball-personalizado";
    public const string DataFrogS80EFootballProfileId = "data-frog-s80-efootball";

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
                new ButtonMappingRule(GamepadButtons.X, GamepadButtons.Y),
                new ButtonMappingRule(GamepadButtons.Y, GamepadButtons.X)
            ],
            []),
        new MappingProfile(
            DataFrogS80EFootballProfileId,
            "Data Frog S80 - eFootball",
            string.Empty,
            [
                new ButtonMappingRule(GamepadButtons.X, GamepadButtons.Y),
                new ButtonMappingRule(GamepadButtons.Y, GamepadButtons.X),
                new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B),
                new ButtonMappingRule(GamepadButtons.B, GamepadButtons.A)
            ],
            [])
    ];
}
