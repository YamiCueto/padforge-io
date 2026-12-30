namespace PadForge.Application.Models;

public enum ProbeVerdict
{
    Pass = 0,
    Fail = 1,
    Inconclusive = 2,
    Missing = 3,
    Timeout = 4
}

public sealed record ExternalProbeResult(
    ProbeVerdict Verdict,
    string Message,
    string Scenario = "",
    string? RawDetailsJson = null,
    bool RawInputAccessBlocked = false,
    bool RawInputAccessLeakDetected = false,
    bool AllNonRawLayersIsolated = false);

public sealed record StopOperationResult(
    bool Succeeded,
    bool RequiresRecovery,
    bool EngineStoppedSucceeded,
    bool NeutralizeSucceeded,
    bool VirtualsRemovedSucceeded,
    bool HidHideRestoredSucceeded,
    int RemainingVirtualCount,
    IReadOnlyList<string> Errors,
    string SummaryMessage);
