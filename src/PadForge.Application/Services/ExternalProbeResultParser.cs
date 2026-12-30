using System.Text.Json;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public static class ExternalProbeResultParser
{
    public static ExternalProbeResult Parse(int exitCode, string stdout, string stderr, int expectedRoutes)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? "sin salida JSON" : stderr.Trim();
            return new ExternalProbeResult(
                ProbeVerdict.Inconclusive,
                $"La sonda devolvió EXIT={exitCode} con salida vacía o no estructurada ({detail}).");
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
                $"La sonda devolvió EXIT={exitCode} con JSON inválido: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"La sonda devolvió EXIT={exitCode} con JSON incompatible (raíz no objeto).");
            }

            if (!TryGetString(root, "Scenario", out var scenario)
                || !TryGetString(root, "Verdict", out var verdictText)
                || !TryGetInt(root, "ExitCode", out var reportedExit)
                || !TryGetInt(root, "ExpectedRoutes", out var reportedExpectedRoutes)
                || !TryGetInt(root, "ConnectedXInputCount", out var xinputCount)
                || !TryGetInt(root, "DirectInputControllerCount", out var diCount)
                || !TryGetInt(root, "WinMmJoystickCount", out var winMmCount)
                || !TryGetInt(root, "PhysicalDeviceCount", out var physicalCount)
                || !TryGetInt(root, "VirtualDeviceCount", out var virtualCount)
                || !TryGetInt(root, "AccessiblePhysicalCount", out var accessiblePhysical)
                || !TryGetInt(root, "BlockedPhysicalCount", out var blockedPhysical)
                || !TryGetInt(root, "AmbiguousPhysicalErrorCount", out var ambiguousPhysicalErrors)
                || !TryGetInt(root, "AccessibleVirtualCount", out var accessibleVirtual)
                || !TryGetInt(root, "RawInputPhysicalCount", out var rawEnumCount)
                || !TryGetInt(root, "RawInputAccessiblePhysicalCount", out var rawOpenCount)
                || !TryGetInt(root, "RawInputBlockedPhysicalCount", out var rawBlockedCount)
                || !TryGetInt(root, "RawInputOtherErrorCount", out var rawOtherErrCount))
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Inconclusive,
                    $"La sonda devolvió EXIT={exitCode} con esquema JSON incompleto.");
            }

            var hasNotFoundPhysical = TryGetInt(root, "NotFoundPhysicalCount", out var notFoundPhysical);
            var hasRawNotFound = TryGetInt(root, "RawInputNotFoundPhysicalCount", out var rawNotFound);
            var hasRawEnumSucceeded = TryGetBool(root, "RawInputEnumerationSucceeded", out var rawEnumSucceeded);
            var hasRawPartialFailure = TryGetBool(root, "RawInputPartialFailure", out var rawPartialFailure);
            var hasIdentityOverlapField = TryGetBool(root, "HasIdentityOverlap", out var hasIdentityOverlap);

            var rawAccessLeak = rawOpenCount > 0
                || string.Equals(scenario, "GAME_MODE_RAWINPUT_ACCESS_LEAK", StringComparison.OrdinalIgnoreCase);
            var rawAccessBlocked = hasRawEnumSucceeded
                && rawEnumSucceeded
                && hasRawPartialFailure
                && !rawPartialFailure
                && rawEnumCount > 0
                && rawEnumCount == expectedRoutes
                && rawOpenCount == 0
                && (!hasRawNotFound || rawNotFound == 0)
                && rawOtherErrCount == 0
                && rawBlockedCount == rawEnumCount;

            if (exitCode == 0)
            {
                var hasRequiredPassEvidence = hasNotFoundPhysical
                    && hasRawNotFound
                    && hasRawEnumSucceeded
                    && hasRawPartialFailure
                    && hasIdentityOverlapField;

                var consistentPass = hasRequiredPassEvidence
                    && reportedExit == 0
                    && string.Equals(verdictText, "PASS", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(scenario, "GAME_MODE", StringComparison.OrdinalIgnoreCase)
                    && reportedExpectedRoutes == expectedRoutes
                    && xinputCount == expectedRoutes
                    && diCount == expectedRoutes
                    && winMmCount == expectedRoutes
                    && physicalCount == expectedRoutes
                    && virtualCount == expectedRoutes
                    && accessiblePhysical == 0
                    && blockedPhysical == expectedRoutes
                    && notFoundPhysical == 0
                    && ambiguousPhysicalErrors == 0
                    && accessibleVirtual == expectedRoutes
                    && rawEnumSucceeded
                    && !rawPartialFailure
                    && rawEnumCount == 0
                    && rawOpenCount == 0
                    && rawNotFound == 0
                    && rawOtherErrCount == 0
                    && !hasIdentityOverlap;

                if (!consistentPass)
                {
                    return new ExternalProbeResult(
                        ProbeVerdict.Inconclusive,
                        $"EXIT=0 rechazado por evidencia JSON inconsistente o insuficiente (scenario={scenario}, phys={physicalCount}, blocked={blockedPhysical}, notFound={notFoundPhysical}, virt={virtualCount}, rawFields={hasRequiredPassEvidence}, rawOk={rawEnumSucceeded}, rawPartial={rawPartialFailure}).",
                        scenario,
                        stdout,
                        RawInputAccessBlocked: false,
                        RawInputAccessLeakDetected: rawAccessLeak);
                }

                return new ExternalProbeResult(
                    ProbeVerdict.Pass,
                    "PASS",
                    scenario,
                    stdout,
                    RawInputAccessBlocked: true,
                    RawInputAccessLeakDetected: false);
            }

            if (exitCode == 1)
            {
                return new ExternalProbeResult(
                    ProbeVerdict.Fail,
                    rawAccessLeak
                        ? $"Fuga real detectada: RawInput permitió abrir {rawOpenCount} dispositivo(s) físico(s)."
                        : "La sonda externa detectó visibilidad no deseada o discrepancia en XInput.",
                    scenario,
                    stdout,
                    RawInputAccessBlocked: false,
                    RawInputAccessLeakDetected: rawAccessLeak);
            }

            var message = rawAccessBlocked
                ? $"RawInput enumera {rawEnumCount} nodo(s) físico(s), pero el acceso está bloqueado (Win32=5, abiertos=0). EXIT={exitCode}."
                : $"La sonda externa devolvió resultado inconcluso (EXIT={exitCode}, scenario={scenario}, rawOk={rawEnumSucceeded}, rawPartial={rawPartialFailure}, notFound={notFoundPhysical}).";

            return new ExternalProbeResult(
                ProbeVerdict.Inconclusive,
                message,
                scenario,
                stdout,
                RawInputAccessBlocked: rawAccessBlocked,
                RawInputAccessLeakDetected: rawAccessLeak);
        }
    }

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
