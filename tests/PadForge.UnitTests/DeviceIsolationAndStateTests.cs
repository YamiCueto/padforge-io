using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class DeviceIsolationAndStateTests
{
    private static readonly DeviceIdentity PhysicalPad1 = new(
        "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
        DeviceIdentityKeyKind.LocationPath,
        DeviceOrigin.Physical,
        @"USB\VID_045E&PID_028E\000000000001",
        "Pad 1");

    private static readonly DeviceIdentity PhysicalPad2 = new(
        "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
        DeviceIdentityKeyKind.LocationPath,
        DeviceOrigin.Physical,
        @"USB\VID_045E&PID_028E\5&230B0289&0&7",
        "Pad 2");

    private static readonly DeviceIdentity VirtualPad = new(
        string.Empty,
        DeviceIdentityKeyKind.None,
        DeviceOrigin.VirtualKnown,
        @"USB\VID_045E&PID_028E\01",
        "Virtual Pad");

    [Fact]
    public void OperationalStatusInfo_ReturnsExpectedSpanishCopyForEveryState()
    {
        Assert.Equal("VISTA PREVIA ACTIVA", OperationalStatusInfo.For(OperationalMode.Preview).Title);
        Assert.Equal("ENRUTAMIENTO EXPERIMENTAL", OperationalStatusInfo.For(OperationalMode.RoutingExperimental).Title);
        Assert.Equal("VERIFICANDO AISLAMIENTO", OperationalStatusInfo.For(OperationalMode.IsolationPending).Title);
        Assert.Equal("MODO JUEGO ACTIVO", OperationalStatusInfo.For(OperationalMode.GameModeActive).Title);
        Assert.Equal("PARADA DE EMERGENCIA", OperationalStatusInfo.For(OperationalMode.EmergencyStopped).Title);
        Assert.Equal("RECUPERACIÓN NECESARIA", OperationalStatusInfo.For(OperationalMode.RecoveryRequired).Title);
        Assert.Equal("MOTOR DETENIDO", OperationalStatusInfo.For(OperationalMode.Stopped).Title);
    }

    [Fact]
    public void SpanishText_FormatsNaturalSingularAndPluralForms()
    {
        Assert.Equal("0 mandos conectados", SpanishText.FormatConnectedControllers(0));
        Assert.Equal("1 mando conectado", SpanishText.FormatConnectedControllers(1));
        Assert.Equal("2 mandos conectados", SpanishText.FormatConnectedControllers(2));
        Assert.Equal("1 ruta", SpanishText.FormatRoutes(1));
        Assert.Equal("2 rutas", SpanishText.FormatRoutes(2));
        Assert.Equal("1 dispositivo", SpanishText.FormatDevices(1));
        Assert.Equal("2 dispositivos", SpanishText.FormatDevices(2));
        Assert.Equal("1 slot libre", SpanishText.FormatFreeSlots(1));
        Assert.Equal("2 slots libres", SpanishText.FormatFreeSlots(2));
        Assert.Equal("1 mando virtual", SpanishText.FormatVirtualControllers(1));
        Assert.Equal("2 mandos virtuales", SpanishText.FormatVirtualControllers(2));
    }

    [Fact]
    public async Task BeginSessionAsync_FailsGracefullyWhenHidHideIsMissing()
    {
        var adapter = new FakeHidHideAdapter { IsInstalled = false };
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var outcome = await service.BeginSessionAsync([PhysicalPad1], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.False(outcome.RequiresRecovery);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task BeginSessionAsync_RejectsVirtualAmbiguousAndInverseCloakMode()
    {
        var adapter = new FakeHidHideAdapter { IsInverseCloak = true };
        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var virtualAttempt = await service.BeginSessionAsync([VirtualPad], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);
        Assert.False(virtualAttempt.Succeeded);

        var ownedAttempt = await service.BeginSessionAsync([PhysicalPad1], @"C:\Apps\PadForge.Desktop.exe", [$"virtual:{PhysicalPad1.PersistentKey}"], CancellationToken.None);
        Assert.False(ownedAttempt.Succeeded);

        var inverseAttempt = await service.BeginSessionAsync([PhysicalPad1], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);
        Assert.False(inverseAttempt.Succeeded);
        Assert.Contains("inverso", inverseAttempt.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BeginAndEndSession_HidesExactPhysicalPathsPreservesPreexistingAndExternalChanges()
    {
        var preExistingApp = @"C:\Tools\ExistingApp.exe";
        var preExistingDev = @"HID\VID_9999&PID_0001\OLD";
        var externalAppAddedLater = @"C:\Tools\OtherTool.exe";

        var adapter = new FakeHidHideAdapter();
        adapter.AllowedApps.Add(preExistingApp);
        adapter.HiddenDevices.Add(preExistingDev);
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", PhysicalPad1.InstanceId, true, true, "Gamepad"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Ghost", @"HID\VID_045E&PID_028E&IG_02\7&2&0&0000", PhysicalPad1.InstanceId, false, false, "absent"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Virtual", @"HID\VID_045E&PID_028E&IG_05\3&1&0&0000", @"USB\VID_045E&PID_028E\01", true, true, "Gamepad"));
        adapter.GamingDevices.Add(new IsolationGamingDevice("Keyboard", @"HID\VID_0001&PID_0002\KBD", @"USB\VID_0001&PID_0002\1", true, true, "Keyboard"));

        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var start = await service.BeginSessionAsync([PhysicalPad1], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);
        Assert.True(start.Succeeded);
        Assert.True(adapter.IsCloakOn);
        Assert.Contains(@"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", adapter.HiddenDevices);
        Assert.Contains(PhysicalPad1.InstanceId, adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_045E&PID_028E&IG_02\7&2&0&0000", adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_045E&PID_028E&IG_05\3&1&0&0000", adapter.HiddenDevices);
        Assert.DoesNotContain(@"HID\VID_0001&PID_0002\KBD", adapter.HiddenDevices);
        Assert.NotNull(store.Current);

        adapter.AllowedApps.Add(externalAppAddedLater);

        var end = await service.EndSessionAsync(CancellationToken.None);
        Assert.True(end.Succeeded);
        Assert.False(adapter.IsCloakOn);
        Assert.Contains(preExistingApp, adapter.AllowedApps);
        Assert.Contains(preExistingDev, adapter.HiddenDevices);
        Assert.Contains(externalAppAddedLater, adapter.AllowedApps);
        Assert.DoesNotContain(@"C:\Apps\PadForge.Desktop.exe", adapter.AllowedApps);
        Assert.DoesNotContain(@"HID\VID_045E&PID_028E&IG_00\7&1&0&0000", adapter.HiddenDevices);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task BeginSessionAsync_RollsBackOnCliFailure()
    {
        var adapter = new FakeHidHideAdapter { FailSetCloak = true };
        adapter.GamingDevices.Add(new IsolationGamingDevice("Xbox 360", @"HID\VID_045E&PID_028E&IG_01\7&1&0&0000", PhysicalPad2.InstanceId, true, true, "Gamepad"));

        var store = new InMemoryRecoveryStore();
        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));

        var outcome = await service.BeginSessionAsync([PhysicalPad2], @"C:\Apps\PadForge.Desktop.exe", [], CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.False(outcome.RequiresRecovery);
        Assert.Empty(adapter.AllowedApps);
        Assert.Empty(adapter.HiddenDevices);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task RecoveryService_RestoresInterruptedSessionIdempotently()
    {
        var adapter = new FakeHidHideAdapter { IsCloakOn = true };
        adapter.AllowedApps.Add(@"C:\Apps\PadForge.Desktop.exe");
        adapter.HiddenDevices.Add(PhysicalPad1.InstanceId);

        var original = new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow);
        var record = new IsolationRecoveryRecord("s-1", DateTimeOffset.UtcNow, 1234, original, [@"C:\Apps\PadForge.Desktop.exe"], [PhysicalPad1.InstanceId], [], true, false);
        var store = new InMemoryRecoveryStore { Current = record };
        var recovery = new IsolationRecoveryService(adapter, store);

        var first = await recovery.RecoverPendingAsync(CancellationToken.None);
        var second = await recovery.RecoverPendingAsync(CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.False(adapter.IsCloakOn);
        Assert.Empty(adapter.AllowedApps);
        Assert.Empty(adapter.HiddenDevices);
        Assert.Null(store.Current);
    }

    private sealed class InMemoryRecoveryStore : IIsolationRecoveryStore
    {
        public string FilePath => "memory://recovery.json";

        public IsolationRecoveryRecord? Current { get; set; }

        public Task<IsolationRecoveryRecord?> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Current);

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
        public bool IsInstalled { get; set; } = true;

        public bool IsCloakOn { get; set; }

        public bool IsInverseCloak { get; set; }

        public bool FailSetCloak { get; set; }

        public List<string> AllowedApps { get; } = [];

        public List<string> HiddenDevices { get; } = [];

        public List<IsolationGamingDevice> GamingDevices { get; } = [];

        public IReadOnlyList<IsolationOperationLogEntry> RecentLogs => [];

        public HidHideInstallationInfo DetectInstallation() =>
            new(IsInstalled, "fake-cli", "fake-sys", "1.5.230", "1.4.181", true, true, IsInstalled ? "Running" : "NotInstalled", IsInstalled ? "OK" : "HidHide no está instalado.");

        public Task<IsolationStateSnapshot> GetStateAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new IsolationStateSnapshot(IsCloakOn, IsInverseCloak, AllowedApps.ToArray(), HiddenDevices.ToArray(), DateTimeOffset.UtcNow));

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
            if (FailSetCloak && enabled)
            {
                throw new InvalidOperationException("Simulated CLI cloak error");
            }

            IsCloakOn = enabled;
            return Task.CompletedTask;
        }
    }
}
