using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using PadForge.Domain;

namespace PadForge.Desktop.Controls;

public sealed record ControllerGeometry(double CanvasWidth, double CanvasHeight, double FaceRadius, double StickRadius, double DPadArmOffset);

public sealed record ControllerArtwork(
    ControllerLayoutId LayoutId,
    string AssetFileName,
    string PackUri,
    string DisplayName,
    string Nomenclature,
    bool IsBlankFaceButtons,
    ControllerGeometry Geometry);

public sealed record ControllerHitZone(LogicalInput Input, double CenterX, double CenterY, double Radius);

public sealed record ControllerVisualState(
    GamepadState LiveState,
    LogicalInput? SelectedInput,
    IReadOnlySet<LogicalInput>? RemappedInputs,
    string? SelectedCalloutText);

public static class ControllerArtworkCatalog
{
    private const double CanvasW = 1536;
    private const double CanvasH = 1024;

    private static readonly Dictionary<string, AnchorModel> LoadedAnchors = LoadAnchors();
    private static readonly Dictionary<string, BitmapImage> BitmapCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly ControllerArtwork[] AllArtwork =
    [
        new(ControllerLayoutId.Xbox360, "xbox-360.png", Pack("xbox-360.png"), "Xbox 360", "LB / RB · LT / RT", false, new(CanvasW, CanvasH, 60, 108, 92)),
        new(ControllerLayoutId.DualShock4, "dualshock-4.png", Pack("dualshock-4.png"), "DualShock 4", "L1 / R1 · L2 / R2", false, new(CanvasW, CanvasH, 60, 102, 92)),
        new(ControllerLayoutId.XboxSeries, "xbox-series.png", Pack("xbox-series.png"), "Xbox One / Series", "LB / RB · LT / RT", false, new(CanvasW, CanvasH, 56, 100, 90)),
        new(ControllerLayoutId.XboxOne, "xbox-series.png", Pack("xbox-series.png"), "Xbox One", "LB / RB · LT / RT", false, new(CanvasW, CanvasH, 56, 100, 90)),
        new(ControllerLayoutId.DualSense, "dualsense.png", Pack("dualsense.png"), "DualSense", "L1 / R1 · L2 / R2", false, new(CanvasW, CanvasH, 58, 98, 90)),
        new(ControllerLayoutId.SwitchPro, "switch-pro.png", Pack("switch-pro.png"), "Switch Pro", "L / R · ZL / ZR", false, new(CanvasW, CanvasH, 58, 104, 88)),
        new(ControllerLayoutId.Generic, "generic-usb.png", Pack("generic-usb.png"), "Genérico USB", "Personalizable", true, new(CanvasW, CanvasH, 58, 100, 90))
    ];

    public static IReadOnlyList<ControllerArtwork> GalleryCards { get; } =
    [
        Get(ControllerLayoutId.Xbox360),
        Get(ControllerLayoutId.DualShock4),
        Get(ControllerLayoutId.XboxSeries),
        Get(ControllerLayoutId.DualSense),
        Get(ControllerLayoutId.SwitchPro),
        Get(ControllerLayoutId.Generic)
    ];

    public static ControllerArtwork Get(ControllerLayoutId id)
    {
        for (var i = 0; i < AllArtwork.Length; i++)
        {
            if (AllArtwork[i].LayoutId == id)
            {
                return AllArtwork[i];
            }
        }

        return AllArtwork[0];
    }

    public static IReadOnlyList<ControllerHitZone> GetHitZones(ControllerLayoutId id)
    {
        var artwork = Get(id);
        var g = artwork.Geometry;
        if (!LoadedAnchors.TryGetValue(artwork.AssetFileName, out var a))
        {
            return [];
        }

        var dpadX = a.DpadCenter[0];
        var dpadY = a.DpadCenter[1];
        var offset = g.DPadArmOffset;

        return
        [
            new(LogicalInput.Y, a.North[0], a.North[1], g.FaceRadius),
            new(LogicalInput.B, a.East[0], a.East[1], g.FaceRadius),
            new(LogicalInput.A, a.South[0], a.South[1], g.FaceRadius),
            new(LogicalInput.X, a.West[0], a.West[1], g.FaceRadius),
            new(LogicalInput.LeftThumb, a.LeftStick[0], a.LeftStick[1], g.StickRadius),
            new(LogicalInput.RightThumb, a.RightStick[0], a.RightStick[1], g.StickRadius),
            new(LogicalInput.DPadUp, dpadX, dpadY - offset, 46),
            new(LogicalInput.DPadDown, dpadX, dpadY + offset, 46),
            new(LogicalInput.DPadLeft, dpadX - offset, dpadY, 46),
            new(LogicalInput.DPadRight, dpadX + offset, dpadY, 46)
        ];
    }

    public static BitmapImage LoadBitmap(string packUri)
    {
        if (BitmapCache.TryGetValue(packUri, out var cached))
        {
            return cached;
        }

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(packUri, UriKind.Absolute);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        BitmapCache[packUri] = bmp;
        return bmp;
    }

    private static string Pack(string fileName) =>
        $"pack://application:,,,/PadForge.Desktop;component/Assets/Controllers/{fileName}";

    private static Dictionary<string, AnchorModel> LoadAnchors()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/PadForge.Desktop;component/Assets/Controllers/anchors.json");
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo?.Stream is not null)
            {
                using var doc = JsonDocument.Parse(streamInfo.Stream);
                return ParseAnchors(doc.RootElement);
            }
        }
        catch
        {
        }

        return new Dictionary<string, AnchorModel>(StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, AnchorModel> ParseAnchors(JsonElement root)
    {
        var dict = new Dictionary<string, AnchorModel>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty("models", out var models))
        {
            return dict;
        }

        foreach (var prop in models.EnumerateObject())
        {
            var m = prop.Value;
            dict[prop.Name] = new AnchorModel(
                ReadPair(m, "north"),
                ReadPair(m, "east"),
                ReadPair(m, "south"),
                ReadPair(m, "west"),
                ReadPair(m, "leftStick"),
                ReadPair(m, "rightStick"),
                ReadPair(m, "dpadCenter"));
        }

        return dict;
    }

    private static double[] ReadPair(JsonElement obj, string name)
    {
        var arr = obj.GetProperty(name);
        return [arr[0].GetDouble(), arr[1].GetDouble()];
    }

    private sealed record AnchorModel(
        double[] North,
        double[] East,
        double[] South,
        double[] West,
        double[] LeftStick,
        double[] RightStick,
        double[] DpadCenter);
}
