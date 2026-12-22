using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Persistence;

namespace PadForge.UnitTests;

public sealed class DevicePreferencesAndProfilesTests
{
    [Fact]
    public async Task ProfileStore_SupportsSaveListDeleteExportAndImport()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"padforge-s3-{Guid.NewGuid():N}");
        var exportFile = Path.Combine(dir, "exported", "copy.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(exportFile)!);
            var store = new JsonProfileStore(Path.Combine(dir, "profiles"));

            foreach (var seed in DefaultProfilesFactory.CreateSeedProfiles())
            {
                await store.SaveAsync(seed, CancellationToken.None);
            }

            var list = await store.ListAsync(CancellationToken.None);
            Assert.Equal(4, list.Count);

            var efootball = await store.LoadAsync(DefaultProfilesFactory.EFootballExampleProfileId, CancellationToken.None);
            Assert.NotNull(efootball);
            await store.ExportToFileAsync(efootball, exportFile, CancellationToken.None);

            var imported = await store.ImportFromFileAsync(exportFile, CancellationToken.None);
            Assert.NotNull(imported);
            Assert.Equal(efootball.Name, imported.Name);

            await store.DeleteAsync(DefaultProfilesFactory.XboxStandardProfileId, CancellationToken.None);
            var afterDelete = await store.ListAsync(CancellationToken.None);
            Assert.Equal(3, afterDelete.Count);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DevicePreferencesStore_PreservesIndependentSettingsForTwoControllers()
    {
        var file = Path.Combine(Path.GetTempPath(), $"padforge-prefs-{Guid.NewGuid():N}", "device-preferences.json");
        try
        {
            var store = new JsonDevicePreferencesStore(file);
            DevicePreferences[] prefs =
            [
                new("loc:USB(2)", "Jugador 1", ControllerLayoutId.Xbox360, DefaultProfilesFactory.XboxStandardProfileId),
                new("loc:USB(7)", "Jugador 2", ControllerLayoutId.DualShock4, DefaultProfilesFactory.PlayStationClassicProfileId)
            ];

            await store.SaveAllAsync(prefs, CancellationToken.None);
            var loaded = await store.LoadAllAsync(CancellationToken.None);

            Assert.Equal(2, loaded.Count);
            Assert.Equal("Jugador 1", loaded[0].CustomName);
            Assert.Equal(ControllerLayoutId.Xbox360, loaded[0].VisualLayout);
            Assert.Equal("Jugador 2", loaded[1].CustomName);
            Assert.Equal(ControllerLayoutId.DualShock4, loaded[1].VisualLayout);
        }
        finally
        {
            var dir = Path.GetDirectoryName(file);
            if (dir is not null && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
