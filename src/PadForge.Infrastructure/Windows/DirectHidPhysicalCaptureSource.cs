using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public sealed class DirectHidPhysicalCaptureSource : IInputCaptureSource, IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int HidpStatusSuccess = 0x00110000;
    private const ushort UsagePageGenericDesktop = 0x01;
    private const ushort UsagePageButton = 0x09;
    private const ushort UsageX = 0x30;
    private const ushort UsageY = 0x31;
    private const ushort UsageZ = 0x32;
    private const ushort UsageRx = 0x33;
    private const ushort UsageRy = 0x34;
    private const ushort UsageHat = 0x39;
    private const int ErrorIoPending = 997;

    private readonly Win32PnPDeviceEnumerator _enumerator;
    private readonly IDeviceIdentityResolver _identityResolver;
    private readonly ConcurrentDictionary<string, DeviceSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _rescanGate = new();
    private long _lastRescanTimestamp;
    private int _reconnectCount;
    private int _disconnectCount;
    private List<DeviceDescriptor> _rejectedDescriptors = [];
    private bool _disposed;

    public DirectHidPhysicalCaptureSource(
        Win32PnPDeviceEnumerator enumerator,
        IDeviceIdentityResolver identityResolver)
    {
        _enumerator = enumerator;
        _identityResolver = identityResolver;
    }

    public int DisconnectCount => Volatile.Read(ref _disconnectCount);

    public int ReconnectCount => Volatile.Read(ref _reconnectCount);

    public CaptureTimingMetrics GetAggregateMetrics()
    {
        var first = _sessions.Values.FirstOrDefault();
        return first is not null ? first.GetMetrics() : CaptureTimingMetrics.Empty;
    }

    public CaptureTimingMetrics GetDeviceMetrics(string instanceId) =>
        _sessions.TryGetValue(instanceId, out var session) ? session.GetMetrics() : CaptureTimingMetrics.Empty;

    public IReadOnlyList<DeviceDescriptor> GetLastRejectedDescriptors()
    {
        lock (_rescanGate)
        {
            return _rejectedDescriptors;
        }
    }

    public void RequestRescan()
    {
        Interlocked.Exchange(ref _lastRescanTimestamp, 0);
    }

    public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        MaybeRescanDevices();

        var now = Stopwatch.GetTimestamp();
        var frames = new List<DeviceCaptureFrame>(_sessions.Count + 2);

        foreach (var pair in _sessions)
        {
            var session = pair.Value;
            frames.Add(new DeviceCaptureFrame(
                session.Descriptor,
                session.CurrentState,
                session.IsConnected,
                session.LastTimestamp > 0 ? session.LastTimestamp : now));
        }

        IReadOnlyList<DeviceDescriptor> rejected;
        lock (_rescanGate)
        {
            rejected = _rejectedDescriptors;
        }

        for (var i = 0; i < rejected.Count; i++)
        {
            frames.Add(new DeviceCaptureFrame(rejected[i], GamepadState.Neutral, false, now));
        }

        return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>(frames);
    }

    private void MaybeRescanDevices()
    {
        var now = Stopwatch.GetTimestamp();
        var last = Interlocked.Read(ref _lastRescanTimestamp);
        if (last != 0 && (now - last) * 1000.0 / Stopwatch.Frequency < 1000.0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastRescanTimestamp, now, last) != last)
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var descriptors = _enumerator.EnumerateHidGamepads();
        var presentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rejected = new List<DeviceDescriptor>();

        foreach (var descriptor in descriptors)
        {
            var identity = _identityResolver.Resolve(descriptor);
            if (!identity.IsEligibleForCapture)
            {
                rejected.Add(descriptor);
                continue;
            }

            presentIds.Add(descriptor.InstanceId);

            if (_sessions.TryGetValue(descriptor.InstanceId, out var existing))
            {
                if (!existing.IsConnected)
                {
                    existing.Dispose();
                    if (_sessions.TryRemove(descriptor.InstanceId, out _))
                    {
                        var reopened = TryOpenSession(descriptor);
                        if (reopened is not null)
                        {
                            _sessions[descriptor.InstanceId] = reopened;
                            Interlocked.Increment(ref _reconnectCount);
                        }
                    }
                }
                continue;
            }

            var session = TryOpenSession(descriptor);
            if (session is not null)
            {
                _sessions[descriptor.InstanceId] = session;
            }
        }

        foreach (var pair in _sessions)
        {
            if (!presentIds.Contains(pair.Key) && pair.Value.IsConnected)
            {
                pair.Value.MarkDisconnected();
                Interlocked.Increment(ref _disconnectCount);
            }
        }

        lock (_rescanGate)
        {
            _rejectedDescriptors = rejected;
        }
    }

    private DeviceSession? TryOpenSession(DeviceDescriptor descriptor)
    {
        if (string.IsNullOrWhiteSpace(descriptor.DevicePath))
        {
            return null;
        }

        var handle = CreateFileW(
            descriptor.DevicePath,
            GenericRead,
            FileShareReadWrite,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOverlapped,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        if (!HidD_GetPreparsedData(handle, out var preparsed) || preparsed == IntPtr.Zero)
        {
            handle.Dispose();
            return null;
        }

        if (HidP_GetCaps(preparsed, out var caps) != HidpStatusSuccess || caps.InputReportByteLength == 0)
        {
            HidD_FreePreparsedData(preparsed);
            handle.Dispose();
            return null;
        }

        var session = new DeviceSession(descriptor, handle, preparsed, caps.InputReportByteLength, () =>
        {
            Interlocked.Increment(ref _disconnectCount);
        });
        session.Start();
        return session;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var pair in _sessions)
        {
            pair.Value.Dispose();
        }

        _sessions.Clear();
    }

    private sealed class DeviceSession : IDisposable
    {
        private readonly SafeFileHandle _handle;
        private readonly IntPtr _preparsed;
        private readonly int _reportLength;
        private readonly CaptureMetricsTracker _deviceMetrics = new();
        private readonly Action _onDisconnect;
        private readonly CancellationTokenSource _cts = new();
        private readonly ManualResetEventSlim _readEvent = new(false);
        private Thread? _readerThread;
        private int _connected = 1;
        private long _lastTimestamp;
        private GamepadState _currentState = GamepadState.Neutral;
        private readonly object _stateGate = new();
        private bool _disposed;

        public DeviceSession(
            DeviceDescriptor descriptor,
            SafeFileHandle handle,
            IntPtr preparsed,
            int reportLength,
            Action onDisconnect)
        {
            Descriptor = descriptor;
            _handle = handle;
            _preparsed = preparsed;
            _reportLength = reportLength;
            _onDisconnect = onDisconnect;
        }

        public DeviceDescriptor Descriptor { get; }

        public bool IsConnected => Volatile.Read(ref _connected) == 1;

        public long LastTimestamp => Interlocked.Read(ref _lastTimestamp);

        public CaptureTimingMetrics GetMetrics() => _deviceMetrics.GetSnapshot();

        public GamepadState CurrentState
        {
            get
            {
                lock (_stateGate)
                {
                    return _currentState;
                }
            }
        }

        public void Start()
        {
            _readerThread = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = $"PadForge-HID-{Descriptor.VendorId}:{Descriptor.ProductId}"
            };
            _readerThread.Start();
        }

        public void MarkDisconnected()
        {
            if (Interlocked.Exchange(ref _connected, 0) == 1)
            {
                lock (_stateGate)
                {
                    _currentState = GamepadState.Neutral;
                }

                _onDisconnect();
            }

            _cts.Cancel();
        }

        private void ReadLoop()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var buffer = new byte[_reportLength];
            var bufferPin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            var bufferPtr = bufferPin.AddrOfPinnedObject();
            var usages = new ushort[32];
            var overlapped = new NativeOverlapped
            {
                EventHandle = _readEvent.WaitHandle.SafeWaitHandle.DangerousGetHandle()
            };

            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    _readEvent.Reset();
                    var ok = ReadFile(_handle, bufferPtr, (uint)buffer.Length, out var bytesRead, ref overlapped);
                    if (!ok)
                    {
                        var err = Marshal.GetLastWin32Error();
                        if (err == ErrorIoPending)
                        {
                            try
                            {
                                if (!_readEvent.Wait(250, _cts.Token))
                                {
                                    CancelIoEx(_handle, ref overlapped);
                                    GetOverlappedResult(_handle, ref overlapped, out _, true);
                                    continue;
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                CancelIoEx(_handle, ref overlapped);
                                GetOverlappedResult(_handle, ref overlapped, out _, true);
                                break;
                            }

                            if (!GetOverlappedResult(_handle, ref overlapped, out bytesRead, false))
                            {
                                MarkDisconnected();
                                break;
                            }
                        }
                        else
                        {
                            MarkDisconnected();
                            break;
                        }
                    }

                    if (bytesRead == 0)
                    {
                        continue;
                    }

                    var ts = Stopwatch.GetTimestamp();
                    var state = ParseReport(buffer, bytesRead, usages);

                    lock (_stateGate)
                    {
                        _currentState = state;
                    }

                    Interlocked.Exchange(ref _lastTimestamp, ts);
                    _deviceMetrics.RecordSample(ts);
                }
            }
            finally
            {
                if (bufferPin.IsAllocated)
                {
                    bufferPin.Free();
                }
            }
        }

        private GamepadState ParseReport(byte[] report, uint length, ushort[] usages)
        {
            var usageCount = (uint)usages.Length;
            var btnStatus = HidP_GetUsages(
                0,
                UsagePageButton,
                0,
                usages,
                ref usageCount,
                _preparsed,
                report,
                length);

            var validUsages = btnStatus == HidpStatusSuccess
                ? usages.AsSpan(0, (int)Math.Min(usageCount, (uint)usages.Length))
                : ReadOnlySpan<ushort>.Empty;

            var hat = TryReadValue(UsageHat, report, length, out var hatVal) ? (int)hatVal : 0;
            var lx = TryReadValue(UsageX, report, length, out var lxVal) ? DirectHidReportDecoder.DecodeSignedAxis(lxVal, false) : (short)0;
            var ly = TryReadValue(UsageY, report, length, out var lyVal) ? DirectHidReportDecoder.DecodeSignedAxis(lyVal, true) : (short)0;
            var rx = TryReadValue(UsageRx, report, length, out var rxVal) ? DirectHidReportDecoder.DecodeSignedAxis(rxVal, false) : (short)0;
            var ry = TryReadValue(UsageRy, report, length, out var ryVal) ? DirectHidReportDecoder.DecodeSignedAxis(ryVal, true) : (short)0;
            var triggers = TryReadValue(UsageZ, report, length, out var zVal)
                ? DirectHidReportDecoder.DecodeCombinedZTrigger(zVal)
                : TriggerState.Neutral;

            var buttons = DirectHidReportDecoder.MapButtons(validUsages, hat);
            return new GamepadState(buttons, triggers, new ThumbstickState(lx, ly, rx, ry));
        }

        private bool TryReadValue(ushort usage, byte[] report, uint length, out uint value) =>
            HidP_GetUsageValue(0, UsagePageGenericDesktop, 0, usage, out value, _preparsed, report, length) == HidpStatusSuccess;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cts.Cancel();
            _readerThread?.Join(500);
            HidD_FreePreparsedData(_preparsed);
            _handle.Dispose();
            _readEvent.Dispose();
            _cts.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(
        SafeFileHandle fileHandle,
        IntPtr buffer,
        uint numberOfBytesToRead,
        out uint numberOfBytesRead,
        ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(
        SafeFileHandle fileHandle,
        ref NativeOverlapped overlapped,
        out uint numberOfBytesTransferred,
        [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle fileHandle, ref NativeOverlapped overlapped);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidpCaps capabilities);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(
        int reportType,
        ushort usagePage,
        ushort linkCollection,
        [Out] ushort[] usageList,
        ref uint usageLength,
        IntPtr preparsedData,
        [In] byte[] report,
        uint reportLength);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(
        int reportType,
        ushort usagePage,
        ushort linkCollection,
        ushort usage,
        out uint usageValue,
        IntPtr preparsedData,
        [In] byte[] report,
        uint reportLength);
}
