using System.Diagnostics;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;

namespace PadForge.UnitTests;

public sealed class HardeningSprint42Tests
{
    private static readonly DeviceIdentity Pad1 = new(
        "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
        DeviceIdentityKeyKind.LocationPath,
        DeviceOrigin.Physical,
        @"USB\VID_045E&PID_028E\000000000001",
        "Mando 1");

    private static readonly DeviceIdentity Pad2 = new(
        "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
        DeviceIdentityKeyKind.LocationPath,
        DeviceOrigin.Physical,
        @"USB\VID_045E&PID_028E\5&230B0289&0&7",
        "Mando 2");

    private static readonly DeviceDescriptor DescPad1 = new(
        @"USB\VID_045E&PID_028E\000000000001",
        @"USB\ROOT_HUB30\4&43afe80&0&0",
        "USB",
        "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
        "000000000001",
        "045E",
        "028E",
        "xusb22.inf",
        "Mando 1",
        0,
        "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}",
        [@"USB\ROOT_HUB30\4&43afe80&0&0"]);

    private static readonly DeviceDescriptor DescPad2 = new(
        @"USB\VID_045E&PID_028E\5&230B0289&0&7",
        @"USB\ROOT_HUB30\4&43afe80&0&0",
        "USB",
        "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
        string.Empty,
        "045E",
        "028E",
        "xusb22.inf",
        "Mando 2",
        1,
        "{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}",
        [@"USB\ROOT_HUB30\4&43afe80&0&0"]);

