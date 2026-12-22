namespace PadForge.Domain;

public sealed record DeviceIdentity(
    string PersistentKey,
    DeviceIdentityKeyKind KeyKind,
    DeviceOrigin Origin,
    string InstanceId,
    string DisplayName,
    string ContainerId = "")
{
    public bool IsEligibleForCapture =>
        Origin == DeviceOrigin.Physical
        && KeyKind != DeviceIdentityKeyKind.None
        && !string.IsNullOrWhiteSpace(PersistentKey);
}
