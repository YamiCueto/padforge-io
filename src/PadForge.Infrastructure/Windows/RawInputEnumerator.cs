using System.Runtime.InteropServices;

namespace PadForge.Infrastructure.Windows;

public sealed record RawInputDeviceEntry(IntPtr Handle, uint Type);

public sealed record RawInputEnumerationResult(
    bool Succeeded,
    bool PartialFailure,
    int Attempts,
    int TotalDevicesSeen,
    int HidDevicesSeen,
    int DeviceInfoFailures,
    IReadOnlyList<string> PhysicalMatches,
    int LastWin32Error,
    string? ErrorDetail);

public delegate uint RawInputGetDeviceListDelegate(RawInputDeviceEntry[]? list, ref uint count, out int win32Error);

public delegate uint RawInputGetDeviceNameDelegate(IntPtr device, out string? name, out int win32Error);

public static class RawInputEnumerator
{
    public const int ErrorInsufficientBuffer = 122;
    public const uint RawInputHidType = 2;
    public const uint RawInputErrorReturn = uint.MaxValue;
    public const int MaxAttempts = 3;

    public static RawInputEnumerationResult EnumeratePhysicalMatches(
        ISet<string> normalizedPhysicalHidPaths,
        RawInputGetDeviceListDelegate getDeviceList,
        RawInputGetDeviceNameDelegate getDeviceName,
        int maxAttempts = MaxAttempts)
    {
        ArgumentNullException.ThrowIfNull(normalizedPhysicalHidPaths);
        ArgumentNullException.ThrowIfNull(getDeviceList);
        ArgumentNullException.ThrowIfNull(getDeviceName);

        var attemptsLimit = Math.Max(1, maxAttempts);
        var lastError = 0;
        string? lastDetail = null;

        for (var attempt = 1; attempt <= attemptsLimit; attempt++)
        {
            uint count = 0;
            var sizeResult = getDeviceList(null, ref count, out var sizeErr);
            if (sizeResult == RawInputErrorReturn)
            {
                lastError = sizeErr;
                lastDetail = $"GetRawInputDeviceList(count) failed with Win32={sizeErr}.";
                if (sizeErr == ErrorInsufficientBuffer && attempt < attemptsLimit)
                {
                    continue;
                }

                return new RawInputEnumerationResult(false, false, attempt, 0, 0, 0, [], lastError, lastDetail);
            }

            if (count == 0)
            {
                return new RawInputEnumerationResult(true, false, attempt, 0, 0, 0, [], 0, null);
            }

            var buffer = new RawInputDeviceEntry[count];
            var fillCount = count;
            var fillResult = getDeviceList(buffer, ref fillCount, out var fillErr);
            if (fillResult == RawInputErrorReturn)
            {
                lastError = fillErr;
                lastDetail = $"GetRawInputDeviceList(fill) failed with Win32={fillErr}.";
                if (fillErr == ErrorInsufficientBuffer && attempt < attemptsLimit)
                {
                    continue;
                }

                return new RawInputEnumerationResult(false, false, attempt, 0, 0, 0, [], lastError, lastDetail);
            }

            if (fillCount > (uint)buffer.Length)
            {
                lastError = ErrorInsufficientBuffer;
                lastDetail = $"GetRawInputDeviceList returned count {fillCount} exceeding buffer {buffer.Length}.";
                if (attempt < attemptsLimit)
                {
                    continue;
                }

                return new RawInputEnumerationResult(false, true, attempt, (int)fillCount, 0, 0, [], lastError, lastDetail);
            }

            var itemsToInspect = (int)Math.Min(fillResult, fillCount);
            if (fillResult != fillCount)
            {
                lastError = fillErr;
                lastDetail = $"GetRawInputDeviceList partial fill: returned {fillResult} of {fillCount}.";
                if (attempt < attemptsLimit)
                {
                    continue;
                }

                return new RawInputEnumerationResult(false, true, attempt, itemsToInspect, 0, 0, [], lastError, lastDetail);
            }

            var hidCount = 0;
            var infoFailures = 0;
            var matches = new List<string>();
            var seenNormalizedMatches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < itemsToInspect; i++)
            {
                if (buffer[i].Type != RawInputHidType)
                {
                    continue;
                }

                hidCount++;
                var nameLen = getDeviceName(buffer[i].Handle, out var name, out var infoErr);
                if (nameLen == RawInputErrorReturn || string.IsNullOrWhiteSpace(name))
                {
                    infoFailures++;
                    lastError = infoErr;
                    lastDetail = $"GetRawInputDeviceInfoW failed for HID handle 0x{buffer[i].Handle:X} (len={nameLen}, Win32={infoErr}).";
                    continue;
                }

                var normalized = NormalizePath(name);
                if (normalizedPhysicalHidPaths.Contains(normalized) && seenNormalizedMatches.Add(normalized))
                {
                    matches.Add(name);
                }
            }

            var partial = infoFailures > 0;
            return new RawInputEnumerationResult(
                !partial,
                partial,
                attempt,
                itemsToInspect,
                hidCount,
                infoFailures,
                matches,
                lastError,
                partial ? lastDetail : null);
        }

