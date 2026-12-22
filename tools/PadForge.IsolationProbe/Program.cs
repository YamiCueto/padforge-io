using System.Text.Json;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Windows;

namespace PadForge.IsolationProbe;

internal static class Program
{
    public const int ExitPass = 0;
    public const int ExitFail = 1;
    public const int ExitInconclusive = 2;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static async Task<int> Main(string[] args)
    {
        var jsonOutput = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
        var expectedRoutes = ParseExpectedRoutes(args);
        var expectedMode = ParseExpectedMode(args);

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
        var blockedPhysicalByIsolation = 0;
        var ambiguousPhysicalErrors = 0;
        var accessibleVirtual = 0;
        var deviceReports = new List<ProbeDeviceReport>();

        foreach (var d in hidDevices)
        {
            var identity = resolver.Resolve(d);
            var openResult = ProbeReadHandle(d.DevicePath);

            if (identity.Origin == DeviceOrigin.Physical)
            {
                physicalCount++;
                if (openResult.Kind == HandleOpenKind.Opened)
                {
                    accessiblePhysical++;
                }
                else if (openResult.Kind is HandleOpenKind.AccessDenied or HandleOpenKind.NotFound)
                {
                    blockedPhysicalByIsolation++;
                }
                else
                {
                    ambiguousPhysicalErrors++;
                }
            }
            else if (identity.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown)
            {
                virtualCount++;
                if (openResult.Kind == HandleOpenKind.Opened)
                {
                    accessibleVirtual++;
                }
            }

            deviceReports.Add(new ProbeDeviceReport(
                identity.Origin.ToString(),
                identity.InstanceId,
                identity.PersistentKey,
                d.ParentInstanceId,
                openResult.Kind.ToString(),
                openResult.Win32Error,
                openResult.Detail));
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

        var scenario = ClassifyScenario(
            connectedXInput.Length,
            expectedRoutes,
            accessiblePhysical,
            blockedPhysicalByIsolation,
            ambiguousPhysicalErrors,
            accessibleVirtual,
            physicalCount,
            virtualCount);

        var (verdict, exitCode) = EvaluateVerdict(expectedMode, scenario, ambiguousPhysicalErrors);

        var report = new ProbeReport(
            DateTimeOffset.UtcNow,
            Environment.ProcessPath ?? string.Empty,
            scenario,
            verdict,
            exitCode,
            expectedRoutes,
            expectedMode,
            connectedXInput.Length,
            physicalCount,
            virtualCount,
            accessiblePhysical,
            blockedPhysicalByIsolation,
            ambiguousPhysicalErrors,
            accessibleVirtual,
            gameInput.IsRuntimeAvailable,
            giDeviceCount,
            connectedXInput.Select(s => s.SlotIndex).ToArray(),
            deviceReports);

        if (jsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
            return exitCode;
        }

        Console.WriteLine($"SCENARIO={report.Scenario}");
        Console.WriteLine($"VERDICT={report.Verdict} (EXIT={report.ExitCode})");
        Console.WriteLine($"EXPECTED_ROUTES={report.ExpectedRoutes} EXPECTED_MODE={report.ExpectedMode}");
        Console.WriteLine($"PROCESS={report.ProcessPath}");
        Console.WriteLine($"XINPUT={report.ConnectedXInputCount}/4 SLOTS=[{string.Join(",", report.XInputSlots)}]");
        Console.WriteLine($"HID_PHYSICAL=OPEN:{report.AccessiblePhysicalCount} BLOCKED:{report.BlockedPhysicalCount} OTHER_ERR:{report.AmbiguousPhysicalErrorCount} / TOTAL:{report.PhysicalDeviceCount}");
        Console.WriteLine($"HID_VIRTUAL=OPEN:{report.AccessibleVirtualCount} / TOTAL:{report.VirtualDeviceCount}");
        Console.WriteLine($"GAMEINPUT_AVAILABLE={report.GameInputAvailable} CONNECTED={report.GameInputConnectedCount}");
        foreach (var dev in report.Devices)
        {
            Console.WriteLine($"  [{dev.Origin}] Handle={dev.OpenKind} Err={dev.Win32Error} Inst={dev.InstanceId} Parent={dev.ParentInstanceId}");
        }

        return exitCode;
    }

    private static string ClassifyScenario(
        int xinputCount,
        int expectedRoutes,
        int accessiblePhysical,
        int blockedPhysical,
        int ambiguousPhysicalErrors,
        int accessibleVirtual,
        int physicalCount,
        int virtualCount)
    {
        if (ambiguousPhysicalErrors > 0)
        {
            return "INCONCLUSIVE_HANDLE_ERRORS";
        }

        if (accessiblePhysical == 0
            && accessibleVirtual == expectedRoutes
            && xinputCount == expectedRoutes
            && (physicalCount == 0 || blockedPhysical == physicalCount))
        {
            return "GAME_MODE";
        }

        if (accessiblePhysical == expectedRoutes
            && accessibleVirtual == 0
            && virtualCount == 0
            && xinputCount == expectedRoutes)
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

    private static (string Verdict, int ExitCode) EvaluateVerdict(string expectedMode, string scenario, int ambiguousErrors)
    {
        if (ambiguousErrors > 0 || scenario == "INCONCLUSIVE_HANDLE_ERRORS")
        {
            return ("INCONCLUSIVE", ExitInconclusive);
        }

        return expectedMode.ToLowerInvariant() switch
        {
            "game" => scenario == "GAME_MODE"
                ? ("PASS", ExitPass)
                : ("FAIL", ExitFail),
            "base" or "restored" => scenario == "BASE_OR_RESTORED"
                ? ("PASS", ExitPass)
                : ("FAIL", ExitFail),
            "experimental" => scenario == "EXPERIMENTAL_VISIBLE_DUPLICATES"
                ? ("PASS", ExitPass)
                : ("FAIL", ExitFail),
            _ => scenario is "BASE_OR_RESTORED" or "GAME_MODE"
                ? ("PASS", ExitPass)
                : ("INCONCLUSIVE", ExitInconclusive)
        };
    }

    private static int ParseExpectedRoutes(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if ((args[i].Equals("--expected-routes", StringComparison.OrdinalIgnoreCase)
                || args[i].Equals("--expected", StringComparison.OrdinalIgnoreCase))
                && int.TryParse(args[i + 1], out var value)
                && value is >= 1 and <= 4)
            {
                return value;
            }
        }

        return 2;
    }

    private static string ParseExpectedMode(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--mode", StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1].Trim();
            }
        }

