using System.Runtime.InteropServices;
using System.Text.Json;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Windows;

namespace PadForge.IsolationProbe;

internal static class Program
{
    public const int SchemaVersion = 3;
    public const uint JoyErrNoError = 0;
    public const uint JoyErrParms = 165;
    public const uint JoyErrUnplugged = 167;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Guid IidDirectInput8W = new("BF798031-483A-4DA2-AA99-5D64ED369700");

    private static async Task<int> Main(string[] args)
    {
        var jsonOutput = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
        var expectedRoutes = ParseExpectedRoutes(args);
        var expectedMode = ParseExpectedMode(args);
        var expectedPhysicalKeys = ParseExpectedPhysicalKeys(args);
        var expectedVirtualIds = ParseExpectedVirtualIds(args);

        var xinputProbe = new XInputDiagnosticProbe();
        var enumerator = new Win32PnPDeviceEnumerator();
        var resolver = new PnPDeviceIdentityResolver();
        using var gameInput = new GameInputV4PhysicalCaptureSource(enumerator);

        var xinputSlots = xinputProbe.ReadAllSlots();
        var connectedXInput = xinputSlots.Where(s => s.IsConnected).ToArray();

        var hidDevices = enumerator.EnumerateHidGamepads();
        var initialSignature = BuildTopologySignature(xinputSlots, hidDevices);
        var hidObservations = new List<ProbeHidInterfaceObservation>(hidDevices.Count);
        var deviceReports = new List<ProbeDeviceReport>(hidDevices.Count);

        foreach (var d in hidDevices)
        {
            var identity = resolver.Resolve(d);
            var openResult = ProbeReadHandle(d.DevicePath);
            hidObservations.Add(new ProbeHidInterfaceObservation(
                identity.Origin,
                identity.InstanceId,
                identity.PersistentKey,
                d.DevicePath,
                d.ParentInstanceId,
                openResult.Kind,
                openResult.Win32Error,
                openResult.Detail));

            deviceReports.Add(new ProbeDeviceReport(
                identity.Origin.ToString(),
                identity.InstanceId,
                identity.PersistentKey,
                d.DevicePath,
                d.ParentInstanceId,
                openResult.Kind.ToString(),
                openResult.Win32Error,
                openResult.Detail));
        }

        gameInput.EnsureInitialized();
        var giConnectedCount = 0;
        var giPhysicalCount = 0;
        var giVirtualCount = 0;
        var giOtherCount = 0;
        if (gameInput.IsRuntimeAvailable)
        {
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(120);
                var frames = await gameInput.ReadFramesAsync(CancellationToken.None);
                var giSeenConnected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var giSeenPhysical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var giSeenVirtual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var giSeenOther = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                    else
                    {
                        giSeenOther.Add(key);
                    }
                }

                giConnectedCount = giSeenConnected.Count;
                giPhysicalCount = giSeenPhysical.Count;
                giVirtualCount = giSeenVirtual.Count;
                giOtherCount = giSeenOther.Count;
                if (giConnectedCount > 0)
                {
                    break;
                }
            }
        }

        var (directInputCount, directInputError) = CountDirectInputGameControllers();
        var (winMmCount, winMmError) = CountWinMmJoysticks();

        var physicalHidLinks = new HashSet<string>(
            hidObservations
                .Where(o => o.Origin == DeviceOrigin.Physical && !string.IsNullOrWhiteSpace(o.DevicePath))
                .Select(o => RawInputEnumerator.NormalizePath(o.DevicePath)),
            StringComparer.OrdinalIgnoreCase);

        var rawEnumResult = RawInputEnumerator.EnumerateWindowsPhysicalMatches(physicalHidLinks);
        var rawInputAccessible = 0;
        var rawInputBlocked = 0;
        var rawInputNotFound = 0;
        var rawInputOtherErrors = 0;
        var rawInputDetails = new List<RawInputAccessDetail>();
        foreach (var rawPath in rawEnumResult.PhysicalMatches)
        {
            var r = ProbeReadHandle(rawPath);
            if (r.Kind == ProbeHandleOpenKind.Opened)
            {
                rawInputAccessible++;
            }
            else if (r.Kind == ProbeHandleOpenKind.AccessDenied)
            {
                rawInputBlocked++;
            }
            else if (r.Kind == ProbeHandleOpenKind.NotFound)
            {
                rawInputNotFound++;
            }
            else
            {
                rawInputOtherErrors++;
            }

            rawInputDetails.Add(new RawInputAccessDetail(rawPath, r.Kind.ToString(), r.Win32Error, r.Detail));
        }

        var (topologyStable, stabilityChecks) = await VerifyTopologyStabilityAsync(xinputProbe, enumerator, initialSignature);

        var eval = IsolationProbeEvaluator.Evaluate(new ProbeEvaluationInput(
            expectedMode,
            expectedRoutes,
            expectedPhysicalKeys,
            connectedXInput.Length,
            directInputCount,
            directInputError,
            winMmCount,
            winMmError,
            gameInput.IsRuntimeAvailable,
            giConnectedCount,
            giPhysicalCount,
            giVirtualCount,
            giOtherCount,
            rawEnumResult.Succeeded,
            rawEnumResult.PartialFailure,
            rawEnumResult.PhysicalMatches.Count,
            rawInputAccessible,
            rawInputBlocked,
            rawInputNotFound,
            rawInputOtherErrors,
            hidObservations,
            expectedVirtualIds,
            topologyStable));

        var report = new ProbeReport(
            SchemaVersion,
            DateTimeOffset.UtcNow,
            Environment.ProcessPath ?? string.Empty,
            eval.Scenario,
            eval.Verdict,
            eval.ExitCode,
            expectedRoutes,
            expectedMode,
            expectedPhysicalKeys,
            eval.ObservedPhysicalKeys,
            eval.ExpectedPhysicalKeysMatched,
            expectedVirtualIds,
            eval.ObservedVirtualInstanceIds,
            eval.ExpectedVirtualIdsMatched,
            eval.ForeignVirtualCount,
            eval.TopologyStable,
            stabilityChecks,
            connectedXInput.Length,
            directInputCount,
            directInputError,
            winMmCount,
            winMmError,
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
            eval.PhysicalDeviceCount,
            eval.VirtualDeviceCount,
            eval.PhysicalInterfaceCount,
            eval.AccessiblePhysicalInterfaceCount,
            eval.BlockedPhysicalInterfaceCount,
            eval.NotFoundPhysicalInterfaceCount,
            eval.AmbiguousPhysicalInterfaceErrorCount,
            eval.VirtualInterfaceCount,
            eval.AccessibleVirtualInterfaceCount,
            eval.AccessiblePhysicalCount,
            eval.BlockedPhysicalCount,
            eval.NotFoundPhysicalCount,
            eval.AmbiguousPhysicalErrorCount,
            eval.AccessibleVirtualCount,
            eval.HasIdentityOverlap,
            gameInput.IsRuntimeAvailable,
            giConnectedCount,
            giPhysicalCount,
            giVirtualCount,
            giOtherCount,
            connectedXInput.Select(s => s.SlotIndex).ToArray(),
            new LayerClassification(
                $"PnP_HID_Physical={eval.PhysicalDeviceCount} (ifaces={eval.PhysicalInterfaceCount}), PnP_HID_Virtual={eval.VirtualDeviceCount} (ifaces={eval.VirtualInterfaceCount}), RawInput_Physical={rawEnumResult.PhysicalMatches.Count}, RawInput_EnumOk={rawEnumResult.Succeeded}, RawInput_Partial={rawEnumResult.PartialFailure}",
                $"XInput={connectedXInput.Length}, DirectInput8={directInputCount}, WinMM={winMmCount}, GameInputPhysical={giPhysicalCount}, GameInputVirtual={giVirtualCount}, GameInputOther={giOtherCount}, HidOpenPhysicalIfaces={eval.AccessiblePhysicalInterfaceCount}, HidAccessDeniedIfaces={eval.BlockedPhysicalInterfaceCount}, HidNotFoundIfaces={eval.NotFoundPhysicalInterfaceCount}, HidOpenVirtualIfaces={eval.AccessibleVirtualInterfaceCount}, RawInputOpenPhysical={rawInputAccessible}, RawInputAccessDenied={rawInputBlocked}, RawInputNotFound={rawInputNotFound}",
                false,
                "Ninguna pulsación física fue ejercitada durante esta ejecución automática de la sonda."),
            deviceReports);

        if (jsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
            return eval.ExitCode;
        }

        Console.WriteLine($"SCHEMA={report.SchemaVersion}");
        Console.WriteLine($"SCENARIO={report.Scenario}");
        Console.WriteLine($"VERDICT={report.Verdict} (EXIT={report.ExitCode})");
        Console.WriteLine($"EXPECTED_ROUTES={report.ExpectedRoutes} EXPECTED_MODE={report.ExpectedMode}");
        Console.WriteLine($"EXPECTED_KEYS_MATCHED={report.ExpectedPhysicalKeysMatched}");
        Console.WriteLine($"EXPECTED_VIRTUALS_MATCHED={report.ExpectedVirtualIdsMatched} FOREIGN_VIRTUALS={report.ForeignVirtualCount}");
        Console.WriteLine($"TOPOLOGY_STABLE={report.TopologyStable} CHECKS={report.TopologyStabilityChecks}");
        Console.WriteLine($"PROCESS={report.ProcessPath}");
        Console.WriteLine($"XINPUT={report.ConnectedXInputCount}/4 SLOTS=[{string.Join(",", report.XInputSlots)}]");
        Console.WriteLine($"DIRECTINPUT8={report.DirectInputControllerCount} ERR={report.DirectInputError ?? "none"}");
        Console.WriteLine($"WINMM_JOY={report.WinMmJoystickCount} ERR={report.WinMmError ?? "none"}");
        Console.WriteLine($"RAWINPUT_ENUM_OK={report.RawInputEnumerationSucceeded} PARTIAL={report.RawInputPartialFailure} ATTEMPTS={report.RawInputEnumerationAttempts}");
        Console.WriteLine($"RAWINPUT_PHYSICAL_VISIBLE={report.RawInputPhysicalCount}");
        Console.WriteLine($"RAWINPUT_ACCESS=OPEN:{report.RawInputAccessiblePhysicalCount} DENIED:{report.RawInputBlockedPhysicalCount} NOT_FOUND:{report.RawInputNotFoundPhysicalCount} OTHER_ERR:{report.RawInputOtherErrorCount} / ENUM:{report.RawInputPhysicalCount}");
        Console.WriteLine($"HID_PHYSICAL=DEVS:{report.PhysicalDeviceCount} (OPEN:{report.AccessiblePhysicalCount} DENIED:{report.BlockedPhysicalCount} NOT_FOUND:{report.NotFoundPhysicalCount} OTHER:{report.AmbiguousPhysicalErrorCount}) IFACES:{report.PhysicalInterfaceCount} (OPEN:{report.AccessiblePhysicalInterfaceCount} DENIED:{report.BlockedPhysicalInterfaceCount} NOT_FOUND:{report.NotFoundPhysicalInterfaceCount} OTHER:{report.AmbiguousPhysicalInterfaceErrorCount})");
        Console.WriteLine($"HID_VIRTUAL=DEVS:{report.VirtualDeviceCount} (OPEN:{report.AccessibleVirtualCount}) IFACES:{report.VirtualInterfaceCount} (OPEN:{report.AccessibleVirtualInterfaceCount})");
        Console.WriteLine($"IDENTITY_OVERLAP={report.HasIdentityOverlap}");
        Console.WriteLine($"GAMEINPUT_AVAILABLE={report.GameInputAvailable} CONNECTED={report.GameInputConnectedCount} PHYSICAL={report.GameInputPhysicalCount} VIRTUAL={report.GameInputVirtualCount} OTHER={report.GameInputOtherCount}");
        Console.WriteLine($"LAYER_ENUMERATED={report.Classification.EnumeratedLayerSummary}");
        Console.WriteLine($"LAYER_ACCESSIBLE={report.Classification.AccessibleLayerSummary}");
        Console.WriteLine($"EFFECTIVE_INPUT_VERIFIED={report.Classification.EffectiveInputVerified} ({report.Classification.EffectiveInputNote})");
        foreach (var raw in report.RawInputPhysicalPaths)
        {
            Console.WriteLine($"  [RawInputVisible] {raw}");
        }

        foreach (var dev in report.Devices)
        {
            Console.WriteLine($"  [{dev.Origin}] Handle={dev.OpenKind} Err={dev.Win32Error} Inst={dev.InstanceId} Path={dev.DevicePath}");
        }

        return eval.ExitCode;
    }

    private static (int Count, string? Error) CountDirectInputGameControllers()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (0, null);
        }

        try
        {
            var riid = IidDirectInput8W;
            var hinst = GetModuleHandleW(null);
            var hr = DirectInput8Create(hinst, 0x0800, ref riid, out var di, IntPtr.Zero);
            if (hr != 0 || di == IntPtr.Zero)
            {
                return (-1, $"DirectInput8Create failed (0x{hr:X8}).");
            }

            try
            {
                var vtbl = Marshal.ReadIntPtr(di);
                var enumPtr = Marshal.ReadIntPtr(vtbl, 4 * IntPtr.Size);
                var enumFn = Marshal.GetDelegateForFunctionPointer<EnumDevicesDelegate>(enumPtr);
                var count = 0;
                var enumHr = enumFn(di, 4, (ref DiDeviceInstanceW _, IntPtr _) =>
                {
                    count++;
                    return 1;
                }, IntPtr.Zero, 1);

                if (enumHr != 0)
                {
                    return (-1, $"DirectInput8 EnumDevices failed (0x{enumHr:X8}).");
                }

                return (count, null);
            }
            finally
            {
                Marshal.Release(di);
            }
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private static (int Count, string? Error) CountWinMmJoysticks()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (0, null);
        }

        try
        {
            var total = joyGetNumDevs();
            var connected = 0;
            var size = (uint)Marshal.SizeOf<JoyInfoEx>();
            for (uint i = 0; i < total; i++)
            {
                var info = new JoyInfoEx { Size = size, Flags = 0xFF };
                var rc = joyGetPosEx(i, ref info);
                if (rc == JoyErrNoError)
                {
                    connected++;
                }
                else if (rc is not JoyErrUnplugged and not JoyErrParms)
                {
                    return (-1, $"joyGetPosEx slot {i} failed (code={rc}).");
                }
            }

            return (connected, null);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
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

    private static List<string> ParseExpectedPhysicalKeys(string[] args)
    {
        var keys = new List<string>();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--expected-physical-key", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                keys.Add(args[i + 1].Trim());
            }
        }

        return keys;
    }

    private static List<string> ParseExpectedVirtualIds(string[] args)
    {
        var ids = new List<string>();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--expected-virtual-id", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                ids.Add(args[i + 1].Trim());
            }
        }

        return ids;
    }

    private static string BuildTopologySignature(
        IReadOnlyList<PadForge.Application.Models.XInputSlotSnapshot> slots,
        IReadOnlyList<DeviceDescriptor> hidDevices)
    {
        var slotPart = string.Join(",", slots.Where(s => s.IsConnected).Select(s => s.SlotIndex).OrderBy(x => x));
        var hidPart = string.Join("|", hidDevices.Select(d => RawInputEnumerator.NormalizePath(string.IsNullOrWhiteSpace(d.DevicePath) ? d.InstanceId : d.DevicePath)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        return $"S:[{slotPart}]H:[{hidPart}]";
    }

    private static async Task<(bool Stable, int Checks)> VerifyTopologyStabilityAsync(
        XInputDiagnosticProbe xinputProbe,
        Win32PnPDeviceEnumerator enumerator,
        string initialSignature)
    {
        var previous = initialSignature;
        for (var check = 1; check <= 2; check++)
        {
            await Task.Delay(100);
            var current = BuildTopologySignature(xinputProbe.ReadAllSlots(), enumerator.EnumerateHidGamepads());
            if (string.Equals(previous, current, StringComparison.OrdinalIgnoreCase))
            {
                return (true, check);
            }

            previous = current;
        }

        return (false, 2);
    }

    private static HandleOpenResult ProbeReadHandle(string devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return new HandleOpenResult(ProbeHandleOpenKind.InvalidPath, 0, "Empty device path.");
        }

        try
        {
            using var fs = new FileStream(devicePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new HandleOpenResult(ProbeHandleOpenKind.Opened, 0, "OK");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new HandleOpenResult(ProbeHandleOpenKind.AccessDenied, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (FileNotFoundException ex)
        {
            return new HandleOpenResult(ProbeHandleOpenKind.NotFound, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (DirectoryNotFoundException ex)
        {
            return new HandleOpenResult(ProbeHandleOpenKind.NotFound, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new HandleOpenResult(ProbeHandleOpenKind.InvalidPath, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (PathTooLongException ex)
        {
            return new HandleOpenResult(ProbeHandleOpenKind.InvalidPath, ex.HResult & 0xFFFF, ex.Message);
        }
        catch (IOException ex)
        {
            var win32 = ex.HResult & 0xFFFF;
            var kind = win32 switch
            {
                2 or 3 => ProbeHandleOpenKind.NotFound,
                5 => ProbeHandleOpenKind.AccessDenied,
                32 => ProbeHandleOpenKind.SharingViolation,
                123 or 161 => ProbeHandleOpenKind.InvalidPath,
                _ => ProbeHandleOpenKind.OtherError
            };
            return new HandleOpenResult(kind, win32, ex.Message);
        }
        catch (Exception ex)
        {
            return new HandleOpenResult(ProbeHandleOpenKind.OtherError, ex.HResult & 0xFFFF, ex.Message);
        }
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

    private sealed record HandleOpenResult(ProbeHandleOpenKind Kind, int Win32Error, string Detail);

    private sealed record ProbeDeviceReport(
        string Origin,
        string InstanceId,
        string PersistentKey,
        string DevicePath,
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
        int SchemaVersion,
        DateTimeOffset TimestampUtc,
        string ProcessPath,
        string Scenario,
        string Verdict,
        int ExitCode,
        int ExpectedRoutes,
        string ExpectedMode,
        IReadOnlyList<string> ExpectedPhysicalKeys,
        IReadOnlyList<string> ObservedPhysicalKeys,
        bool ExpectedPhysicalKeysMatched,
        IReadOnlyList<string> ExpectedVirtualInstanceIds,
        IReadOnlyList<string> ObservedVirtualInstanceIds,
        bool ExpectedVirtualIdsMatched,
        int ForeignVirtualCount,
        bool TopologyStable,
        int TopologyStabilityChecks,
        int ConnectedXInputCount,
        int DirectInputControllerCount,
        string? DirectInputError,
        int WinMmJoystickCount,
        string? WinMmError,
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
        int PhysicalInterfaceCount,
        int AccessiblePhysicalInterfaceCount,
        int BlockedPhysicalInterfaceCount,
        int NotFoundPhysicalInterfaceCount,
        int AmbiguousPhysicalInterfaceErrorCount,
        int VirtualInterfaceCount,
        int AccessibleVirtualInterfaceCount,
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
        int GameInputOtherCount,
        IReadOnlyList<int> XInputSlots,
        LayerClassification Classification,
        IReadOnlyList<ProbeDeviceReport> Devices);
}