        return new RawInputEnumerationResult(false, true, attemptsLimit, 0, 0, 0, [], lastError, lastDetail ?? "Bounded retry attempts exhausted.");
    }

    public static RawInputEnumerationResult EnumerateWindowsPhysicalMatches(ISet<string> normalizedPhysicalHidPaths)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new RawInputEnumerationResult(true, false, 1, 0, 0, 0, [], 0, null);
        }

        var structSize = (uint)Marshal.SizeOf<NativeRawInputDeviceList>();
        return EnumeratePhysicalMatches(
            normalizedPhysicalHidPaths,
            (RawInputDeviceEntry[]? list, ref uint count, out int win32Error) =>
            {
                NativeRawInputDeviceList[]? native = null;
                if (list is not null)
                {
                    native = new NativeRawInputDeviceList[list.Length];
                }

                var result = GetRawInputDeviceList(native, ref count, structSize);
                win32Error = result == RawInputErrorReturn ? Marshal.GetLastWin32Error() : 0;
                if (result != RawInputErrorReturn && native is not null && list is not null)
                {
                    var copyCount = (int)Math.Min(Math.Min(result, count), (uint)list.Length);
                    for (var i = 0; i < copyCount; i++)
                    {
                        list[i] = new RawInputDeviceEntry(native[i].Device, native[i].Type);
                    }
                }

                return result;
            },
            (IntPtr handle, out string? name, out int win32Error) =>
            {
                name = null;
                uint charLen = 0;
                var sizeRes = GetRawInputDeviceInfoW(handle, 0x20000007, IntPtr.Zero, ref charLen);
                if (sizeRes == RawInputErrorReturn || charLen == 0)
                {
                    win32Error = sizeRes == RawInputErrorReturn ? Marshal.GetLastWin32Error() : 0;
                    return RawInputErrorReturn;
                }

                var buf = Marshal.AllocHGlobal((int)(charLen * 2));
                try
                {
                    var copyLen = charLen;
                    var readRes = GetRawInputDeviceInfoW(handle, 0x20000007, buf, ref copyLen);
                    if (readRes == RawInputErrorReturn)
                    {
                        win32Error = Marshal.GetLastWin32Error();
                        return RawInputErrorReturn;
                    }

                    win32Error = 0;
                    name = Marshal.PtrToStringUni(buf);
                    return readRes;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            });
    }

    public static string NormalizePath(string path) =>
        path.Trim().Replace('\\', '#').ToUpperInvariant();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRawInputDeviceList
    {
        public IntPtr Device;
        public uint Type;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList([Out] NativeRawInputDeviceList[]? list, ref uint count, uint size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, IntPtr data, ref uint size);
}
