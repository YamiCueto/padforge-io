using System.Text.Json;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public static class ExternalProbeResultParser
{
    public const int ExpectedSchemaVersion = 3;

    public static ExternalProbeResult Parse(
        int exitCode,
        string stdout,
        string stderr,
        int expectedRoutes,
        string expectedMode = "game",
        IReadOnlyList<string>? expectedPhysicalKeys = null,
        IReadOnlyList<string>? expectedVirtualIds = null)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? "sin salida JSON" : stderr.Trim();
            return new ExternalProbeResult(
                ProbeVerdict.Inconclusive,
                $"La sonda devolvió EXIT={exitCode} con salida vacía o no estructurada ({detail}).",
                AllNonRawLayersIsolated: false);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(stdout);
        }
        catch (Exception ex)
        {
            return new ExternalProbeResult(
                ProbeVerdict.Inconclusive,
                $"La sonda devolvió EXIT={exitCode} con JSON inválido: {ex.Message}",
                AllNonRawLayersIsolated: false);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"La sonda devolvió EXIT={exitCode} con JSON incompatible (raíz no objeto).",
                    AllNonRawLayersIsolated: false);
            }

            if (!TryGetInt(root, "SchemaVersion", out var schemaVersion)
                || schemaVersion != ExpectedSchemaVersion)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"EXIT={exitCode} rechazado por versión de esquema JSON incompatible (se esperaba {ExpectedSchemaVersion}).",
                    AllNonRawLayersIsolated: false);
            }

            if (!TryGetString(root, "Scenario", out var scenario)
                || !TryGetString(root, "Verdict", out var verdictText)
                || !TryGetInt(root, "ExitCode", out var reportedExit)
                || !TryGetInt(root, "ExpectedRoutes", out var reportedExpectedRoutes)
                || !TryGetString(root, "ExpectedMode", out var reportedExpectedMode)
                || !TryGetInt(root, "ConnectedXInputCount", out var xinputCount)
                || !TryGetInt(root, "DirectInputControllerCount", out var diCount)
                || !TryGetInt(root, "WinMmJoystickCount", out var winMmCount)
                || !TryGetBool(root, "GameInputAvailable", out var giAvailable)
                || !TryGetInt(root, "GameInputConnectedCount", out var giConnected)
                || !TryGetInt(root, "GameInputPhysicalCount", out var giPhysical)
                || !TryGetInt(root, "GameInputVirtualCount", out var giVirtual)
                || !TryGetInt(root, "GameInputOtherCount", out var giOther)
                || !TryGetInt(root, "PhysicalDeviceCount", out var physicalCount)
                || !TryGetInt(root, "VirtualDeviceCount", out var virtualCount)
                || !TryGetInt(root, "PhysicalInterfaceCount", out var physicalInterfaces)
                || !TryGetInt(root, "AccessiblePhysicalInterfaceCount", out var accessiblePhysicalInterfaces)
                || !TryGetInt(root, "BlockedPhysicalInterfaceCount", out var blockedPhysicalInterfaces)
                || !TryGetInt(root, "NotFoundPhysicalInterfaceCount", out var notFoundPhysicalInterfaces)
                || !TryGetInt(root, "AmbiguousPhysicalInterfaceErrorCount", out var ambiguousPhysicalInterfaces)
                || !TryGetInt(root, "VirtualInterfaceCount", out var virtualInterfaces)
                || !TryGetInt(root, "AccessibleVirtualInterfaceCount", out var accessibleVirtualInterfaces)
                || !TryGetInt(root, "AccessiblePhysicalCount", out var accessiblePhysical)
                || !TryGetInt(root, "BlockedPhysicalCount", out var blockedPhysical)
                || !TryGetInt(root, "NotFoundPhysicalCount", out var notFoundPhysical)
                || !TryGetInt(root, "AmbiguousPhysicalErrorCount", out var ambiguousPhysicalErrors)
                || !TryGetInt(root, "AccessibleVirtualCount", out var accessibleVirtual)
                || !TryGetBool(root, "HasIdentityOverlap", out var hasIdentityOverlap)
                || !TryGetBool(root, "ExpectedPhysicalKeysMatched", out var expectedKeysMatched)
                || !TryGetBool(root, "ExpectedVirtualIdsMatched", out var expectedVirtualIdsMatched)
                || !TryGetInt(root, "ForeignVirtualCount", out var foreignVirtualCount)
                || !TryGetBool(root, "TopologyStable", out var topologyStable)
                || !TryGetStringArray(root, "ObservedVirtualInstanceIds", out var observedVirtualIds)
                || !TryGetBool(root, "RawInputEnumerationSucceeded", out var rawEnumSucceeded)
                || !TryGetBool(root, "RawInputPartialFailure", out var rawPartialFailure)
                || !TryGetInt(root, "RawInputPhysicalCount", out var rawEnumCount)
                || !TryGetInt(root, "RawInputAccessiblePhysicalCount", out var rawOpenCount)
                || !TryGetInt(root, "RawInputBlockedPhysicalCount", out var rawBlockedCount)
                || !TryGetInt(root, "RawInputNotFoundPhysicalCount", out var rawNotFound)
                || !TryGetInt(root, "RawInputOtherErrorCount", out var rawOtherErrCount))
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"La sonda devolvió EXIT={exitCode} con esquema JSON v{ExpectedSchemaVersion} incompleto.",
                    AllNonRawLayersIsolated: false);
            }

            if (HasAnyNegative(
                reportedExpectedRoutes,
                xinputCount,
                diCount,
                winMmCount,
                giConnected,
                giPhysical,
                giVirtual,
                giOther,
                physicalCount,
                virtualCount,
                physicalInterfaces,
                accessiblePhysicalInterfaces,
                blockedPhysicalInterfaces,
                notFoundPhysicalInterfaces,
                ambiguousPhysicalInterfaces,
                virtualInterfaces,
                accessibleVirtualInterfaces,
                accessiblePhysical,
                blockedPhysical,
                notFoundPhysical,
                ambiguousPhysicalErrors,
                accessibleVirtual,
                foreignVirtualCount,
                rawEnumCount,
                rawOpenCount,
                rawBlockedCount,
                rawNotFound,
                rawOtherErrCount))
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"EXIT={exitCode} rechazado: el reporte contiene contadores negativos o errores de API.",
                    scenario,
                    stdout,
                    AllNonRawLayersIsolated: false);
            }

            var expectedVerdictMatchesExit = (reportedExit == 0 && string.Equals(verdictText, "PASS", StringComparison.OrdinalIgnoreCase))
                || (reportedExit == 1 && string.Equals(verdictText, "FAIL", StringComparison.OrdinalIgnoreCase))
                || (reportedExit == 2 && string.Equals(verdictText, "INCONCLUSIVE", StringComparison.OrdinalIgnoreCase));

            if (exitCode != reportedExit || !expectedVerdictMatchesExit)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"EXIT={exitCode} contradictorio respecto a JSON ExitCode={reportedExit}, Verdict='{verdictText}'.",
                    scenario,
                    stdout,
                    AllNonRawLayersIsolated: false);
            }

            if (reportedExpectedRoutes != expectedRoutes
                || !string.Equals(reportedExpectedMode, expectedMode, StringComparison.OrdinalIgnoreCase))
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"EXIT={exitCode} no corresponde a la consulta esperada (routes={reportedExpectedRoutes}/{expectedRoutes}, mode='{reportedExpectedMode}'/'{expectedMode}').",
                    scenario,
                    stdout,
                    AllNonRawLayersIsolated: false);
            }

            var observedKeysOk = true;
            if (expectedPhysicalKeys is { Count: > 0 })
            {
                if (!TryGetStringArray(root, "ObservedPhysicalKeys", out var observedKeys))
                {
                    observedKeysOk = false;
                }
                else
                {
                    var observedSet = new HashSet<string>(observedKeys, StringComparer.OrdinalIgnoreCase);
                    observedKeysOk = expectedPhysicalKeys.All(observedSet.Contains);
                }
            }

            var observedVirtualsOk = true;
            if (expectedVirtualIds is { Count: > 0 })
            {
                var expectedVirtualSet = new HashSet<string>(expectedVirtualIds, StringComparer.OrdinalIgnoreCase);
                var observedVirtualSet = new HashSet<string>(observedVirtualIds, StringComparer.OrdinalIgnoreCase);
                observedVirtualsOk = observedVirtualSet.SetEquals(expectedVirtualSet);
            }

            var accessLeak = accessiblePhysical > 0
                || accessiblePhysicalInterfaces > 0
                || rawOpenCount > 0
                || giPhysical > 0
                || string.Equals(scenario, "GAME_MODE_RAWINPUT_ACCESS_LEAK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(scenario, "GAME_MODE_PHYSICAL_ACCESS_LEAK", StringComparison.OrdinalIgnoreCase);

            var diErr = TryGetOptionalString(root, "DirectInputError");
            var winMmErr = TryGetOptionalString(root, "WinMmError");
            var giConsistent = giPhysical + giVirtual + giOther == giConnected;
            var giIsolated = giAvailable
                && giConsistent
                && giPhysical == 0
                && giOther == 0
                && giVirtual == expectedRoutes
                && giConnected == expectedRoutes;

            var allNonRawLayersIsolated = topologyStable
                && !hasIdentityOverlap
                && expectedKeysMatched
                && observedKeysOk
                && expectedVirtualIdsMatched
                && foreignVirtualCount == 0
                && observedVirtualsOk
                && string.IsNullOrWhiteSpace(diErr)
                && string.IsNullOrWhiteSpace(winMmErr)
                && xinputCount == expectedRoutes
                && diCount == expectedRoutes
                && winMmCount == expectedRoutes
                && giIsolated
                && physicalCount == expectedRoutes
                && blockedPhysical == expectedRoutes
                && physicalInterfaces >= expectedRoutes
                && blockedPhysicalInterfaces == physicalInterfaces
                && accessiblePhysical == 0
                && accessiblePhysicalInterfaces == 0
                && notFoundPhysical == 0
                && notFoundPhysicalInterfaces == 0
                && ambiguousPhysicalErrors == 0
                && ambiguousPhysicalInterfaces == 0
                && virtualCount == expectedRoutes
                && virtualInterfaces >= expectedRoutes
                && accessibleVirtual == expectedRoutes
                && accessibleVirtualInterfaces >= expectedRoutes;

            var rawAccessBlocked = rawEnumSucceeded
                && !rawPartialFailure
                && rawEnumCount > 0
                && rawOpenCount == 0
                && rawNotFound == 0
                && rawOtherErrCount == 0
                && rawBlockedCount == rawEnumCount;

            if (accessLeak)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Fail,
                    $"Fuga real detectada (HID abierto={accessiblePhysicalInterfaces}, RawInput abierto={rawOpenCount}, GameInput físico={giPhysical}).",
                    scenario,
                    stdout,
                    RawInputAccessBlocked: false,
                    RawInputAccessLeakDetected: true,
                    AllNonRawLayersIsolated: false);
            }

            if (exitCode == 0)
            {
                var consistentPass = string.Equals(scenario, "GAME_MODE", StringComparison.OrdinalIgnoreCase)
                    && allNonRawLayersIsolated
                    && rawEnumSucceeded
                    && !rawPartialFailure
                    && rawEnumCount == 0
                    && rawOpenCount == 0
                    && rawNotFound == 0
                    && rawOtherErrCount == 0;

                if (!consistentPass)
                {
                    return new ExternalProbeResult(
                        ProbeVerdict.Inconclusive,
                        $"EXIT=0 rechazado por evidencia JSON inconsistente o insuficiente (scenario={scenario}, stable={topologyStable}, virtOk={expectedVirtualIdsMatched && observedVirtualsOk}, foreignVirt={foreignVirtualCount}, nonRawIsolated={allNonRawLayersIsolated}, giOk={giIsolated}, rawOk={rawEnumSucceeded}, rawPartial={rawPartialFailure}, rawEnum={rawEnumCount}).",
                        scenario,
                        stdout,
                        RawInputAccessBlocked: false,
                        RawInputAccessLeakDetected: false,
                        AllNonRawLayersIsolated: false);
                }

                return new ExternalProbeResult(
                    ProbeVerdict.Pass,
                    "PASS",
                    scenario,
                    stdout,
                    RawInputAccessBlocked: true,
                    RawInputAccessLeakDetected: false,
                    AllNonRawLayersIsolated: true);
            }

            if (exitCode == 1)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Fail,
                    "La sonda externa detectó visibilidad no deseada o discrepancia en las capas de acceso.",
                    scenario,
                    stdout,
                    RawInputAccessBlocked: false,
                    RawInputAccessLeakDetected: false,
                    AllNonRawLayersIsolated: false);
            }

            var message = allNonRawLayersIsolated && rawAccessBlocked
                ? $"RawInput enumera {rawEnumCount} interfaz(es) física(s), pero el acceso está bloqueado (Win32=5, abiertos=0) en todas las capas. EXIT={exitCode}."
                : $"La sonda externa devolvió resultado inconcluso (EXIT={exitCode}, scenario={scenario}, stable={topologyStable}, foreignVirt={foreignVirtualCount}, nonRawIsolated={allNonRawLayersIsolated}, giOk={giIsolated}, rawOk={rawEnumSucceeded}, rawPartial={rawPartialFailure}, notFound={notFoundPhysical}/{notFoundPhysicalInterfaces}/{rawNotFound}).";

            return new ExternalProbeResult(
                ProbeVerdict.Inconclusive,
                message,
                scenario,
                stdout,
                RawInputAccessBlocked: allNonRawLayersIsolated && rawAccessBlocked,
                RawInputAccessLeakDetected: false,
                AllNonRawLayersIsolated: allNonRawLayersIsolated);
        }
    }

    private static bool HasAnyNegative(params int[] values) => values.Any(v => v < 0);

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            value = prop.GetString() ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static string? TryGetOptionalString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static bool TryGetStringArray(JsonElement root, string name, out List<string> values)
    {
        values = [];
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var text = item.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                values.Add(text);
            }
        }

        return true;
    }

    private static bool TryGetInt(JsonElement root, string name, out int value)
    {
        if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryGetBool(JsonElement root, string name, out bool value)
    {
        if (root.TryGetProperty(name, out var prop) && (prop.ValueKind is JsonValueKind.True or JsonValueKind.False))
        {
            value = prop.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }
}
