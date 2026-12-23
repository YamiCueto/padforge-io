using PadForge.Domain;

namespace PadForge.Application.Models;

public sealed record PortableDeviceAssignment(
    string AliasName,
    ControllerLayoutId VisualLayout,
    string AssignedProfileId,
    string? OptionalPhysicalKey = null);

public sealed record PortableAppPreferences(
    ControllerLayoutId DefaultLayout,
    int UiRefreshIntervalMs,
    bool MinimizeToTray,
    string EmergencyHotkey,
    string GlobalEmergencyHotkey,
    string PreferredCaptureMode);

public sealed record PortableConfigurationBundle(
    int SchemaVersion,
    DateTimeOffset ExportedUtc,
    string AppVersion,
    IReadOnlyList<MappingProfile> Profiles,
    IReadOnlyList<PortableDeviceAssignment> DeviceAssignments,
    PortableAppPreferences Preferences);

public sealed record PortableConfigValidationResult(
    bool IsValid,
    PortableConfigurationBundle? Bundle,
    string ErrorMessage,
    int ProfileConflictCount,
    int SkippedPrivatePathCount,
    string Summary);
