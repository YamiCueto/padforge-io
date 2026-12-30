using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public enum ProbeHandleOpenKind
{
    Opened = 0,
    AccessDenied = 1,
    NotFound = 2,
    InvalidPath = 3,
    SharingViolation = 4,
    OtherError = 5
}

public sealed record ProbeHidInterfaceObservation(
    DeviceOrigin Origin,
    string InstanceId,
    string PersistentKey,
    string DevicePath,
    string ParentInstanceId,
    ProbeHandleOpenKind OpenKind,
    int Win32Error,
    string Detail);

public sealed record ProbeEvaluationInput(
    string ExpectedMode,
    int ExpectedRoutes,
    IReadOnlyList<string> ExpectedPhysicalKeys,
    int ConnectedXInputCount,
    int DirectInputControllerCount,
    string? DirectInputError,
    int WinMmJoystickCount,
    string? WinMmError,
    bool GameInputAvailable,
    int GameInputConnectedCount,
    int GameInputPhysicalCount,
    int GameInputVirtualCount,
    int GameInputOtherCount,
    bool RawInputEnumerationSucceeded,
    bool RawInputPartialFailure,
    int RawInputPhysicalCount,
    int RawInputAccessiblePhysicalCount,
    int RawInputBlockedPhysicalCount,
    int RawInputNotFoundPhysicalCount,
    int RawInputOtherErrorCount,
    IReadOnlyList<ProbeHidInterfaceObservation> HidInterfaces,
    IReadOnlyList<string>? ExpectedVirtualInstanceIds = null,
    bool TopologyStable = true);

public sealed record ProbeEvaluationOutcome(
    string Scenario,
    string Verdict,
    int ExitCode,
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
    IReadOnlyList<string> ObservedPhysicalKeys,
    bool ExpectedPhysicalKeysMatched,
    IReadOnlyList<string> ObservedVirtualInstanceIds,
    bool ExpectedVirtualIdsMatched,
    int ForeignVirtualCount,
    bool TopologyStable,
    IReadOnlyList<string> PhysicalHidLinks);

public static class IsolationProbeEvaluator
{
    public const int ExitPass = 0;
    public const int ExitFail = 1;
    public const int ExitInconclusive = 2;

