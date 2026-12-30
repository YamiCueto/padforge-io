using System.Runtime.InteropServices;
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
    private static readonly Guid IidDirectInput8W = new("BF798031-483A-4DA2-AA99-5D64ED369700");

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
        var seenPhysicalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenVirtualIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var physicalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var virtualKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var physicalCount = 0;
        var virtualCount = 0;
        var accessiblePhysical = 0;
        var blockedPhysicalByAccessDenied = 0;
        var notFoundPhysical = 0;
        var ambiguousPhysicalErrors = 0;
        var accessibleVirtual = 0;
        var hasIdentityOverlap = false;
        var physicalHidLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deviceReports = new List<ProbeDeviceReport>();

        foreach (var d in hidDevices)
        {
            var identity = resolver.Resolve(d);
            var uniqueId = string.IsNullOrWhiteSpace(identity.InstanceId) ? d.DevicePath : identity.InstanceId;
            var openResult = ProbeReadHandle(d.DevicePath);

            if (identity.Origin == DeviceOrigin.Physical)
            {
                if (!seenPhysicalIds.Add(uniqueId))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(identity.PersistentKey))
                {
                    physicalKeys.Add(identity.PersistentKey);
                }

                physicalCount++;
                if (!string.IsNullOrWhiteSpace(d.DevicePath))
                {
                    physicalHidLinks.Add(RawInputEnumerator.NormalizePath(d.DevicePath));
                }

                if (openResult.Kind == HandleOpenKind.Opened)
                {
                    accessiblePhysical++;
                }
                else if (openResult.Kind == HandleOpenKind.AccessDenied)
                {
                    blockedPhysicalByAccessDenied++;
                }
                else if (openResult.Kind == HandleOpenKind.NotFound)
                {
                    notFoundPhysical++;
                }
                else
                {
                    ambiguousPhysicalErrors++;
                }
            }
            else if (identity.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown)
            {
                if (!seenVirtualIds.Add(uniqueId))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(identity.PersistentKey))
                {
                    virtualKeys.Add(identity.PersistentKey);
                }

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

        if (seenPhysicalIds.Overlaps(seenVirtualIds) || physicalKeys.Overlaps(virtualKeys))
        {
            hasIdentityOverlap = true;
        }

        gameInput.EnsureInitialized();
        var giConnectedCount = 0;
        var giPhysicalCount = 0;
        var giVirtualCount = 0;
        if (gameInput.IsRuntimeAvailable)
        {
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(120);
                var frames = await gameInput.ReadFramesAsync(CancellationToken.None);
                var giSeenConnected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var giSeenPhysical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var giSeenVirtual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var frame in frames.Where(f => f.IsConnected))
                {
                    var id = resolver.Resolve(frame.Descriptor);
                    var key = string.IsNullOrWhiteSpace(id.InstanceId) ? frame.Descriptor.DevicePath : id.InstanceId;
                    if (!giSeenConnected.Add(key))
                    {
                        continue;
                    }

                    if (id.Origin == DeviceOrigin.Physical)
                    {
                        giSeenPhysical.Add(key);
                    }
                    else if (id.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown)
                    {
                        giSeenVirtual.Add(key);
                    }
                }

                giConnectedCount = giSeenConnected.Count;
                giPhysicalCount = giSeenPhysical.Count;
                giVirtualCount = giSeenVirtual.Count;
                if (giConnectedCount > 0)
                {
                    break;
                }
            }
        }

        var directInputCount = CountDirectInputGameControllers();
        var winMmCount = CountWinMmJoysticks();
        var rawEnumResult = RawInputEnumerator.EnumerateWindowsPhysicalMatches(physicalHidLinks);
        var rawInputAccessible = 0;
        var rawInputBlocked = 0;
        var rawInputNotFound = 0;
        var rawInputOtherErrors = 0;
        var rawInputDetails = new List<RawInputAccessDetail>();
        foreach (var rawPath in rawEnumResult.PhysicalMatches)
        {
            var r = ProbeReadHandle(rawPath);
            if (r.Kind == HandleOpenKind.Opened)
            {
                rawInputAccessible++;
            }
            else if (r.Kind == HandleOpenKind.AccessDenied)
            {
                rawInputBlocked++;
            }
            else if (r.Kind == HandleOpenKind.NotFound)
            {
                rawInputNotFound++;
            }
            else
            {
                rawInputOtherErrors++;
            }

            rawInputDetails.Add(new RawInputAccessDetail(rawPath, r.Kind.ToString(), r.Win32Error, r.Detail));
        }

        var scenario = ClassifyScenario(
            connectedXInput.Length,
            expectedRoutes,
            accessiblePhysical,
            blockedPhysicalByAccessDenied,
            notFoundPhysical,
            ambiguousPhysicalErrors,
            accessibleVirtual,
            physicalCount,
            virtualCount,
            hasIdentityOverlap,
            gameInput.IsRuntimeAvailable,
            giConnectedCount,
            giPhysicalCount,
            directInputCount,
            winMmCount,
            rawEnumResult.Succeeded,
            rawEnumResult.PartialFailure,
            rawEnumResult.PhysicalMatches.Count,
            rawInputAccessible,
            rawInputBlocked,
            rawInputNotFound,
            rawInputOtherErrors);

        var (verdict, exitCode) = EvaluateVerdict(
            expectedMode,
            scenario,
            ambiguousPhysicalErrors + rawInputOtherErrors + notFoundPhysical + rawInputNotFound);

        var report = new ProbeReport(
            DateTimeOffset.UtcNow,
            Environment.ProcessPath ?? string.Empty,
            scenario,
            verdict,
            exitCode,
            expectedRoutes,
            expectedMode,
            connectedXInput.Length,
            directInputCount,
            winMmCount,
            rawEnumResult.Succeeded,
            rawEnumResult.PartialFailure,
            rawEnumResult.Attempts,
            rawEnumResult.ErrorDetail,
            rawEnumResult.PhysicalMatches.Count,
            rawInputAccessible,
            rawInputBlocked,
            rawInputNotFound,
            rawInputOtherErrors,
            rawEnumResult.PhysicalMatches,
            rawInputDetails,
            physicalCount,
            virtualCount,
            accessiblePhysical,
            blockedPhysicalByAccessDenied,
            notFoundPhysical,
            ambiguousPhysicalErrors,
            accessibleVirtual,
            hasIdentityOverlap,
            gameInput.IsRuntimeAvailable,
            giConnectedCount,
            giPhysicalCount,
            giVirtualCount,
            connectedXInput.Select(s => s.SlotIndex).ToArray(),
            new LayerClassification(
                $"PnP_HID_Physical={physicalCount}, PnP_HID_Virtual={virtualCount}, RawInput_Physical={rawEnumResult.PhysicalMatches.Count}, RawInput_EnumOk={rawEnumResult.Succeeded}, RawInput_Partial={rawEnumResult.PartialFailure}",
                $"XInput={connectedXInput.Length}, DirectInput8={directInputCount}, WinMM={winMmCount}, GameInputPhysical={giPhysicalCount}, GameInputConnected={giConnectedCount}, HidOpenPhysical={accessiblePhysical}, HidAccessDenied={blockedPhysicalByAccessDenied}, HidNotFound={notFoundPhysical}, HidOpenVirtual={accessibleVirtual}, RawInputOpenPhysical={rawInputAccessible}, RawInputAccessDenied={rawInputBlocked}, RawInputNotFound={rawInputNotFound}",
                false,
                "Ninguna pulsación física fue ejercitada durante esta ejecución automática de la sonda."),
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
        Console.WriteLine($"DIRECTINPUT8={report.DirectInputControllerCount}");
        Console.WriteLine($"WINMM_JOY={report.WinMmJoystickCount}");
        Console.WriteLine($"RAWINPUT_ENUM_OK={report.RawInputEnumerationSucceeded} PARTIAL={report.RawInputPartialFailure} ATTEMPTS={report.RawInputEnumerationAttempts}");
        Console.WriteLine($"RAWINPUT_PHYSICAL_VISIBLE={report.RawInputPhysicalCount}");
        Console.WriteLine($"RAWINPUT_ACCESS=OPEN:{report.RawInputAccessiblePhysicalCount} DENIED:{report.RawInputBlockedPhysicalCount} NOT_FOUND:{report.RawInputNotFoundPhysicalCount} OTHER_ERR:{report.RawInputOtherErrorCount} / ENUM:{report.RawInputPhysicalCount}");
        Console.WriteLine($"HID_PHYSICAL=OPEN:{report.AccessiblePhysicalCount} DENIED:{report.BlockedPhysicalCount} NOT_FOUND:{report.NotFoundPhysicalCount} OTHER_ERR:{report.AmbiguousPhysicalErrorCount} / TOTAL:{report.PhysicalDeviceCount}");
        Console.WriteLine($"HID_VIRTUAL=OPEN:{report.AccessibleVirtualCount} / TOTAL:{report.VirtualDeviceCount}");
        Console.WriteLine($"IDENTITY_OVERLAP={report.HasIdentityOverlap}");
        Console.WriteLine($"GAMEINPUT_AVAILABLE={report.GameInputAvailable} CONNECTED={report.GameInputConnectedCount} PHYSICAL={report.GameInputPhysicalCount} VIRTUAL={report.GameInputVirtualCount}");
        Console.WriteLine($"LAYER_ENUMERATED={report.Classification.EnumeratedLayerSummary}");
        Console.WriteLine($"LAYER_ACCESSIBLE={report.Classification.AccessibleLayerSummary}");
        Console.WriteLine($"EFFECTIVE_INPUT_VERIFIED={report.Classification.EffectiveInputVerified} ({report.Classification.EffectiveInputNote})");
        foreach (var raw in report.RawInputPhysicalPaths)
        {
            Console.WriteLine($"  [RawInputVisible] {raw}");
        }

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
        int blockedPhysicalByAccessDenied,
        int notFoundPhysical,
        int ambiguousPhysicalErrors,
        int accessibleVirtual,
        int physicalCount,
        int virtualCount,
        bool hasIdentityOverlap,
        bool gameInputAvailable,
        int giConnectedCount,
        int giPhysicalCount,
        int directInputCount,
        int winMmCount,
        bool rawInputEnumSucceeded,
        bool rawInputPartialFailure,
        int rawInputPhysicalCount,
        int rawInputAccessibleCount,
        int rawInputBlockedCount,
        int rawInputNotFoundCount,
        int rawInputOtherErrors)
    {
        if (hasIdentityOverlap)
        {
            return "INCONCLUSIVE_IDENTITY_OVERLAP";
        }

        if (!rawInputEnumSucceeded || rawInputPartialFailure)
        {
            return "INCONCLUSIVE_RAWINPUT_ENUM_ERROR";
        }

        if (directInputCount < 0 || winMmCount < 0)
        {
            return "INCONCLUSIVE_API_ERROR";
        }

        if (ambiguousPhysicalErrors > 0 || rawInputOtherErrors > 0 || notFoundPhysical > 0 || rawInputNotFoundCount > 0)
        {
            return "INCONCLUSIVE_HANDLE_ERRORS";
        }

        var giIsolated = !gameInputAvailable || (giPhysicalCount == 0 && giConnectedCount == expectedRoutes);
        var handlesAndApisIsolated = accessiblePhysical == 0
            && physicalCount == expectedRoutes
            && blockedPhysicalByAccessDenied == expectedRoutes
            && virtualCount == expectedRoutes
            && accessibleVirtual == expectedRoutes
            && xinputCount == expectedRoutes
            && directInputCount == expectedRoutes
            && winMmCount == expectedRoutes
            && giIsolated;

        if (handlesAndApisIsolated && rawInputAccessibleCount > 0)
        {
            return "GAME_MODE_RAWINPUT_ACCESS_LEAK";
        }

        if (handlesAndApisIsolated && rawInputPhysicalCount == 0)
        {
            return "GAME_MODE";
        }

        if (handlesAndApisIsolated && rawInputPhysicalCount == expectedRoutes && rawInputBlockedCount == rawInputPhysicalCount)
        {
            return "GAME_MODE_RAWINPUT_ENUM_VISIBLE";
        }

        if (accessiblePhysical == expectedRoutes
            && accessibleVirtual == 0
            && virtualCount == 0
            && xinputCount == expectedRoutes
            && (!gameInputAvailable || giPhysicalCount == expectedRoutes))
        {
            return "BASE_OR_RESTORED";
        }

        if (giPhysicalCount > 0 && accessibleVirtual >= 1)
        {
            return "EXPERIMENTAL_VISIBLE_DUPLICATES";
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
        if (scenario == "GAME_MODE_RAWINPUT_ACCESS_LEAK")
        {
            return ("FAIL", ExitFail);
        }

        if (ambiguousErrors > 0 || scenario.StartsWith("INCONCLUSIVE_", StringComparison.Ordinal) || scenario == "GAME_MODE_RAWINPUT_ENUM_VISIBLE")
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

    private static int CountDirectInputGameControllers()
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        try
        {
            var riid = IidDirectInput8W;
            var hinst = GetModuleHandleW(null);
            var hr = DirectInput8Create(hinst, 0x0800, ref riid, out var di, IntPtr.Zero);
            if (hr != 0 || di == IntPtr.Zero)
            {
                return -1;
            }

            try
            {
                var vtbl = Marshal.ReadIntPtr(di);
                var enumPtr = Marshal.ReadIntPtr(vtbl, 4 * IntPtr.Size);
                var enumFn = Marshal.GetDelegateForFunctionPointer<EnumDevicesDelegate>(enumPtr);
                var count = 0;
                enumFn(di, 4, (ref DiDeviceInstanceW _, IntPtr _) =>
                {
                    count++;
                    return 1;
                }, IntPtr.Zero, 1);
                return count;
            }
            finally
            {
                Marshal.Release(di);
            }
        }
        catch
        {
            return -1;
        }
    }

    private static int CountWinMmJoysticks()
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        try
        {
            var total = joyGetNumDevs();
            var connected = 0;
            var size = (uint)Marshal.SizeOf<JoyInfoEx>();
            for (uint i = 0; i < total; i++)
            {
                var info = new JoyInfoEx { Size = size, Flags = 0xFF };
                if (joyGetPosEx(i, ref info) == 0)
                {
                    connected++;
                }
            }

            return connected;
        }
        catch
        {
            return -1;
        }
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

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public uint Size;
        public uint Flags;
        public uint X;
        public uint Y;
        public uint Z;
        public uint R;
        public uint U;
        public uint V;
        public uint Buttons;
        public uint ButtonNumber;
        public uint Pov;
        public uint Reserved1;
        public uint Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DiDeviceInstanceW
    {
        public uint Size;
        public Guid InstanceGuid;
        public Guid ProductGuid;
        public uint DevType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string InstanceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ProductName;
        public Guid ForceFeedbackGuid;
        public ushort UsagePage;
        public ushort Usage;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumDeviceCallback(ref DiDeviceInstanceW instance, IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumDevicesDelegate(IntPtr self, uint devType, EnumDeviceCallback callback, IntPtr context, uint flags);

    [DllImport("winmm.dll")]
    private static extern uint joyGetNumDevs();

    [DllImport("winmm.dll")]
    private static extern uint joyGetPosEx(uint id, ref JoyInfoEx info);

    [DllImport("dinput8.dll", CharSet = CharSet.Unicode)]
    private static extern int DirectInput8Create(IntPtr hinst, uint version, ref Guid riid, out IntPtr ppv, IntPtr punkOuter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    private sealed record HandleOpenResult(HandleOpenKind Kind, int Win32Error, string Detail);

    private sealed record ProbeDeviceReport(
        string Origin,
        string InstanceId,
        string PersistentKey,
        string ParentInstanceId,
        string OpenKind,
        int Win32Error,
        string Detail);

    private sealed record LayerClassification(
        string EnumeratedLayerSummary,
        string AccessibleLayerSummary,
        bool EffectiveInputVerified,
        string EffectiveInputNote);

    private sealed record RawInputAccessDetail(
        string DevicePath,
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
        int DirectInputControllerCount,
        int WinMmJoystickCount,
        bool RawInputEnumerationSucceeded,
        bool RawInputPartialFailure,
        int RawInputEnumerationAttempts,
        string? RawInputEnumerationError,
        int RawInputPhysicalCount,
        int RawInputAccessiblePhysicalCount,
        int RawInputBlockedPhysicalCount,
        int RawInputNotFoundPhysicalCount,
        int RawInputOtherErrorCount,
        IReadOnlyList<string> RawInputPhysicalPaths,
        IReadOnlyList<RawInputAccessDetail> RawInputDetails,
        int PhysicalDeviceCount,
        int VirtualDeviceCount,
        int AccessiblePhysicalCount,
        int BlockedPhysicalCount,
        int NotFoundPhysicalCount,
        int AmbiguousPhysicalErrorCount,
        int AccessibleVirtualCount,
        bool HasIdentityOverlap,
        bool GameInputAvailable,
        int GameInputConnectedCount,
        int GameInputPhysicalCount,
        int GameInputVirtualCount,
        IReadOnlyList<int> XInputSlots,
        LayerClassification Classification,
        IReadOnlyList<ProbeDeviceReport> Devices);
}
