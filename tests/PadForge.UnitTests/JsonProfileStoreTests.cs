using PadForge.Domain;
using PadForge.Infrastructure.Persistence;

namespace PadForge.UnitTests;

public sealed class JsonProfileStoreTests
{
    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsProfile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"padforge-tests-{Guid.NewGuid():N}");
        try
        {
            var store = new JsonProfileStore(tempDir);
            var profile = new MappingProfile(
                "unit-test-profile",
                "Unit Test Profile",
                "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)],
                [new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right, 20)]);

            await store.SaveAsync(profile, CancellationToken.None);
            var loaded = await store.LoadAsync("unit-test-profile", CancellationToken.None);
            var listed = await store.ListAsync(CancellationToken.None);

            Assert.NotNull(loaded);
            Assert.Equal(profile.ProfileId, loaded.ProfileId);
            Assert.Equal(profile.Name, loaded.Name);
            Assert.Equal(profile.TargetDeviceKey, loaded.TargetDeviceKey);
            Assert.Single(loaded.ButtonRules);
            Assert.Equal(GamepadButtons.B, loaded.ButtonRules[0].Target);
            Assert.Single(loaded.TriggerRules);
            Assert.Equal((byte)20, loaded.TriggerRules[0].ActivationThreshold);
            Assert.Single(listed);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("sub/file")]
    [InlineData("sub\\file")]
    [InlineData("")]
    public async Task LoadAsync_InvalidProfileId_ThrowsArgumentException(string profileId)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"padforge-tests-{Guid.NewGuid():N}");
        var store = new JsonProfileStore(tempDir);

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.LoadAsync(profileId, CancellationToken.None));
    }
}
