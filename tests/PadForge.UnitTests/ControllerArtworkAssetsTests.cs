using System.Text.Json;

namespace PadForge.UnitTests;

public sealed class ControllerArtworkAssetsTests
{
    private static readonly string[] ExpectedAssets =
    [
        "xbox-360.png",
        "dualshock-4.png",
        "xbox-series.png",
        "dualsense.png",
        "switch-pro.png",
        "generic-usb.png"
    ];

    private static readonly string[] RequiredAnchors =
    [
        "north",
        "east",
        "south",
        "west",
        "leftStick",
        "rightStick",
        "dpadCenter"
    ];

    [Fact]
    public void ControllerAssetsAndAnchors_AreCompleteAndWithinBounds()
    {
        var assetsDir = FindAssetsDirectory();
        var anchorsPath = Path.Combine(assetsDir, "anchors.json");

        Assert.True(File.Exists(anchorsPath));

        using var doc = JsonDocument.Parse(File.ReadAllText(anchorsPath));
        var models = doc.RootElement.GetProperty("models");

        foreach (var asset in ExpectedAssets)
        {
            Assert.True(File.Exists(Path.Combine(assetsDir, asset)), $"Missing asset: {asset}");
            Assert.True(models.TryGetProperty(asset, out var entry), $"Missing anchor model: {asset}");

            foreach (var key in RequiredAnchors)
            {
                var pair = entry.GetProperty(key);
                Assert.Equal(2, pair.GetArrayLength());
                var x = pair[0].GetDouble();
                var y = pair[1].GetDouble();
                Assert.InRange(x, 0, 1536);
                Assert.InRange(y, 0, 1024);
            }
        }
    }

    private static string FindAssetsDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PadForge.Desktop", "Assets", "Controllers");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Assets/Controllers directory.");
    }
}
