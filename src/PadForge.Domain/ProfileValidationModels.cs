namespace PadForge.Domain;

public sealed record MappingConflict(
    string TargetName,
    IReadOnlyList<string> ConflictingSources,
    string Message);

public sealed record ProfileValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<MappingConflict> Conflicts);

public sealed record DevicePreferences(
    string PersistentKey,
    string CustomName,
    ControllerLayoutId VisualLayout,
    string AssignedProfileId);
