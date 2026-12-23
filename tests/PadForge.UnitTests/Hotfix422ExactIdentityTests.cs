using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class Hotfix422ExactIdentityTests
{
    private static readonly DeviceIdentity RealPad1 = new(
        "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
        DeviceIdentityKeyKind.LocationPath,
        DeviceOrigin.Physical,
        @"USB\VID_045E&PID_028E\000000000001",
        "Mando 1",
        "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}");

    private static readonly DeviceIdentity RealPad2 = new(
        "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
        DeviceIdentityKeyKind.LocationPath,
        DeviceOrigin.Physical,
        @"USB\VID_045E&PID_028E\5&230B0289&0&7",
        "Mando 2",
        "{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}");

    private static readonly DeviceIdentity AuthenticVirtual = new(
        string.Empty,
        DeviceIdentityKeyKind.None,
        DeviceOrigin.VirtualKnown,
        @"USB\VID_045E&PID_028E\01",
        "Virtual Xbox 360");

    private static readonly DeviceIdentity AmbiguousPad = new(
        string.Empty,
        DeviceIdentityKeyKind.None,
        DeviceOrigin.Ambiguous,
        @"USB\VID_045E&PID_028E\UNKNOWN",
        "Ambiguous Pad");

    [Fact]
    public async Task SinglePhysicalPad_WithDerivedLogicalVirtualId_IsAllowedAndResolved()
    {
        var adapter = CreateRealLikeAdapter();
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));
        var derivedVirtualId = RemappingCoordinator.ToVirtualDeviceId(RealPad1.PersistentKey);

        var outcome = await service.BeginSessionAsync([RealPad1], @"C:\Apps\PadForge.Desktop.exe", [derivedVirtualId], CancellationToken.None);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Contains(@"HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000", adapter.HiddenDevices);
        Assert.Contains(RealPad1.InstanceId, adapter.HiddenDevices);
        Assert.DoesNotContain(RealPad2.InstanceId, adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_045E&PID_028E&IG_02\3&31639e2f&0&0000", adapter.HiddenDevices);
    }

    [Fact]
    public async Task TwoPhysicalPadsWithSameVidPid_AndDerivedLogicalVirtualIds_ResolveIndependently()
    {
        var adapter = CreateRealLikeAdapter();
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));
        string[] derivedVirtualIds =
        [
            RemappingCoordinator.ToVirtualDeviceId(RealPad1.PersistentKey),
            RemappingCoordinator.ToVirtualDeviceId(RealPad2.PersistentKey)
        ];

        var outcome = await service.BeginSessionAsync([RealPad1, RealPad2], @"C:\Apps\PadForge.Desktop.exe", derivedVirtualIds, CancellationToken.None);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Contains(@"HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000", adapter.HiddenDevices);
        Assert.Contains(RealPad1.InstanceId, adapter.HiddenDevices);
        Assert.Contains(@"HID\VID_045E&PID_028E&IG_01\7&1caf1a1&0&0000", adapter.HiddenDevices);
        Assert.Contains(RealPad2.InstanceId, adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_045E&PID_028E&IG_02\3&31639e2f&0&0000", adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_045E&PID_028E&IG_02\7&2a16c998&0&0000", adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_0001&PID_0002\KBD", adapter.HiddenDevices);
    }

    [Fact]
    public async Task AuthenticVirtualAndAmbiguousDevices_RemainStrictlyBlocked()
    {
        var adapter = CreateRealLikeAdapter();
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var virt = await service.BeginSessionAsync([AuthenticVirtual], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);
        var amb = await service.BeginSessionAsync([AmbiguousPad], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);

        Assert.False(virt.Succeeded);
        Assert.False(amb.Succeeded);
        Assert.Empty(adapter.HiddenDevices);
    }

    [Fact]
    public async Task ExactOwnedVirtualPnpInstanceId_IsBlockedAndExcludedFromTargets()
    {
        var adapter = CreateRealLikeAdapter();
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var directAttempt = await service.BeginSessionAsync(
            [RealPad1],
            @"C:\Apps\PadForge.Desktop.exe",
            [RealPad1.InstanceId],
            CancellationToken.None);

        Assert.False(directAttempt.Succeeded);
        Assert.Empty(adapter.HiddenDevices);
    }

    private static FakeHidHideAdapter CreateRealLikeAdapter()
    {
        var adapter = new FakeHidHideAdapter();
        adapter.GamingDevices.Add(new IsolationGamingDevice("Controller (XBOX 360 For Windows)", @"HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000", RealPad1.InstanceId, true, true, "Gamepad"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Controller (XBOX 360 For Windows)", @"HID\VID_045E&PID_028E&IG_02\7&2a16c998&0&0000", RealPad1.InstanceId, false, false, "absent"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Controller (XBOX 360 For Windows)", @"HID\VID_045E&PID_028E&IG_01\7&1caf1a1&0&0000", RealPad2.InstanceId, true, true, "Gamepad"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Controller (XBOX 360 For Windows)", @"HID\VID_045E&PID_028E&IG_02\3&31639e2f&0&0000", @"USB\VID_045E&PID_028E\01", true, true, "Gamepad"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Keyboard", @"HID\VID_0001&PID_0002\KBD", @"USB\VID_0001&PID_0002\1", true, true, "Keyboard"));
        return adapter;
    }

    private sealed class InMemoryRecoveryStore : IIsolationRecoveryStore
    {
        public string FilePath => "memory://recovery-422.json";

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

    private sealed class FakeHidHideAdapter : IHidHideAdapter
    {
        public bool IsCloakOn { get; set; }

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
            if (!AllowedApps.Contains(executablePath, StringComparer.OrdinalIgnoreCase))
            {
                AllowedApps.Add(executablePath);
            }

            return Task.CompletedTask;
        }

        public Task UnregisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            AllowedApps.RemoveAll(a => string.Equals(a, executablePath, StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }

        public Task HideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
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
}
