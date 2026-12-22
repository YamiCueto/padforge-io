using System.Text.Json;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Windows;

namespace PadForge.IsolationProbe;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static async Task<int> Main(string[] args)
    {
        var jsonOutput = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
        var xinputProbe = new XInputDiagnosticProbe();
        var enumerator = new Win32PnPDeviceEnumerator();
        var resolver = new PnPDeviceIdentityResolver();
        using var gameInput = new GameInputV4PhysicalCaptureSource(enumerator);

        var xinputSlots = xinputProbe.ReadAllSlots();
        var connectedXInput = xinputSlots.Where(s => s.IsConnected).ToArray();

        var hidDevices = enumerator.EnumerateHidGamepads();
        var physicalCount = 0;
        var virtualCount = 0;
        var accessiblePhysical = 0;
        var accessibleVirtual = 0;
        var deviceReports = new List<ProbeDeviceReport>();

        foreach (var d in hidDevices)
        {
            var identity = resolver.Resolve(d);
            var canOpen = CanOpenReadHandle(d.DevicePath);
            if (identity.Origin == DeviceOrigin.Physical)
            {
                physicalCount++;
                if (canOpen)
                {
                    accessiblePhysical++;
                }
            }
            else if (identity.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown)
            {
                virtualCount++;
                if (canOpen)
                {
                    accessibleVirtual++;
                }
            }

            deviceReports.Add(new ProbeDeviceReport(
                identity.Origin.ToString(),
                identity.InstanceId,
                identity.PersistentKey,
                d.ParentInstanceId,
                canOpen));
        }

        gameInput.EnsureInitialized();
        var giDeviceCount = 0;
        if (gameInput.IsRuntimeAvailable)
        {
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(120);
                var frames = await gameInput.ReadFramesAsync(CancellationToken.None);
                giDeviceCount = frames.Count(f => f.IsConnected);
                if (giDeviceCount > 0)
                {
                    break;
                }
            }
        }

        var scenario = ClassifyScenario(connectedXInput.Length, accessiblePhysical, accessibleVirtual, physicalCount, virtualCount);
        var report = new ProbeReport(
            DateTimeOffset.UtcNow,
            Environment.ProcessPath ?? string.Empty,
            scenario,
            connectedXInput.Length,
            physicalCount,
            virtualCount,
            accessiblePhysical,
            accessibleVirtual,
            gameInput.IsRuntimeAvailable,
            giDeviceCount,
            connectedXInput.Select(s => s.SlotIndex).ToArray(),
            deviceReports);

        if (jsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
            return 0;
        }

        Console.WriteLine($"SCENARIO={report.Scenario}");
        Console.WriteLine($"PROCESS={report.ProcessPath}");
        Console.WriteLine($"XINPUT={report.ConnectedXInputCount}/4 SLOTS=[{string.Join(",", report.XInputSlots)}]");
        Console.WriteLine($"HID_PHYSICAL={report.AccessiblePhysicalCount}/{report.PhysicalDeviceCount} ACCESSIBLE");
        Console.WriteLine($"HID_VIRTUAL={report.AccessibleVirtualCount}/{report.VirtualDeviceCount} ACCESSIBLE");
        Console.WriteLine($"GAMEINPUT_AVAILABLE={report.GameInputAvailable} CONNECTED={report.GameInputConnectedCount}");
        foreach (var dev in report.Devices)
        {
            Console.WriteLine($"  [{dev.Origin}] OpenRead={dev.CanOpenReadHandle} Inst={dev.InstanceId} Parent={dev.ParentInstanceId}");
        }

        return 0;
    }

    private static string ClassifyScenario(
        int xinputCount,
        int accessiblePhysical,
        int accessibleVirtual,
        int physicalCount,
        int virtualCount)
    {
        if (accessiblePhysical == 0 && accessibleVirtual >= 1 && xinputCount == accessibleVirtual)
        {
            return "GAME_MODE";
        }

        if (accessiblePhysical == 2 && accessibleVirtual == 0 && virtualCount == 0 && xinputCount == 2)
        {
            return "BASE_OR_RESTORED";
        }

        if (accessiblePhysical >= 1 && accessibleVirtual >= 1)
        {
            return "EXPERIMENTAL_VISIBLE_DUPLICATES";
        }

        if (physicalCount == 0 && virtualCount == 0 && xinputCount == 0)
        {
            return "NO_CONTROLLERS";
        }

        return "MIXED_OR_PARTIAL";
    }

    private static bool CanOpenReadHandle(string devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return false;
        }

        try
        {
            using var fs = new FileStream(devicePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed record ProbeDeviceReport(
        string Origin,
        string InstanceId,
        string PersistentKey,
        string ParentInstanceId,
        bool CanOpenReadHandle);

    private sealed record ProbeReport(
        DateTimeOffset TimestampUtc,
        string ProcessPath,
        string Scenario,
        int ConnectedXInputCount,
        int PhysicalDeviceCount,
        int VirtualDeviceCount,
        int AccessiblePhysicalCount,
        int AccessibleVirtualCount,
        bool GameInputAvailable,
        int GameInputConnectedCount,
        IReadOnlyList<int> XInputSlots,
        IReadOnlyList<ProbeDeviceReport> Devices);
}