    public static ProbeEvaluationOutcome Evaluate(ProbeEvaluationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var expectedVirtualIds = input.ExpectedVirtualInstanceIds ?? [];
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var physicalInterfacesByKey = new Dictionary<string, List<ProbeHidInterfaceObservation>>(StringComparer.OrdinalIgnoreCase);
        var virtualInterfacesByKey = new Dictionary<string, List<ProbeHidInterfaceObservation>>(StringComparer.OrdinalIgnoreCase);
        var physicalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var virtualIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var physicalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var virtualKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var physicalHidLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var physicalInterfaceCount = 0;
        var accessiblePhysicalInterfaceCount = 0;
        var blockedPhysicalInterfaceCount = 0;
        var notFoundPhysicalInterfaceCount = 0;
        var ambiguousPhysicalInterfaceErrorCount = 0;
        var virtualInterfaceCount = 0;
        var accessibleVirtualInterfaceCount = 0;

        foreach (var obs in input.HidInterfaces)
        {
            var normalizedPath = string.IsNullOrWhiteSpace(obs.DevicePath)
                ? $"{obs.Origin}:{obs.InstanceId}:{obs.PersistentKey}"
                : RawInputEnumerator.NormalizePath(obs.DevicePath);

            if (!seenPaths.Add(normalizedPath))
            {
                continue;
            }

            if (obs.Origin == DeviceOrigin.Physical)
            {
                var deviceKey = !string.IsNullOrWhiteSpace(obs.PersistentKey)
                    ? obs.PersistentKey
                    : (!string.IsNullOrWhiteSpace(obs.InstanceId) ? obs.InstanceId : normalizedPath);

                if (!string.IsNullOrWhiteSpace(obs.InstanceId))
                {
                    physicalIds.Add(obs.InstanceId);
                }

                if (!string.IsNullOrWhiteSpace(obs.PersistentKey))
                {
                    physicalKeys.Add(obs.PersistentKey);
                }

                if (!string.IsNullOrWhiteSpace(obs.DevicePath))
                {
                    physicalHidLinks.Add(RawInputEnumerator.NormalizePath(obs.DevicePath));
                }

                if (!physicalInterfacesByKey.TryGetValue(deviceKey, out var list))
                {
                    list = [];
                    physicalInterfacesByKey[deviceKey] = list;
                }

                list.Add(obs);
                physicalInterfaceCount++;

                switch (obs.OpenKind)
                {
                    case ProbeHandleOpenKind.Opened:
                        accessiblePhysicalInterfaceCount++;
                        break;
                    case ProbeHandleOpenKind.AccessDenied:
                        blockedPhysicalInterfaceCount++;
                        break;
                    case ProbeHandleOpenKind.NotFound:
                        notFoundPhysicalInterfaceCount++;
                        break;
                    default:
                        ambiguousPhysicalInterfaceErrorCount++;
                        break;
                }
            }
            else if (obs.Origin is DeviceOrigin.VirtualKnown or DeviceOrigin.VirtualUnknown)
            {
                var deviceKey = !string.IsNullOrWhiteSpace(obs.InstanceId) ? obs.InstanceId : normalizedPath;

                if (!string.IsNullOrWhiteSpace(obs.InstanceId))
                {
                    virtualIds.Add(obs.InstanceId);
                }

                if (!string.IsNullOrWhiteSpace(obs.PersistentKey))
                {
                    virtualKeys.Add(obs.PersistentKey);
                }

                if (!virtualInterfacesByKey.TryGetValue(deviceKey, out var list))
                {
                    list = [];
                    virtualInterfacesByKey[deviceKey] = list;
                }

                list.Add(obs);
                virtualInterfaceCount++;

                if (obs.OpenKind == ProbeHandleOpenKind.Opened)
                {
                    accessibleVirtualInterfaceCount++;
                }
            }
        }

        var accessiblePhysicalCount = 0;
        var blockedPhysicalCount = 0;
        var notFoundPhysicalCount = 0;
        var ambiguousPhysicalErrorCount = 0;

        foreach (var group in physicalInterfacesByKey.Values)
        {
            var hasOpened = group.Any(i => i.OpenKind == ProbeHandleOpenKind.Opened);
            var hasNotFound = group.Any(i => i.OpenKind == ProbeHandleOpenKind.NotFound);
            var hasAmbiguous = group.Any(i => i.OpenKind is ProbeHandleOpenKind.InvalidPath or ProbeHandleOpenKind.SharingViolation or ProbeHandleOpenKind.OtherError);
            var allDenied = group.Count > 0 && group.All(i => i.OpenKind == ProbeHandleOpenKind.AccessDenied);

            if (hasOpened)
            {
                accessiblePhysicalCount++;
            }

            if (hasNotFound)
            {
                notFoundPhysicalCount++;
            }

            if (hasAmbiguous)
            {
                ambiguousPhysicalErrorCount++;
            }

            if (allDenied)
            {
                blockedPhysicalCount++;
            }
        }

        var accessibleVirtualCount = virtualInterfacesByKey.Values.Count(group => group.Any(i => i.OpenKind == ProbeHandleOpenKind.Opened));
        var hasIdentityOverlap = physicalIds.Overlaps(virtualIds) || physicalKeys.Overlaps(virtualKeys);
        var observedPhysicalKeys = physicalKeys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        var observedVirtualInstanceIds = virtualIds.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        var expectedPhysicalMatched = input.ExpectedPhysicalKeys.Count == 0
            || input.ExpectedPhysicalKeys.All(expected => physicalKeys.Contains(expected));

        var expectedVirtualSet = new HashSet<string>(expectedVirtualIds, StringComparer.OrdinalIgnoreCase);
        var expectedVirtualMatched = expectedVirtualIds.Count == 0
            || expectedVirtualIds.All(expected => virtualIds.Contains(expected));
        var foreignVirtualCount = expectedVirtualIds.Count == 0
            ? 0
            : virtualIds.Count(id => !expectedVirtualSet.Contains(id));

        var scenario = ClassifyScenario(
            input,
            physicalInterfacesByKey.Count,
            virtualInterfacesByKey.Count,
            physicalInterfaceCount,
            accessiblePhysicalInterfaceCount,
            blockedPhysicalInterfaceCount,
            notFoundPhysicalInterfaceCount,
            ambiguousPhysicalInterfaceErrorCount,
            accessiblePhysicalCount,
            blockedPhysicalCount,
            accessibleVirtualCount,
            hasIdentityOverlap,
            expectedPhysicalMatched,
            expectedVirtualMatched,
            foreignVirtualCount);

        var (verdict, exitCode) = EvaluateVerdict(input.ExpectedMode, scenario);

        return new ProbeEvaluationOutcome(
            scenario,
            verdict,
            exitCode,
            physicalInterfacesByKey.Count,
            virtualInterfacesByKey.Count,
            physicalInterfaceCount,
            accessiblePhysicalInterfaceCount,
            blockedPhysicalInterfaceCount,
            notFoundPhysicalInterfaceCount,
            ambiguousPhysicalInterfaceErrorCount,
            virtualInterfaceCount,
            accessibleVirtualInterfaceCount,
            accessiblePhysicalCount,
            blockedPhysicalCount,
            notFoundPhysicalCount,
            ambiguousPhysicalErrorCount,
            accessibleVirtualCount,
            hasIdentityOverlap,
            observedPhysicalKeys,
            expectedPhysicalMatched,
            observedVirtualInstanceIds,
            expectedVirtualMatched,
            foreignVirtualCount,
            input.TopologyStable,
            physicalHidLinks.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static string ClassifyScenario(
        ProbeEvaluationInput input,
        int physicalCount,
        int virtualCount,
        int physicalInterfaceCount,
        int accessiblePhysicalInterfaceCount,
        int blockedPhysicalInterfaceCount,
        int notFoundPhysicalInterfaceCount,
        int ambiguousPhysicalInterfaceErrorCount,
        int accessiblePhysicalCount,
        int blockedPhysicalCount,
        int accessibleVirtualCount,
        bool hasIdentityOverlap,
        bool expectedPhysicalMatched,
        bool expectedVirtualMatched,
        int foreignVirtualCount)
    {
        var isGameMode = string.Equals(input.ExpectedMode, "game", StringComparison.OrdinalIgnoreCase);

        if (isGameMode && input.RawInputAccessiblePhysicalCount > 0)
        {
            return "GAME_MODE_RAWINPUT_ACCESS_LEAK";
        }

        if (isGameMode && (accessiblePhysicalInterfaceCount > 0 || input.GameInputPhysicalCount > 0))
        {
            return "GAME_MODE_PHYSICAL_ACCESS_LEAK";
        }

        if (!input.TopologyStable)
        {
            return "INCONCLUSIVE_UNSTABLE_TOPOLOGY";
        }

        if (hasIdentityOverlap)
        {
            return "INCONCLUSIVE_IDENTITY_OVERLAP";
        }

        if (!input.RawInputEnumerationSucceeded || input.RawInputPartialFailure)
        {
            return "INCONCLUSIVE_RAWINPUT_ENUM_ERROR";
        }

        if (input.DirectInputControllerCount < 0
            || input.WinMmJoystickCount < 0
            || !string.IsNullOrWhiteSpace(input.DirectInputError)
            || !string.IsNullOrWhiteSpace(input.WinMmError)
            || (isGameMode && !input.GameInputAvailable))
        {
            return "INCONCLUSIVE_API_ERROR";
        }

        if (ambiguousPhysicalInterfaceErrorCount > 0
            || notFoundPhysicalInterfaceCount > 0
            || input.RawInputOtherErrorCount > 0
            || input.RawInputNotFoundPhysicalCount > 0)
        {
            return "INCONCLUSIVE_HANDLE_ERRORS";
        }

        if (input.ExpectedPhysicalKeys.Count > 0 && !expectedPhysicalMatched)
        {
            return "INCONCLUSIVE_EXPECTED_IDENTITY_MISMATCH";
        }

        if (input.ExpectedVirtualInstanceIds is { Count: > 0 } && (!expectedVirtualMatched || foreignVirtualCount > 0))
        {
            return "INCONCLUSIVE_VIRTUAL_IDENTITY_MISMATCH";
        }

        var giConsistent = input.GameInputPhysicalCount + input.GameInputVirtualCount + input.GameInputOtherCount == input.GameInputConnectedCount;
        if (!giConsistent)
        {
            return "INCONCLUSIVE_GAMEINPUT_MISMATCH";
        }

        var giIsolated = input.GameInputAvailable
            && input.GameInputPhysicalCount == 0
            && input.GameInputOtherCount == 0
            && input.GameInputVirtualCount == input.ExpectedRoutes
            && input.GameInputConnectedCount == input.ExpectedRoutes;

        var handlesAndApisIsolated = input.TopologyStable
            && expectedPhysicalMatched
            && expectedVirtualMatched
            && foreignVirtualCount == 0
            && physicalCount == input.ExpectedRoutes
            && blockedPhysicalCount == input.ExpectedRoutes
            && physicalInterfaceCount >= input.ExpectedRoutes
            && blockedPhysicalInterfaceCount == physicalInterfaceCount
            && accessiblePhysicalInterfaceCount == 0
            && virtualCount == input.ExpectedRoutes
            && accessibleVirtualCount == input.ExpectedRoutes
            && input.ConnectedXInputCount == input.ExpectedRoutes
            && input.DirectInputControllerCount == input.ExpectedRoutes
            && input.WinMmJoystickCount == input.ExpectedRoutes
            && giIsolated;

        if (handlesAndApisIsolated && input.RawInputPhysicalCount == 0)
        {
            return "GAME_MODE";
        }

        if (handlesAndApisIsolated
            && input.RawInputPhysicalCount > 0
            && input.RawInputBlockedPhysicalCount == input.RawInputPhysicalCount
            && input.RawInputAccessiblePhysicalCount == 0
            && input.RawInputNotFoundPhysicalCount == 0
            && input.RawInputOtherErrorCount == 0)
        {
            return "GAME_MODE_RAWINPUT_ENUM_VISIBLE";
        }

        if (accessiblePhysicalCount == input.ExpectedRoutes
            && accessibleVirtualCount == 0
            && virtualCount == 0
            && input.ConnectedXInputCount == input.ExpectedRoutes
            && (!input.GameInputAvailable || input.GameInputPhysicalCount == input.ExpectedRoutes))
        {
            return "BASE_OR_RESTORED";
        }

        if (input.GameInputPhysicalCount > 0 && accessibleVirtualCount >= 1)
        {
            return "EXPERIMENTAL_VISIBLE_DUPLICATES";
        }

        if (accessiblePhysicalCount >= 1 && accessibleVirtualCount >= 1)
        {
            return "EXPERIMENTAL_VISIBLE_DUPLICATES";
        }

        if (physicalCount == 0 && virtualCount == 0 && input.ConnectedXInputCount == 0)
        {
            return "NO_CONTROLLERS";
        }

        return "MIXED_OR_PARTIAL";
    }

    private static (string Verdict, int ExitCode) EvaluateVerdict(string expectedMode, string scenario)
    {
        if (scenario is "GAME_MODE_RAWINPUT_ACCESS_LEAK" or "GAME_MODE_PHYSICAL_ACCESS_LEAK")
        {
            return ("FAIL", ExitFail);
        }

        if (scenario.StartsWith("INCONCLUSIVE_", StringComparison.Ordinal) || scenario == "GAME_MODE_RAWINPUT_ENUM_VISIBLE")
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

    public static async Task<(bool Stable, int Checks)> VerifyTopologyStabilityAsync(
        string initialSignature,
        Func<Task<string>> captureSignatureAsync,
        int confirmationChecks = 2)
    {
        ArgumentNullException.ThrowIfNull(captureSignatureAsync);
        var checks = Math.Max(1, confirmationChecks);
        for (var check = 1; check <= checks; check++)
        {
            var current = await captureSignatureAsync().ConfigureAwait(false);
            if (!string.Equals(initialSignature, current, StringComparison.OrdinalIgnoreCase))
            {
                return (false, check);
            }
        }

        return (true, checks);
    }
}
