using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Infrastructure.Identity;

public sealed class PnPDeviceIdentityResolver : IDeviceIdentityResolver
{
    private static readonly string[] VirtualParentPrefixes =
    [
        "ROOT\\SYSTEM\\",
        "ROOT\\USB\\",
        "VHF\\",
        "SWD\\SYNTHETICGAMEPADENUM"
    ];

    private static readonly string[] VirtualDriverOrServiceTokens =
    [
        "VIGEMBUS",
        "USBIP2_UDE",
        "USBIPNE_UDE",
        "USBIP_WIN2",
        "USBIPNE_WIN",
        "XDC06HIDD",
        "SDVHID",
        "LOGI_JOY_BUS_ENUM"
    ];

    private static readonly string[] PhysicalParentPrefixes =
    [
        "USB\\ROOT_HUB",
        "PCI\\",
        "BTHENUM\\"
    ];

    private readonly HashSet<string> _ownedVirtualInstanceIds = new(StringComparer.OrdinalIgnoreCase);

    public void RegisterOwnedVirtualDevice(string instanceId)
    {
        if (!string.IsNullOrWhiteSpace(instanceId))
        {
            _ownedVirtualInstanceIds.Add(instanceId.Trim());
        }
    }

    public void UnregisterOwnedVirtualDevice(string instanceId)
    {
        if (!string.IsNullOrWhiteSpace(instanceId))
        {
            _ownedVirtualInstanceIds.Remove(instanceId.Trim());
        }
    }

    public DeviceIdentity Resolve(DeviceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        var instanceId = descriptor.InstanceId?.Trim() ?? string.Empty;
        var parentId = descriptor.ParentInstanceId?.Trim() ?? string.Empty;
        var displayName = string.IsNullOrWhiteSpace(descriptor.BusReportedDescription)
            ? instanceId
            : descriptor.BusReportedDescription.Trim();

        if (_ownedVirtualInstanceIds.Contains(instanceId) || IsKnownVirtual(descriptor, parentId))
        {
            return new DeviceIdentity(
                string.Empty,
                DeviceIdentityKeyKind.None,
                DeviceOrigin.VirtualKnown,
                instanceId,
                displayName);
        }

        if (!IsKnownPhysicalParent(parentId, descriptor.EnumeratorName))
        {
            return new DeviceIdentity(
                string.Empty,
                DeviceIdentityKeyKind.None,
                DeviceOrigin.Ambiguous,
                instanceId,
                displayName);
        }

        if (IsValidatedSerial(descriptor.SerialNumber))
        {
            var serialKey = $"serial:{NormalizeToken(descriptor.VendorId)}:{NormalizeToken(descriptor.ProductId)}:{descriptor.SerialNumber.Trim().ToUpperInvariant()}";
            return new DeviceIdentity(
                serialKey,
                DeviceIdentityKeyKind.ValidatedSerial,
                DeviceOrigin.Physical,
                instanceId,
                displayName);
        }

        if (!string.IsNullOrWhiteSpace(descriptor.LocationPath))
        {
            var locationKey = $"loc:{descriptor.LocationPath.Trim().ToUpperInvariant()}";
            return new DeviceIdentity(
                locationKey,
                DeviceIdentityKeyKind.LocationPath,
                DeviceOrigin.Physical,
                instanceId,
                displayName);
        }

        return new DeviceIdentity(
            string.Empty,
            DeviceIdentityKeyKind.None,
            DeviceOrigin.Physical,
            instanceId,
            displayName);
    }

    private static bool IsKnownVirtual(DeviceDescriptor descriptor, string parentId)
    {
        foreach (var prefix in VirtualParentPrefixes)
        {
            if (parentId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || descriptor.InstanceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var inf = descriptor.DriverInfPath ?? string.Empty;
        var enumerator = descriptor.EnumeratorName ?? string.Empty;

        foreach (var token in VirtualDriverOrServiceTokens)
        {
            if (parentId.Contains(token, StringComparison.OrdinalIgnoreCase)
                || inf.Contains(token, StringComparison.OrdinalIgnoreCase)
                || enumerator.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsKnownPhysicalParent(string parentId, string? enumeratorName)
    {
        if (string.IsNullOrWhiteSpace(parentId))
        {
            return false;
        }

        if (string.Equals(enumeratorName, "ROOT", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var prefix in PhysicalParentPrefixes)
        {
            if (parentId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidatedSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return false;
        }

        var trimmed = serial.Trim();
        if (trimmed.Length < 4)
        {
            return false;
        }

        if (AllCharactersEqual(trimmed))
        {
            return false;
        }

        if (LooksLikeZeroPaddedPlaceholder(trimmed))
        {
            return false;
        }

        return true;
    }

    private static bool AllCharactersEqual(string value)
    {
        var first = value[0];
        for (var i = 1; i < value.Length; i++)
        {
            if (value[i] != first)
            {
                return false;
            }
        }

        return true;
    }

    private static bool LooksLikeZeroPaddedPlaceholder(string value)
    {
        if (value.Length < 6)
        {
            return false;
        }

        var leadingZeros = 0;
        while (leadingZeros < value.Length && value[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        return leadingZeros >= value.Length - 2 && char.IsAsciiDigit(value[^1]);
    }

    private static string NormalizeToken(string? token) =>
        string.IsNullOrWhiteSpace(token) ? "UNKNOWN" : token.Trim().ToUpperInvariant();
}
