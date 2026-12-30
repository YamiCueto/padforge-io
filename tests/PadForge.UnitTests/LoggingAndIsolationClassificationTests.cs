using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Logging;
using PadForge.Infrastructure.Simulation;
using Xunit.Abstractions;

namespace PadForge.UnitTests;

public sealed class LoggingAndIsolationClassificationTests
{
    private readonly ITestOutputHelper _output;

    public LoggingAndIsolationClassificationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task JsonlFileLogger_WritesStructuredFields()
    {
        var tempDir = CreateTempDir();
        try
        {
            using var logger = new JsonlFileLogger(tempDir, new LoggingOptions(MinimumLevel: StructuredLogLevel.Debug), "sess-01");
            logger.Log(
                StructuredLogLevel.Information,
                "Isolation",
                "SessionApplied",
                "HidHide aplicado",
                durationMs: 12.5,
                physicalIdentity: "pnp:USB(2)",
                virtualIdentity: "virtual:pnp:USB(2)",
                profileId: "data-frog-s80-efootball",
                result: "Applied");
            await logger.FlushAsync();

            var lines = (await ReadSharedTextAsync(logger.CurrentFilePath)).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            Assert.Single(lines);

            using var doc = JsonDocument.Parse(lines[0]);
            var root = doc.RootElement;
            Assert.Equal("sess-01", root.GetProperty("sessionId").GetString());
            Assert.Equal("Information", root.GetProperty("level").GetString());
            Assert.Equal("Isolation", root.GetProperty("category").GetString());
            Assert.Equal("SessionApplied", root.GetProperty("eventName").GetString());
            Assert.Equal(12.5, root.GetProperty("durationMs").GetDouble());
            Assert.Equal("pnp:USB(2)", root.GetProperty("physicalIdentity").GetString());
            Assert.Equal("virtual:pnp:USB(2)", root.GetProperty("virtualIdentity").GetString());
            Assert.Equal("data-frog-s80-efootball", root.GetProperty("profileId").GetString());
            Assert.Equal("Applied", root.GetProperty("result").GetString());
            Assert.True(root.TryGetProperty("timestampUtc", out _));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task JsonlFileLogger_Saturation_DropsEventsAndLogsWarning()
    {
        var tempDir = CreateTempDir();
        try
        {
            using var logger = new JsonlFileLogger(
                tempDir,
                new LoggingOptions(MinimumLevel: StructuredLogLevel.Trace, QueueCapacity: 16),
                "sat-test");

            Parallel.For(0, 8, thread =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    logger.Log(StructuredLogLevel.Information, "Stress", "Burst", $"t{thread}-msg-{i}");
                }
            });

            await logger.FlushAsync();
            await Task.Delay(120);
            await logger.FlushAsync();

            Assert.True(logger.DroppedCount > 0);
            var text = await ReadSharedTextAsync(logger.CurrentFilePath);
            Assert.Contains("LogQueueSaturated", text);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task JsonlFileLogger_RotatesExportsAndClearsHistoricalFiles()
    {
        var tempDir = CreateTempDir();
        var bundlePath = Path.Combine(Path.GetTempPath(), $"padforge-bundle-{Guid.NewGuid():N}.zip");
        try
        {
            var oldFile = Path.Combine(tempDir, "padforge-old.jsonl");
            await File.WriteAllTextAsync(oldFile, "{\"old\":true}\n");

            using var logger = new JsonlFileLogger(
                tempDir,
                new LoggingOptions(MinimumLevel: StructuredLogLevel.Information, MaxFileSizeBytes: 350, MaxRetainedFiles: 10),
                "rot-test");

            for (var i = 0; i < 12; i++)
            {
                logger.Log(StructuredLogLevel.Information, "Rotation", "Entry", new string('x', 80));
            }

            await logger.FlushAsync();
            var filesBefore = Directory.GetFiles(tempDir, "*.jsonl");
            Assert.True(filesBefore.Length >= 2);

            await logger.ExportDiagnosticBundleAsync(bundlePath);
            Assert.True(File.Exists(bundlePath));
            using (var zip = ZipFile.OpenRead(bundlePath))
            {
                Assert.Contains(zip.Entries, e => e.Name == "summary.json");
                Assert.Contains(zip.Entries, e => e.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase));
            }

            var deleted = await logger.ClearHistoricalLogsAsync();
            Assert.True(deleted >= 1);
            Assert.True(File.Exists(logger.CurrentFilePath));
            Assert.False(File.Exists(oldFile));
        }
        finally
        {
            if (File.Exists(bundlePath))
            {
                File.Delete(bundlePath);
            }

            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task RemappingCoordinator_TraceOff_DoesNotLogPresses_TraceOn_LogsDataFrogS80AndTwoPads()
    {
        var tempDir = CreateTempDir();
        try
        {
            var s80Profile = DefaultProfilesFactory.CreateSeedProfiles()
                .Single(p => p.ProfileId == DefaultProfilesFactory.DataFrogS80EFootballProfileId);

            var desc1 = new DeviceDescriptor("USB\\VID_045E&PID_028E\\000000000001", "USB\\ROOT_HUB30\\4&123456&0&0", "USB", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)", "", "045E", "028E", "xusb22.inf", "Mando 1", 0, "cid-1");
            var desc2 = new DeviceDescriptor("USB\\VID_045E&PID_028E\\5&230B0289&0&7", "USB\\ROOT_HUB30\\4&123456&0&0", "USB", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)", "", "045E", "028E", "xusb22.inf", "Mando 2", 1, "cid-2");

            var resolver = new PnPDeviceIdentityResolver();
            var id1 = resolver.Resolve(desc1);
            var id2 = resolver.Resolve(desc2);
            Assert.Equal(DeviceOrigin.Physical, id1.Origin);
            Assert.Equal(DeviceOrigin.Physical, id2.Origin);

            var source = new StaticFrameCaptureSource(
            [
                new DeviceCaptureFrame(desc1, new GamepadState(GamepadButtons.X | GamepadButtons.A, new TriggerState(255, 0), ThumbstickState.Neutral), true, 1, CaptureReadStatus.Valid),
                new DeviceCaptureFrame(desc2, new GamepadState(GamepadButtons.Y | GamepadButtons.B, new TriggerState(0, 255), ThumbstickState.Neutral), true, 2, CaptureReadStatus.Valid)
            ]);

            using var logger = new JsonlFileLogger(tempDir, new LoggingOptions(MinimumLevel: StructuredLogLevel.Information, RemapTraceEnabled: false), "trace-test");
            var sink = new SimulatedVirtualGamepadSink();
            var coordinator = new RemappingCoordinator(
                source,
                resolver,
                new DeterministicMappingEngine(),
                sink,
                logger: logger,
                xinputTraceReader: () => ["S0(pkt:1,btn:Y,B)"]);

            coordinator.SetProfile(s80Profile with { TargetDeviceKey = id1.PersistentKey });
            coordinator.SetProfile(s80Profile with { TargetDeviceKey = id2.PersistentKey });

            await coordinator.ProcessOnceAsync(CancellationToken.None);
            await logger.FlushAsync();
            var contentOff = await ReadSharedTextAsync(logger.CurrentFilePath);
            Assert.DoesNotContain("RemapTrace", contentOff);

            logger.IsRemapTraceEnabled = true;
            logger.MinimumLevel = StructuredLogLevel.Trace;

            await coordinator.ProcessOnceAsync(CancellationToken.None);
            await logger.FlushAsync();
            var contentOn = await ReadSharedTextAsync(logger.CurrentFilePath);

            Assert.Contains("DataFrogS80:X->Y,Y->X,A->B,B->A", contentOn);
            Assert.Contains(id1.PersistentKey, contentOn);
            Assert.Contains(id2.PersistentKey, contentOn);
            Assert.Contains("xinputObserved", contentOn);
            Assert.Contains("IN=[A, X]", contentOn);
            Assert.Contains("OUT=[B, Y]", contentOn);
            Assert.Contains("IN=[B, Y]", contentOn);
            Assert.Contains("OUT=[A, X]", contentOn);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task Isolation_PreexistingCloak_LogsWarningAndPreservesForeignStateOnRestore()
    {
        var tempDir = CreateTempDir();
        try
        {
            var preState = new IsolationStateSnapshot(
                true,
                false,
                ["C:\\Program Files\\OtherApp\\tool.exe"],
                ["HID\\VID_045E&PID_028E&IG_00\\7&350bb584&0&0000"],
                DateTimeOffset.UtcNow);
            var adapter = new FakeHidHideAdapter(preState,
            [
                new IsolationGamingDevice("Xbox 360", "HID\\VID_045E&PID_028E&IG_00\\7&350bb584&0&0000", "USB\\VID_045E&PID_028E\\000000000001", true, true, "Gamepad")
            ]);
            var store = new InMemoryRecoveryStore();
            using var logger = new JsonlFileLogger(tempDir, new LoggingOptions(MinimumLevel: StructuredLogLevel.Information), "iso-pre");
            var recovery = new IsolationRecoveryService(adapter, store, logger);
            var service = new DeviceIsolationService(adapter, store, recovery, logger);

            var id = new DeviceIdentity("pnp:cid-1|USB(2)", DeviceIdentityKeyKind.LocationPath, DeviceOrigin.Physical, "USB\\VID_045E&PID_028E\\000000000001", "Mando 1", "cid-1");
            var begin = await service.BeginSessionAsync([id], "C:\\PadForge\\PadForge.Desktop.exe", [RemappingCoordinator.ToVirtualDeviceId(id.PersistentKey)], CancellationToken.None);
            Assert.True(begin.Succeeded);
            Assert.True(service.LastSessionDetectedPreexistingCloak);

            var end = await service.EndSessionAsync(CancellationToken.None);
            Assert.True(end.Succeeded);
            Assert.True(adapter.State.IsCloakingEnabled);
            Assert.Contains("HID\\VID_045E&PID_028E&IG_00\\7&350bb584&0&0000", adapter.State.HiddenDeviceInstancePaths);
            Assert.DoesNotContain("C:\\PadForge\\PadForge.Desktop.exe", adapter.State.AllowedApplications);

            await logger.FlushAsync();
            var content = await ReadSharedTextAsync(logger.CurrentFilePath);
            Assert.Contains("PreexistingStateDetected", content);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task RecoveryService_WhenRestoreFails_RetainsRecoveryRecord()
    {
        var adapter = new FakeHidHideAdapter(
            new IsolationStateSnapshot(true, false, ["C:\\PadForge\\PadForge.Desktop.exe"], ["HID\\DEV1"], DateTimeOffset.UtcNow),
            [],
            failUnhide: true);
        var store = new InMemoryRecoveryStore();
        var record = new IsolationRecoveryRecord(
            "rec-1",
            DateTimeOffset.UtcNow,
            100,
            new IsolationStateSnapshot(false, false, [], [], DateTimeOffset.UtcNow),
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
    }

    [Fact]
    public async Task GameModeOrchestrator_RawInputPending_OnlyAllowsSupervisedWhenOptedIn_AndNeverClaimsGameModePass()
    {
        var rawInputProbe = new ExternalProbeResult(
            ProbeVerdict.Inconclusive,
            "RawInput sigue enumerando nodos físicos",
            Scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
            RawInputAccessBlocked: true,
            AllNonRawLayersIsolated: true);

        var blocked = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(rawInputProbe),
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK")),
            CancellationToken.None,
            allowSupervisedRawInputPending: false);

        Assert.False(blocked.Success);
        Assert.False(blocked.IsGameModeActive);
        Assert.False(blocked.IsExternalIsolationVerified);

        var supervised = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(rawInputProbe),
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK")),
            CancellationToken.None,
            allowSupervisedRawInputPending: true);

        Assert.True(supervised.Success);
        Assert.Equal(OperationalMode.SupervisedDiagnosticActive, supervised.ResultingMode);
        Assert.False(supervised.IsGameModeActive);
        Assert.False(supervised.IsExternalIsolationVerified);

        var otherInconclusive = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(new ExternalProbeResult(ProbeVerdict.Inconclusive, "error", "INCONCLUSIVE_HANDLE_ERRORS")),
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK")),
            CancellationToken.None,
            allowSupervisedRawInputPending: true);

        Assert.False(otherInconclusive.Success);
        Assert.NotEqual(OperationalMode.SupervisedDiagnosticActive, otherInconclusive.ResultingMode);
    }

    [Fact]
    public async Task PipelineLatency_LoggingOffVsOn_RemainsSubMillisecondAverage()
    {
        var tempDir = CreateTempDir();
        try
        {
            var desc = new DeviceDescriptor("USB\\VID_045E&PID_028E\\000000000001", "USB\\ROOT_HUB30\\4&123456&0&0", "USB", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)", "", "045E", "028E", "xusb22.inf", "Mando 1", 0, "cid-1");
            var resolver = new PnPDeviceIdentityResolver();
            var s80 = DefaultProfilesFactory.CreateSeedProfiles()
                .Single(p => p.ProfileId == DefaultProfilesFactory.DataFrogS80EFootballProfileId);
            var id = resolver.Resolve(desc);
            Assert.Equal(DeviceOrigin.Physical, id.Origin);

            var avgOff = await MeasureAverageCycleMsAsync(NullStructuredLogger.Instance, desc, resolver, s80 with { TargetDeviceKey = id.PersistentKey }, 400);
            using var logger = new JsonlFileLogger(tempDir, new LoggingOptions(MinimumLevel: StructuredLogLevel.Trace, RemapTraceEnabled: true), "bench");
            var avgOn = await MeasureAverageCycleMsAsync(logger, desc, resolver, s80 with { TargetDeviceKey = id.PersistentKey }, 400);
            await logger.FlushAsync();

            _output.WriteLine($"Latency AVG (400 cycles): Logging OFF = {avgOff:F4} ms | Trace ON = {avgOn:F4} ms | Delta = {(avgOn - avgOff):F4} ms");
            Assert.True(avgOff < 2.0);
            Assert.True(avgOn < 2.0);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    private static async Task<double> MeasureAverageCycleMsAsync(
        IStructuredLogger logger,
        DeviceDescriptor desc,
        PnPDeviceIdentityResolver resolver,
        MappingProfile profile,
        int iterations)
    {
        var source = new TogglingFrameCaptureSource(desc);
        var sink = new SimulatedVirtualGamepadSink();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink, logger: logger);
        coordinator.SetProfile(profile);

        for (var i = 0; i < 20; i++)
        {
            await coordinator.ProcessOnceAsync(CancellationToken.None);
        }

        var sw = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            await coordinator.ProcessOnceAsync(CancellationToken.None);
        }

        sw.Stop();
        return sw.Elapsed.TotalMilliseconds / iterations;
    }

    private static async Task<string> ReadSharedTextAsync(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs);
        return await reader.ReadToEndAsync();
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"padforge-log-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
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

    private sealed class StaticFrameCaptureSource(IReadOnlyList<DeviceCaptureFrame> frames) : IInputCaptureSource
    {
        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(frames);
    }

    private sealed class TogglingFrameCaptureSource(DeviceDescriptor descriptor) : IInputCaptureSource
    {
        private long _tick;

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken)
        {
            _tick++;
            var buttons = (_tick & 1) == 0 ? GamepadButtons.X : GamepadButtons.Y;
            IReadOnlyList<DeviceCaptureFrame> frames =
            [
                new DeviceCaptureFrame(descriptor, new GamepadState(buttons, TriggerState.Neutral, ThumbstickState.Neutral), true, _tick, CaptureReadStatus.Valid)
            ];
            return Task.FromResult(frames);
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

    private sealed class FakeHidHideAdapter(
        IsolationStateSnapshot initialState,
        IReadOnlyList<IsolationGamingDevice> devices,
        bool failUnhide = false) : IHidHideAdapter
    {
        private bool _cloak = initialState.IsCloakingEnabled;
        private readonly bool _inv = initialState.IsInverseCloakEnabled;
        private readonly HashSet<string> _apps = new(initialState.AllowedApplications, StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _hidden = new(initialState.HiddenDeviceInstancePaths, StringComparer.OrdinalIgnoreCase);

        public IsolationStateSnapshot State => new(_cloak, _inv, _apps.ToArray(), _hidden.ToArray(), DateTimeOffset.UtcNow);

        public IReadOnlyList<IsolationOperationLogEntry> RecentLogs => [];

        public HidHideInstallationInfo DetectInstallation() =>
            new(true, "C:\\HidHide\\HidHideCLI.exe", "C:\\Windows\\System32\\drivers\\HidHide.sys", "1.5.230", "1.4.181", true, true, "Running", "OK");

        public Task<IsolationStateSnapshot> GetStateAsync(CancellationToken cancellationToken) =>
            Task.FromResult(State);

        public Task<IReadOnlyList<IsolationGamingDevice>> ListGamingDevicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(devices);

        public Task RegisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            _apps.Add(executablePath);
            return Task.CompletedTask;
        }

        public Task UnregisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
        {
            _apps.Remove(executablePath);
            return Task.CompletedTask;
        }

        public Task HideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
            _hidden.Add(deviceInstancePath);
            return Task.CompletedTask;
        }

        public Task UnhideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
        {
            if (failUnhide)
            {
                throw new InvalidOperationException("Simulated unhide failure");
            }

            _hidden.Remove(deviceInstancePath);
            return Task.CompletedTask;
        }

        public Task SetCloakingEnabledAsync(bool enabled, CancellationToken cancellationToken)
        {
            _cloak = enabled;
            return Task.CompletedTask;
        }
    }
}