    [Fact]
    public async Task BeginSessionAsync_RejectsWhenTwoSelectedAndOnlyOneResolved()
    {
        var adapter = new FaultableHidHideAdapter();
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", Pad1.InstanceId, true, true, "Gamepad"));
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var outcome = await service.BeginSessionAsync([Pad1, Pad2], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Contains("incompleta", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(adapter.HiddenDevices);
        Assert.Empty(adapter.AllowedApps);
        Assert.False(adapter.IsCloakOn);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task BeginSessionAsync_RejectsDuplicateAndAmbiguousIdentities()
    {
        var adapter = new FaultableHidHideAdapter();
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", Pad1.InstanceId, true, true, "Gamepad"));
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var dup = await service.BeginSessionAsync([Pad1, Pad1], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);
        Assert.False(dup.Succeeded);
        Assert.Contains("duplicada", dup.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task BeginSessionAsync_RejectsSharedHidInstanceAcrossTwoIdentities()
    {
        var sharedDevice = new DeviceIdentity("loc:USB(8)", DeviceIdentityKeyKind.LocationPath, DeviceOrigin.Physical, @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", "Alias");
        var adapter = new FaultableHidHideAdapter();
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", Pad1.InstanceId, true, true, "Gamepad"));
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var outcome = await service.BeginSessionAsync([Pad1, sharedDevice], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Contains("ambigua", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(adapter.HiddenDevices);
    }

    [Fact]
    public async Task BeginSessionAsync_RollsBackCleanlyOnCancellationMidActivation()
    {
        using var cts = new CancellationTokenSource();
        var adapter = new FaultableHidHideAdapter { CancelOnHide = cts };
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", Pad1.InstanceId, true, true, "Gamepad"));
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var outcome = await service.BeginSessionAsync([Pad1], @"C:\Apps\PadForge.Desktop.exe", [], cts.Token);

        Assert.False(outcome.Succeeded);
        Assert.False(outcome.RequiresRecovery);
        Assert.Empty(adapter.AllowedApps);
        Assert.Empty(adapter.HiddenDevices);
        Assert.False(adapter.IsCloakOn);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task RecoveryService_KeepsRecoveryRecordWhenAppUnregisterFails()
    {
        var adapter = new FaultableHidHideAdapter { FailUnregister = true };
        adapter.AllowedApps.Add(@"C:\Apps\Existing.exe");
        adapter.AllowedApps.Add(@"C:\Apps\PadForge.Desktop.exe");
        adapter.HiddenDevices.Add(Pad1.InstanceId);

        var original = new IsolationStateSnapshot(false, false, [@"C:\Apps\Existing.exe"], [], DateTimeOffset.UtcNow);
        var record = new IsolationRecoveryRecord("r-fail", DateTimeOffset.UtcNow, 42, original, [@"C:\Apps\PadForge.Desktop.exe"], [Pad1.InstanceId], [], true, false);
        var store = new InMemoryRecoveryStore { Current = record };
        var recovery = new IsolationRecoveryService(adapter, store);

        var outcome = await recovery.RestoreRecordAsync(record, CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RequiresRecovery);
        Assert.NotNull(store.Current);
        Assert.Contains(@"C:\Apps\Existing.exe", adapter.AllowedApps);
        Assert.Contains(@"C:\Apps\PadForge.Desktop.exe", adapter.AllowedApps);
    }

    [Fact]
    public void OperationalMode_DistinguishesIsolationAppliedFromVerifiedGameMode()
    {
        var applied = OperationalStatusInfo.For(OperationalMode.IsolationApplied);
        var active = OperationalStatusInfo.For(OperationalMode.GameModeActive);

        Assert.Equal("AISLAMIENTO CONFIGURADO", applied.Title);
        Assert.Equal(OperationalTone.Warning, applied.Tone);
        Assert.Equal("MODO JUEGO ACTIVO", active.Title);
        Assert.Equal(OperationalTone.Success, active.Tone);
    }

    [Fact]
    public async Task RemappingCoordinator_PropagatesSecondVirtualCreationFailure()
    {
        var source = new StaticCaptureSource([
            new DeviceCaptureFrame(DescPad1, GamepadState.Neutral, true, Stopwatch.GetTimestamp()),
            new DeviceCaptureFrame(DescPad2, GamepadState.Neutral, true, Stopwatch.GetTimestamp())
        ]);
        var sink = new SecondCreateFailingSink();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ProcessOnceAsync(CancellationToken.None));
        Assert.Single(sink.Created);
    }

    [Fact]
    public async Task EndSessionAsync_IsIdempotentAcrossTwoConsecutiveCalls()
    {
        var adapter = new FaultableHidHideAdapter();
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", Pad1.InstanceId, true, true, "Gamepad"));
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var start = await service.BeginSessionAsync([Pad1], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);
        Assert.True(start.Succeeded);

        var first = await service.EndSessionAsync(CancellationToken.None);
        var second = await service.EndSessionAsync(CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.False(adapter.IsCloakOn);
        Assert.Null(store.Current);
    }

    private sealed class InMemoryRecoveryStore : IIsolationRecoveryStore
    {
        public string FilePath => "memory://recovery-42.json";

        public IsolationRecoveryRecord? Current { get; set; }

        public Task<IsolationRecoveryRecord?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

        public Task SaveAsync(IsolationRecoveryRecord record, CancellationToken cancellationToken)
        {
            Current = record;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(CancellationToken cancellationToken)
        {
            Current = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FaultableHidHideAdapter : IHidHideAdapter
    {
        public bool IsCloakOn { get; set; }

        public bool FailUnregister { get; set; }

        public CancellationTokenSource? CancelOnHide { get; set; }

        public List<string> AllowedApps { get; } = [];

        public List<string> HiddenDevices { get; } = [];

        public List<IsolationGamingDevice> GamingDevices { get; } = [];

        public IReadOnlyList<IsolationOperationLogEntry> RecentLogs => [];

        public HidHideInstallationInfo DetectInstallation() =>
            new(true, "cli", "sys", "1.5.230", "1.4.181", true, true, "Running", "OK");

        public Task<IsolationStateSnapshot> GetStateAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new IsolationStateSnapshot(IsCloakOn, false, AllowedApps.ToArray(), HiddenDevices.ToArray(), DateTimeOffset.UtcNow));

        public Task<IReadOnlyList<IsolationGamingDevice>> ListGamingDevicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IsolationGamingDevice>>(GamingDevices.ToArray());

        public Task RegisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!AllowedApps.Contains(executablePath, StringComparer.OrdinalIgnoreCase))
            {
                AllowedApps.Add(executablePath);
            }

            return Task.CompletedTask;
        }

        public Task UnregisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            if (FailUnregister)
            {
                throw new InvalidOperationException("Simulated unregister failure");
            }

            AllowedApps.RemoveAll(a => string.Equals(a, executablePath, StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }

        public Task HideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
            if (CancelOnHide is not null)
            {
                CancelOnHide.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!HiddenDevices.Contains(deviceInstancePath, StringComparer.OrdinalIgnoreCase))
            {
                HiddenDevices.Add(deviceInstancePath);
            }

            return Task.CompletedTask;
        }

        public Task UnhideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
            HiddenDevices.RemoveAll(d => string.Equals(d, deviceInstancePath, StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }

        public Task SetCloakingEnabledAsync(bool enabled, CancellationToken cancellationToken)
        {
            IsCloakOn = enabled;
            return Task.CompletedTask;
        }
    }

    private sealed class StaticCaptureSource(IReadOnlyList<DeviceCaptureFrame> frames) : IInputCaptureSource
    {
        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(frames);
    }

    private sealed class SecondCreateFailingSink : IVirtualGamepadSink
    {
        public List<string> Created { get; } = [];

        public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            if (Created.Contains(logicalDeviceId))
            {
                return Task.CompletedTask;
            }

            if (Created.Count >= 1)
            {
                throw new InvalidOperationException("Simulated second virtual creation fault");
            }

            Created.Add(logicalDeviceId);
            return Task.CompletedTask;
        }

        public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task NeutralizeAllAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
