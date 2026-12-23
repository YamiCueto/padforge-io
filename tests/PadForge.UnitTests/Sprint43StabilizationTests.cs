using System.IO.Compression;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Logging;
using PadForge.Infrastructure.Persistence;

namespace PadForge.UnitTests;

public sealed class Sprint43StabilizationTests
{
    [Fact]
    public async Task SingleInstanceLease_RejectsSecondConcurrentInstance_AndAllowsReacquireAfterDispose()
    {
        var prefix = $"Local\\PADFORGE-TEST-{Guid.NewGuid():N}";
        using (var first = SingleInstanceLease.TryAcquire(prefix))
        {
            Assert.True(first.IsPrimaryInstance);

            var secondAcquired = await Task.Run(() =>
            {
                using var second = SingleInstanceLease.TryAcquire(prefix);
                return second.IsPrimaryInstance;
            });
            Assert.False(secondAcquired);
        }

        using var third = SingleInstanceLease.TryAcquire(prefix);
        Assert.True(third.IsPrimaryInstance);
    }

    [Fact]
    public async Task RestoreRecord_ZeroOwnedMutations_CallsGetStateOnlyOnce_AndPreservesPreexistingCloak()
    {
        var preState = new IsolationStateSnapshot(
            true,
            false,
            ["C:\\PadForge\\PadForge.Desktop.exe"],
            ["HID\\VID_045E&PID_028E&IG_00\\7&350bb584&0&0000"],
            DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(preState, []);
        var store = new InMemoryRecoveryStore();
        var record = new IsolationRecoveryRecord(
            "zero-mut",
            DateTimeOffset.UtcNow,
            100,
            preState,
            [],
            [],
            [],
            false,
            false);
        await store.SaveAsync(record, CancellationToken.None);

        var recovery = new IsolationRecoveryService(adapter, store);
        var outcome = await recovery.RestoreRecordAsync(record, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(1, adapter.GetStateCalls);
        Assert.Equal(0, adapter.MutateCalls);
        Assert.True(adapter.State.IsCloakingEnabled);
        Assert.Null(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RestoreRecord_WhenAlreadyRestored_IsIdempotent_AndSkipsRedundantVerification()
    {
        var original = new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(original, []);
        var store = new InMemoryRecoveryStore();
        var record = new IsolationRecoveryRecord(
            "idem-1",
            DateTimeOffset.UtcNow,
            100,
            original,
            ["C:\\PadForge\\PadForge.Desktop.exe"],
            ["HID\\DEV1"],
            [],
            true,
            false);
        await store.SaveAsync(record, CancellationToken.None);

        var recovery = new IsolationRecoveryService(adapter, store);
        var outcome = await recovery.RestoreRecordAsync(record, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(1, adapter.GetStateCalls);
        Assert.Equal(0, adapter.MutateCalls);
        Assert.Null(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RestoreRecord_WhenCliThrowsOrCanceled_RetainsRecoveryRecord()
    {
        var original = new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow);
        var current = new IsolationStateSnapshot(true, false, ["C:\\PadForge\\PadForge.Desktop.exe"], ["HID\\DEV1"], DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(current, [], throwOnGetState: true);
        var store = new InMemoryRecoveryStore();
        var record = new IsolationRecoveryRecord(
            "fail-1",
            DateTimeOffset.UtcNow,
            100,
            original,
            ["C:\\PadForge\\PadForge.Desktop.exe"],
            ["HID\\DEV1"],
            [],
            true,
            false);
        await store.SaveAsync(record, CancellationToken.None);

        var recovery = new IsolationRecoveryService(adapter, store);
        var outcome = await recovery.RestoreRecordAsync(record, CancellationToken.None);
        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RequiresRecovery);
        Assert.NotNull(await store.LoadAsync(CancellationToken.None));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var canceledAdapter = new CountingFakeHidHideAdapter(current, [], honorCancellation: true);
        var canceledRecovery = new IsolationRecoveryService(canceledAdapter, store);
        var canceledOutcome = await canceledRecovery.RestoreRecordAsync(record, cts.Token);
        Assert.False(canceledOutcome.Succeeded);
        Assert.True(canceledOutcome.RequiresRecovery);
        Assert.NotNull(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetPendingRecord_LogsRecoveryPendingEvent()
    {
        var tempDir = CreateTempDir();
        try
        {
            using var logger = new JsonlFileLogger(tempDir, new LoggingOptions(MinimumLevel: StructuredLogLevel.Information), "rec-log");
            var store = new InMemoryRecoveryStore();
            var record = new IsolationRecoveryRecord(
                "sess-pending",
                DateTimeOffset.UtcNow,
                42,
                new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow),
                [],
                ["HID\\DEV1"],
                [],
                true,
                false);
            await store.SaveAsync(record, CancellationToken.None);

            var adapter = new CountingFakeHidHideAdapter(record.OriginalState, []);
            var recovery = new IsolationRecoveryService(adapter, store, logger);
            var loaded = await recovery.GetPendingRecordAsync(CancellationToken.None);
            await logger.FlushAsync();

            Assert.NotNull(loaded);
            var text = await ReadSharedTextAsync(logger.CurrentFilePath);
            Assert.Contains("RecoveryPending", text);
            Assert.Contains("sess-pending", text);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task OrphanDiagnosis_And_ExplicitRestoreBaseline_PreservesForeignAppsAndClearsRecord()
    {
        var state = new IsolationStateSnapshot(
            true,
            false,
            ["C:\\Program Files\\Foreign\\app.exe", "C:\\Program Files\\Nefarius Software Solutions\\HidHide\\x64\\HidHideCLI.exe"],
            ["HID\\VID_045E&PID_028E&IG_00\\7&350bb584&0&0000"],
            DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(state, []);
        var store = new InMemoryRecoveryStore();
        var stale = new IsolationRecoveryRecord("stale-1", DateTimeOffset.UtcNow, 1, state, [], [], [], false, false);
        await store.SaveAsync(stale, CancellationToken.None);

        var recovery = new IsolationRecoveryService(adapter, store);
        var service = new DeviceIsolationService(adapter, store, recovery);

        var diagnosis = await service.DiagnoseOrphanStateAsync("C:\\PadForge\\PadForge.Desktop.exe", CancellationToken.None);
        Assert.True(diagnosis.HasPreexistingOrOrphanCloak);
        Assert.True(diagnosis.HasPendingRecoveryRecord);
        Assert.Single(diagnosis.ForeignApplications);
        Assert.True(adapter.State.IsCloakingEnabled);

        var blockedWithoutAuth = await service.ExplicitRestoreBaselineAsync(diagnosis.HiddenDeviceInstancePaths, disableCloak: true, CancellationToken.None, allowForeignReset: false);
        Assert.False(blockedWithoutAuth.Succeeded);
        Assert.True(adapter.State.IsCloakingEnabled);
        Assert.NotNull(await store.LoadAsync(CancellationToken.None));

        var restored = await service.ExplicitRestoreBaselineAsync(diagnosis.HiddenDeviceInstancePaths, disableCloak: true, CancellationToken.None, allowForeignReset: true);
        Assert.True(restored.Succeeded);
        Assert.False(adapter.State.IsCloakingEnabled);
        Assert.Empty(adapter.State.HiddenDeviceInstancePaths);
        Assert.Contains("C:\\Program Files\\Foreign\\app.exe", adapter.State.AllowedApplications);
        Assert.Null(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ExplicitRestoreBaseline_WhenVerificationThrows_RetainsRecoveryRecord()
    {
        var state = new IsolationStateSnapshot(true, false, [], ["HID\\DEV1"], DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(state, [], throwOnNthGetState: 2);
        var store = new InMemoryRecoveryStore();
        var pending = new IsolationRecoveryRecord("p-fail", DateTimeOffset.UtcNow, 1, state, [], [], [], false, false);
        await store.SaveAsync(pending, CancellationToken.None);

        var recovery = new IsolationRecoveryService(adapter, store);
        var service = new DeviceIsolationService(adapter, store, recovery);

        var outcome = await service.ExplicitRestoreBaselineAsync(["HID\\DEV1"], disableCloak: true, CancellationToken.None, allowForeignReset: true);
        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RequiresRecovery);
        Assert.NotNull(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ExplicitRestoreBaseline_PartialRestoreWithStaleDeviceList_RetainsRecord()
    {
        var original = new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow);
        var live = new IsolationStateSnapshot(true, false, ["C:\\PadForge\\PadForge.Desktop.exe"], ["HID\\DEV1", "HID\\DEV2"], DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(live, []);
        var store = new InMemoryRecoveryStore();
        var pending = new IsolationRecoveryRecord(
            "partial-1",
            DateTimeOffset.UtcNow,
            1,
            original,
            ["C:\\PadForge\\PadForge.Desktop.exe"],
            ["HID\\DEV1", "HID\\DEV2"],
            [],
            true,
            false);
        await store.SaveAsync(pending, CancellationToken.None);

        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));
        var outcome = await service.ExplicitRestoreBaselineAsync(["HID\\DEV1"], disableCloak: true, CancellationToken.None, allowForeignReset: false);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RequiresRecovery);
        Assert.Contains("DEV2", outcome.Message);
        Assert.NotNull(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ExplicitRestoreBaseline_WhenOwnedCloakUnrestored_RetainsRecord()
    {
        var original = new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow);
        var live = new IsolationStateSnapshot(true, false, [], ["HID\\DEV1"], DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(live, []);
        var store = new InMemoryRecoveryStore();
        var pending = new IsolationRecoveryRecord(
            "cloak-left-on",
            DateTimeOffset.UtcNow,
            1,
            original,
            [],
            ["HID\\DEV1"],
            [],
            true,
            false);
        await store.SaveAsync(pending, CancellationToken.None);

        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));
        var outcome = await service.ExplicitRestoreBaselineAsync(["HID\\DEV1"], disableCloak: false, CancellationToken.None, allowForeignReset: false);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.RequiresRecovery);
        Assert.NotNull(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task DiagnosticExport_IncludesMetadataAndAnonymizesIdentities()
    {
        var tempDir = CreateTempDir();
        var zipPath = Path.Combine(Path.GetTempPath(), $"padforge-s43-{Guid.NewGuid():N}.zip");
        try
        {
            using var logger = new JsonlFileLogger(tempDir, new LoggingOptions(MinimumLevel: StructuredLogLevel.Trace, RemapTraceEnabled: true), "exp-43");
            logger.Log(
                StructuredLogLevel.Trace,
                "RemapTrace",
                "InputTransformed",
                "IN=[X] -> OUT=[Y] USB\\VID_045E&PID_028E\\000000000001 C:\\Users\\SecretUser\\AppData\\Local",
                durationMs: 0.08,
                physicalIdentity: "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                virtualIdentity: "virtual:loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                profileId: "data-frog-s80-efootball",
                result: "OK",
                detailsJson: "{\"HiddenDeviceInstancePaths\":[\"HID\\\\VID_045E&PID_028E&IG_00\\\\7&350bb584&0&0000\"],\"AllowedApplications\":[\"C:\\\\Users\\\\SecretUser\\\\PadForge.Desktop.exe\"]}");
            await logger.FlushAsync();
            await File.WriteAllTextAsync(Path.Combine(tempDir, "corrupt-prev.jsonl"), "{CORRUPT_RAW_SECRET_USB\\VID_045E&PID_028E\\9999\n");

            var ctx = new DiagnosticExportContext(
                "0.4.3.1",
                "10.0.15",
                "Microsoft Windows NT 10.0.26300.0",
                "Preview",
                "HidHide C:\\Users\\SecretUser\\HidHideCLI.exe",
                ["data-frog-s80-efootball"],
                "p95=0.12 ms",
                AnonymizeIdentities: true);

            await logger.ExportDiagnosticBundleAsync(zipPath, ctx);
            using var zip = ZipFile.OpenRead(zipPath);

            var summaryEntry = zip.GetEntry("summary.json");
            Assert.NotNull(summaryEntry);
            using var summaryDoc = JsonDocument.Parse(new StreamReader(summaryEntry.Open()).ReadToEnd());
            Assert.Equal("0.4.3.1", summaryDoc.RootElement.GetProperty("appVersion").GetString());
            Assert.Equal("Preview", summaryDoc.RootElement.GetProperty("operationalMode").GetString());
            Assert.True(summaryDoc.RootElement.GetProperty("anonymizedIdentities").GetBoolean());
            Assert.True(summaryDoc.RootElement.TryGetProperty("pseudonymizationNote", out _));
            Assert.DoesNotContain("SecretUser", summaryDoc.RootElement.GetProperty("hidHideSummary").GetString() ?? string.Empty);
            Assert.Equal("p95=0.12 ms", summaryDoc.RootElement.GetProperty("engineMetricsSummary").GetString());

            var scrubbed = string.Join("\n", zip.Entries
                .Where(e => e.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                .Select(e => new StreamReader(e.Open()).ReadToEnd()));
            Assert.DoesNotContain("PCIROOT(80)", scrubbed);
            Assert.DoesNotContain("000000000001", scrubbed);
            Assert.DoesNotContain("350bb584", scrubbed);
            Assert.DoesNotContain("SecretUser", scrubbed);
            Assert.DoesNotContain("CORRUPT_RAW_SECRET", scrubbed);
            Assert.Contains("AnonymizationRedacted", scrubbed);
            Assert.Contains("anon-", scrubbed);
            Assert.Contains("virtual:anon-", scrubbed);
            Assert.Contains("data-frog-s80-efootball", scrubbed);
        }
        finally
        {
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task DeviceIsolationService_ConcurrentOrDuplicateBeginSession_PreservesOriginalRecordAndRestoresExactInitialState()
    {
        var initialState = new IsolationStateSnapshot(false, false, ["C:\\Other\\tool.exe"], [], DateTimeOffset.UtcNow);
        var adapter = new CountingFakeHidHideAdapter(
            initialState,
            [
                new IsolationGamingDevice("Pad 1", "HID\\VID_045E&PID_028E&IG_00\\7&1", "USB\\VID_045E&PID_028E\\0001", true, true, "Gamepad")
            ]);
        var store = new InMemoryRecoveryStore();
        var recovery = new IsolationRecoveryService(adapter, store);
        var service = new DeviceIsolationService(adapter, store, recovery);
        var id = new DeviceIdentity("loc:USB(2)", DeviceIdentityKeyKind.LocationPath, DeviceOrigin.Physical, "USB\\VID_045E&PID_028E\\0001", "Mando 1", "cid-1");

        var t1 = service.BeginSessionAsync([id], "C:\\PadForge\\PadForge.Desktop.exe", [RemappingCoordinator.ToVirtualDeviceId(id.PersistentKey)], CancellationToken.None);
        var t2 = service.BeginSessionAsync([id], "C:\\PadForge\\PadForge.Desktop.exe", [RemappingCoordinator.ToVirtualDeviceId(id.PersistentKey)], CancellationToken.None);
        var results = await Task.WhenAll(t1, t2);

        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => !r.Succeeded);
        var saved = await store.LoadAsync(CancellationToken.None);
        Assert.NotNull(saved);
        Assert.Equal(service.ActiveRecord!.SessionId, saved.SessionId);
        Assert.Equal(initialState.IsCloakingEnabled, saved.OriginalState.IsCloakingEnabled);

        var ended = await service.EndSessionAsync(CancellationToken.None);
        Assert.True(ended.Succeeded);
        Assert.False(adapter.State.IsCloakingEnabled);
        Assert.Empty(adapter.State.HiddenDeviceInstancePaths);
        Assert.Single(adapter.State.AllowedApplications);
        Assert.Contains("C:\\Other\\tool.exe", adapter.State.AllowedApplications);
        Assert.Null(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task DeviceIsolationService_BeginSession_WhenPendingRecoveryExists_RejectsWithoutOverwriting()
    {
        var adapter = new CountingFakeHidHideAdapter(
            new IsolationStateSnapshot(true, false, [], [], DateTimeOffset.UtcNow),
            [new IsolationGamingDevice("Pad 1", "HID\\VID_045E&PID_028E&IG_00\\7&1", "USB\\VID_045E&PID_028E\\0001", true, true, "Gamepad")]);
        var store = new InMemoryRecoveryStore();
        var pending = new IsolationRecoveryRecord(
            "orig-session-id",
            DateTimeOffset.UtcNow,
            999,
            new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow),
            ["C:\\PadForge\\PadForge.Desktop.exe"],
            ["HID\\VID_045E&PID_028E&IG_00\\7&1"],
            [],
            true,
            false);
        await store.SaveAsync(pending, CancellationToken.None);

        var service = new DeviceIsolationService(adapter, store, new IsolationRecoveryService(adapter, store));
        var id = new DeviceIdentity("loc:USB(2)", DeviceIdentityKeyKind.LocationPath, DeviceOrigin.Physical, "USB\\VID_045E&PID_028E\\0001", "Mando 1", "cid-1");

        var result = await service.BeginSessionAsync([id], "C:\\PadForge\\PadForge.Desktop.exe", [RemappingCoordinator.ToVirtualDeviceId(id.PersistentKey)], CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.True(result.RequiresRecovery);
        Assert.Equal("orig-session-id", (await store.LoadAsync(CancellationToken.None))!.SessionId);
    }

    [Fact]
    public void DistributionPaths_PublishedLayout_UsesLocalAppDataAndPreservesUserEdits()
    {
        var installDir = CreateTempDir();
        var localAppData = CreateTempDir();
        try
        {
            var seedDir = Path.Combine(installDir, "seed-profiles");
            Directory.CreateDirectory(seedDir);
            File.WriteAllText(Path.Combine(seedDir, "default.json"), "{\"name\":\"Seed\"}");
            File.WriteAllText(Path.Combine(seedDir, "extra.json"), "{\"name\":\"Extra\"}");

            var probePath = Path.Combine(installDir, "tools", "PadForge.IsolationProbe", "PadForge.IsolationProbe.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(probePath)!);
            File.WriteAllText(probePath, "fake");

            var mutable = DistributionPaths.ResolveMutableProfilesDirectory(installDir, localAppData);
            Assert.StartsWith(localAppData, mutable, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(Path.Combine(mutable, "default.json")));

            File.WriteAllText(Path.Combine(mutable, "default.json"), "{\"name\":\"UserCustom\"}");
            _ = DistributionPaths.ResolveMutableProfilesDirectory(installDir, localAppData);
            Assert.Contains("UserCustom", File.ReadAllText(Path.Combine(mutable, "default.json")));

            Assert.Equal(probePath, DistributionPaths.ResolveIsolationProbePath(installDir));
        }
        finally
        {
            TryDeleteDir(installDir);
            TryDeleteDir(localAppData);
        }
    }

    [Fact]
    public async Task SingleInstanceLease_ActivationTask_CompletesCleanlyOnCancelAndDispose()
    {
        var prefix = $"Local\\PADFORGE-ACT-{Guid.NewGuid():N}";
        using var cts = new CancellationTokenSource();
        var lease = SingleInstanceLease.TryAcquire(prefix);
        Assert.True(lease.IsPrimaryInstance);

        var task = lease.WaitForActivationAsync(() => { }, cts.Token);
        cts.Cancel();
        await task;
        lease.Dispose();
        Assert.True(lease.IsActivationTaskCompleted);
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"padforge-s43-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task<string> ReadSharedTextAsync(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs);
        return await reader.ReadToEndAsync();
    }

    private static void TryDeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class InMemoryRecoveryStore : IIsolationRecoveryStore
    {
        private IsolationRecoveryRecord? _record;

        public string FilePath => "in-memory://isolation-recovery.json";

        public Task<IsolationRecoveryRecord?> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_record);

        public Task SaveAsync(IsolationRecoveryRecord record, CancellationToken cancellationToken)
        {
            _record = record;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(CancellationToken cancellationToken)
        {
            _record = null;
            return Task.CompletedTask;
        }
    }

    private sealed class CountingFakeHidHideAdapter(
        IsolationStateSnapshot initialState,
        IReadOnlyList<IsolationGamingDevice> devices,
        bool throwOnGetState = false,
        bool honorCancellation = false,
        int throwOnNthGetState = 0) : IHidHideAdapter
    {
        private bool _cloak = initialState.IsCloakingEnabled;
        private readonly bool _inv = initialState.IsInverseCloakEnabled;
        private readonly HashSet<string> _apps = new(initialState.AllowedApplications, StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _hidden = new(initialState.HiddenDeviceInstancePaths, StringComparer.OrdinalIgnoreCase);

        public int GetStateCalls { get; private set; }

        public int MutateCalls { get; private set; }

        public IsolationStateSnapshot State => new(_cloak, _inv, _apps.ToArray(), _hidden.ToArray(), DateTimeOffset.UtcNow);

        public IReadOnlyList<IsolationOperationLogEntry> RecentLogs => [];

        public HidHideInstallationInfo DetectInstallation() =>
            new(true, "C:\\HidHide\\HidHideCLI.exe", "C:\\Windows\\System32\\drivers\\HidHide.sys", "1.5.230", "1.4.181", true, true, "Running", "OK");

        public Task<IsolationStateSnapshot> GetStateAsync(CancellationToken cancellationToken)
        {
            if (honorCancellation)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            GetStateCalls++;
            if (throwOnGetState || (throwOnNthGetState > 0 && GetStateCalls == throwOnNthGetState))
            {
                throw new InvalidOperationException("Simulated CLI read error");
            }

            return Task.FromResult(State);
        }

        public Task<IReadOnlyList<IsolationGamingDevice>> ListGamingDevicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(devices);

        public Task RegisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            MutateCalls++;
            _apps.Add(executablePath);
            return Task.CompletedTask;
        }

        public Task UnregisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            MutateCalls++;
            _apps.Remove(executablePath);
            return Task.CompletedTask;
        }

        public Task HideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
            MutateCalls++;
            _hidden.Add(deviceInstancePath);
            return Task.CompletedTask;
        }

        public Task UnhideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
            MutateCalls++;
            _hidden.Remove(deviceInstancePath);
            return Task.CompletedTask;
        }

        public Task SetCloakingEnabledAsync(bool enabled, CancellationToken cancellationToken)
        {
            MutateCalls++;
            _cloak = enabled;
            return Task.CompletedTask;
        }
    }
}
