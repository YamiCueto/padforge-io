using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed partial class Win32PnPDeviceEnumerator
{
    private const int CrSuccess = 0;
    private const uint CmLocateDevNodeNormal = 0;
    private const uint DevPropTypeString = 18;
    private const uint DevPropTypeStringList = 8210;
    private const uint DevPropTypeGuid = 13;
    private const uint CmGetDeviceInterfaceListPresent = 0;

    private static Guid HidInterfaceClassGuid = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    private static Guid XusbInterfaceClassGuid = new("EC87F1E3-C13B-4100-B5F7-8B84D54260CB");

    private static readonly DevPropKey KeyEnumeratorName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 24);
    private static readonly DevPropKey KeyContainerId = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private static readonly DevPropKey KeyLocationPaths = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 37);
    private static readonly DevPropKey KeyBusReportedDesc = new(new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), 4);
    private static readonly DevPropKey KeyDriverInfPath = new(new Guid("A8B865DD-2E3D-4094-AD97-E593A70C75D6"), 5);
    private static readonly DevPropKey KeyDeviceInstanceId = new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 256);

    public IReadOnlyList<DeviceDescriptor> EnumerateHidGamepads()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var paths = GetDeviceInterfacePaths(ref HidInterfaceClassGuid);
        var descriptors = new List<DeviceDescriptor>();

        foreach (var path in paths)
        {
            if (!path.Contains("VID_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var instanceId = GetInterfaceInstanceId(path);
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                instanceId = DeriveInstanceIdFromInterfacePath(path);
            }

            if (string.IsNullOrWhiteSpace(instanceId))
            {
                continue;
            }

            var descriptor = BuildDescriptor(instanceId, path);
            if (descriptor is not null && IsGamepadCandidate(descriptor))
            {
                descriptors.Add(descriptor);
            }
        }

        return descriptors;
    }

    public IReadOnlyList<string> EnumerateXusbInterfacePaths()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        return GetDeviceInterfacePaths(ref XusbInterfaceClassGuid);
    }

    public DeviceDescriptor? BuildDescriptor(string instanceId, string devicePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (CM_Locate_DevNodeW(out var devInst, instanceId, CmLocateDevNodeNormal) != CrSuccess)
        {
            return null;
        }

        var ancestors = new List<string>();
        var current = devInst;
        var parentInstanceId = string.Empty;
        var locationPath = string.Empty;
        var driverInfPath = GetStringProperty(devInst, KeyDriverInfPath);
        var enumeratorName = GetStringProperty(devInst, KeyEnumeratorName);
        var busReportedDesc = GetStringProperty(devInst, KeyBusReportedDesc);
        var containerId = GetGuidProperty(devInst, KeyContainerId);
        var serialNumber = string.Empty;

        for (var depth = 0; depth < 12; depth++)
        {
            if (CM_Get_Parent(out var parentInst, current, 0) != CrSuccess)
            {
                break;
            }

            var parentId = GetDeviceId(parentInst);
            if (string.IsNullOrWhiteSpace(parentId) || string.Equals(parentId, "HTREE\\ROOT\\0", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (depth == 0)
            {
                parentInstanceId = parentId;
            }

            ancestors.Add(parentId);

            if (string.IsNullOrWhiteSpace(locationPath))
            {
                var candidateLocations = GetStringListProperty(parentInst, KeyLocationPaths);
                if (candidateLocations.Count > 0)
                {
                    locationPath = candidateLocations[0];
                }
            }

            if (string.IsNullOrWhiteSpace(busReportedDesc))
            {
                busReportedDesc = GetStringProperty(parentInst, KeyBusReportedDesc);
            }

            if (string.IsNullOrWhiteSpace(driverInfPath) || string.Equals(driverInfPath, "input.inf", StringComparison.OrdinalIgnoreCase))
            {
                var parentInf = GetStringProperty(parentInst, KeyDriverInfPath);
                if (!string.IsNullOrWhiteSpace(parentInf) && !string.Equals(parentInf, "input.inf", StringComparison.OrdinalIgnoreCase))
                {
                    driverInfPath = parentInf;
                }
            }

            if (string.IsNullOrWhiteSpace(serialNumber) && IsUsbRootDeviceNode(parentId))
            {
                serialNumber = ExtractUsbSerialFromInstanceId(parentId);
            }

            current = parentInst;
        }

        if (string.IsNullOrWhiteSpace(locationPath))
        {
            var ownLocations = GetStringListProperty(devInst, KeyLocationPaths);
            if (ownLocations.Count > 0)
            {
                locationPath = ownLocations[0];
            }
        }

        var (vid, pid) = ExtractVidPid(instanceId);

        return new DeviceDescriptor(
            instanceId,
            parentInstanceId,
            enumeratorName,
            locationPath,
            serialNumber,
            vid,
            pid,
            driverInfPath,
            busReportedDesc,
            XInputSlotHint: null,
            ContainerId: containerId,
            AncestorInstanceIds: ancestors,
            DevicePath: devicePath);
    }

    private static bool IsGamepadCandidate(DeviceDescriptor descriptor)
    {
        if (descriptor.InstanceId.Contains("IG_", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(descriptor.VendorId, "045E", StringComparison.OrdinalIgnoreCase)
            && string.Equals(descriptor.ProductId, "028E", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return descriptor.BusReportedDescription.Contains("XBOX", StringComparison.OrdinalIgnoreCase)
            || descriptor.BusReportedDescription.Contains("Controller", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUsbRootDeviceNode(string instanceId)
    {
        if (!instanceId.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !instanceId.Contains("&IG_", StringComparison.OrdinalIgnoreCase)
            && !instanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractUsbSerialFromInstanceId(string instanceId)
    {
        var lastSlash = instanceId.LastIndexOf('\\');
        if (lastSlash < 0 || lastSlash >= instanceId.Length - 1)
        {
            return string.Empty;
        }

        var tail = instanceId[(lastSlash + 1)..];
        return tail.Contains('&') ? string.Empty : tail;
    }

    private static (string Vid, string Pid) ExtractVidPid(string instanceId)
    {
        var vidMatch = VidRegex().Match(instanceId);
        var pidMatch = PidRegex().Match(instanceId);
        var vid = vidMatch.Success ? vidMatch.Groups[1].Value.ToUpperInvariant() : string.Empty;
        var pid = pidMatch.Success ? pidMatch.Groups[1].Value.ToUpperInvariant() : string.Empty;
        return (vid, pid);
    }

    private static string[] GetDeviceInterfacePaths(ref Guid classGuid)
    {
        if (CM_Get_Device_Interface_List_SizeW(out var length, ref classGuid, null, CmGetDeviceInterfaceListPresent) != CrSuccess
            || length <= 1)
        {
            return [];
        }

        var buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(ref classGuid, null, buffer, length, CmGetDeviceInterfaceListPresent) != CrSuccess)
        {
            return [];
        }

        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string GetInterfaceInstanceId(string deviceInterfacePath)
    {
        var key = KeyDeviceInstanceId;
        var bufferSize = 512u;
        var buffer = new byte[bufferSize];

        var result = CM_Get_Device_Interface_PropertyW(
            deviceInterfacePath,
            ref key,
            out var propType,
            buffer,
            ref bufferSize,
            0);

        if (result != CrSuccess || propType != DevPropTypeString || bufferSize < 2)
        {
            return string.Empty;
        }

        return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)bufferSize).TrimEnd('\0');
    }

    private static string DeriveInstanceIdFromInterfacePath(string path)
    {
        var trimmed = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        var guidStart = trimmed.LastIndexOf("#{", StringComparison.Ordinal);
        if (guidStart > 0)
        {
            trimmed = trimmed[..guidStart];
        }

        return trimmed.Replace('#', '\\').ToUpperInvariant();
    }

    private static string GetDeviceId(uint devInst)
    {
        var buffer = new char[512];
        return CM_Get_Device_IDW(devInst, buffer, buffer.Length, 0) == CrSuccess
            ? new string(buffer).TrimEnd('\0')
            : string.Empty;
    }

    private static string GetStringProperty(uint devInst, DevPropKey key)
    {
        var bufferSize = 1024u;
        var buffer = new byte[bufferSize];
        var result = CM_Get_DevNode_PropertyW(devInst, ref key, out var propType, buffer, ref bufferSize, 0);
        if (result != CrSuccess || propType != DevPropTypeString || bufferSize < 2)
        {
            return string.Empty;
        }

        return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)bufferSize).TrimEnd('\0');
    }

    private static List<string> GetStringListProperty(uint devInst, DevPropKey key)
    {
        var bufferSize = 2048u;
        var buffer = new byte[bufferSize];
        var result = CM_Get_DevNode_PropertyW(devInst, ref key, out var propType, buffer, ref bufferSize, 0);
        if (result != CrSuccess || propType != DevPropTypeStringList || bufferSize < 2)
        {
            return [];
        }

        var raw = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)bufferSize);
        return raw.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static string GetGuidProperty(uint devInst, DevPropKey key)
    {
        var bufferSize = 16u;
        var buffer = new byte[bufferSize];
        var result = CM_Get_DevNode_PropertyW(devInst, ref key, out var propType, buffer, ref bufferSize, 0);
        if (result != CrSuccess || propType != DevPropTypeGuid || bufferSize != 16)
        {
            return string.Empty;
        }

        return new Guid(buffer).ToString("B").ToUpperInvariant();
    }

    [GeneratedRegex("VID_([0-9A-Fa-f]{4})", RegexOptions.CultureInvariant)]
    private static partial Regex VidRegex();

    [GeneratedRegex("PID_([0-9A-Fa-f]{4})", RegexOptions.CultureInvariant)]
    private static partial Regex PidRegex();

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid fmtid, uint pid)
    {
        public Guid Fmtid = fmtid;
        public uint Pid = pid;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_SizeW(
        out uint bufferLength,
        ref Guid interfaceClassGuid,
        string? deviceId,
        uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(
        ref Guid interfaceClassGuid,
        string? deviceId,
        [Out] char[] buffer,
        uint bufferLength,
        uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_PropertyW(
        string deviceInterface,
        ref DevPropKey propertyKey,
        out uint propertyType,
        [Out] byte[] propertyBuffer,
        ref uint propertyBufferSize,
        uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(
        out uint devInst,
        string deviceId,
        uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parentDevInst, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, [Out] char[] buffer, int bufferLength, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_PropertyW(
        uint devInst,
        ref DevPropKey propertyKey,
        out uint propertyType,
        [Out] byte[] propertyBuffer,
        ref uint propertyBufferSize,
        uint flags);
}