        return "any";
    }

    private static HandleOpenResult ProbeReadHandle(string devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return new HandleOpenResult(HandleOpenKind.InvalidPath, 0, "Empty device path.");
        }

        try
        {
            using var fs = new FileStream(devicePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new HandleOpenResult(HandleOpenKind.Opened, 0, "OK");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new HandleOpenResult(HandleOpenKind.AccessDenied, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (FileNotFoundException ex)
        {
            return new HandleOpenResult(HandleOpenKind.NotFound, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (DirectoryNotFoundException ex)
        {
            return new HandleOpenResult(HandleOpenKind.NotFound, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new HandleOpenResult(HandleOpenKind.InvalidPath, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (PathTooLongException ex)
        {
            return new HandleOpenResult(HandleOpenKind.InvalidPath, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (IOException ex)
        {
            var win32 = ex.HResult & 0xFFFF;
            var kind = win32 switch
            {
                2 or 3 => HandleOpenKind.NotFound,
                5 => HandleOpenKind.AccessDenied,
                32 => HandleOpenKind.SharingViolation,
                123 or 161 => HandleOpenKind.InvalidPath,
                _ => HandleOpenKind.OtherError
            };
            return new HandleOpenResult(kind, win32, ex.Message);
        }
        catch (Exception ex)
        {
            return new HandleOpenResult(HandleOpenKind.OtherError, ex.HResult & 0xFFFF, ex.Message);
        }
    }

    private enum HandleOpenKind
    {
        Opened = 0,
        AccessDenied = 1,
        NotFound = 2,
        InvalidPath = 3,
        SharingViolation = 4,
        OtherError = 5
    }

    private sealed record HandleOpenResult(HandleOpenKind Kind, int Win32Error, string Detail);

    private sealed record ProbeDeviceReport(
        string Origin,
        string InstanceId,
        string PersistentKey,
        string ParentInstanceId,
        string OpenKind,
        int Win32Error,
        string Detail);

    private sealed record ProbeReport(
        DateTimeOffset TimestampUtc,
        string ProcessPath,
        string Scenario,
        string Verdict,
        int ExitCode,
        int ExpectedRoutes,
        string ExpectedMode,
        int ConnectedXInputCount,
        int PhysicalDeviceCount,
        int VirtualDeviceCount,
        int AccessiblePhysicalCount,
        int BlockedPhysicalCount,
        int AmbiguousPhysicalErrorCount,
        int AccessibleVirtualCount,
        bool GameInputAvailable,
        int GameInputConnectedCount,
        IReadOnlyList<int> XInputSlots,
        IReadOnlyList<ProbeDeviceReport> Devices);
}
