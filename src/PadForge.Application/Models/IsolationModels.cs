namespace PadForge.Application.Models;

public sealed record HidHideInstallationInfo(
    bool IsInstalled,
    string CliPath,
    string DriverPath,
    string CliVersion,
    string DriverVersion,
    bool IsCliSignatureValid,
    bool IsDriverSignatureValid,
    string ServiceStatus,
    string Reason);

public sealed record IsolationStateSnapshot(
    bool IsCloakingEnabled,
    bool IsInverseCloakEnabled,
    IReadOnlyList<string> AllowedApplications,
    IReadOnlyList<string> HiddenDeviceInstancePaths,
    DateTimeOffset TimestampUtc);

public sealed record IsolationGamingDevice(
    string FriendlyName,
    string DeviceInstancePath,
    string BaseContainerDeviceInstancePath,
    bool Present,
    bool GamingDevice,
    string Usage);

public sealed record IsolationRecoveryRecord(
    string SessionId,
    DateTimeOffset CreatedUtc,
    int ProcessId,
    IsolationStateSnapshot OriginalState,
    IReadOnlyList<string> AddedApplications,
    IReadOnlyList<string> AddedHiddenDevices,
    IReadOnlyList<string> OwnedVirtualIds,
    bool ChangedCloakState,
    bool IsCompleted);

public sealed record IsolationOperationLogEntry(
    DateTimeOffset TimestampUtc,
    string Command,
    int ExitCode,
    bool Succeeded,
    string Summary);

public sealed record IsolationSessionOutcome(
    bool Succeeded,
    bool RequiresRecovery,
    string Message,
    IsolationStateSnapshot? VerifiedState);

public sealed record HidHideOrphanDiagnosis(
    bool IsHidHideInstalled,
    bool IsCloakingEnabled,
    bool IsInverseCloakEnabled,
    bool HasPendingRecoveryRecord,
    string? PendingRecoverySessionId,
    bool HasPreexistingOrOrphanCloak,
    IReadOnlyList<string> HiddenDeviceInstancePaths,
    IReadOnlyList<string> AllowedApplications,
    IReadOnlyList<string> ForeignApplications,
    string Summary);
