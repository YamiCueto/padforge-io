using System.Diagnostics;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Windows;

namespace PadForge.UnitTests;

public sealed class P0RuntimeStabilizationTests
{
    private static readonly DeviceDescriptor Pad1 = new(
        @"USB\VID_045E&PID_028E\000000000001",
        @"USB\ROOT_HUB30\4&43afe80&0&0",
        "USB",
        "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
        "000000000001",
        "045E",
        "028E",
        "xusb22.inf",
        "Pad 1",
        0,
        "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}",
        [@"USB\ROOT_HUB30\4&43afe80&0&0"]);

    private static readonly DeviceDescriptor Pad2 = new(
        @"USB\VID_045E&PID_028E\5&230B0289&0&7",
        @"USB\ROOT_HUB30\4&43afe80&0&0",
        "USB",
        "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
        string.Empty,
        "045E",
        "028E",
        "xusb22.inf",
        "Pad 2",
        1,
        "{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}",
        [@"USB\ROOT_HUB30\4&43afe80&0&0"]);

    private static readonly DeviceDescriptor BasicPad1 = new(
        @"USB\VID_045E&PID_028E\000000000001",
        string.Empty,
        string.Empty,
        string.Empty,
        string.Empty,
        "045E",
        "028E",
        string.Empty,
        "Pad 1",
        0,
        "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}",
        [],
        @"\\?\USB#VID_045E&PID_028E#000000000001#{ec87f1e3-c13b-4100-b5f7-8b84d54260cb}");

    [Fact]
    public async Task C01_DisposePhased_ConcurrentWithConnectionCallback_DoesNotDeadlockAndReleasesAllRefs()
    {
        var addRefs = 0;
        var releases = 0;
        var callbackStarted = new ManualResetEventSlim(false);
        var unregisterEntered = new ManualResetEventSlim(false);
        var callbackCanFinish = new ManualResetEventSlim(false);

        var registry = new GameInputDeviceRegistry(
            _ => Interlocked.Increment(ref addRefs),
            _ => Interlocked.Increment(ref releases));

        var fakeGi = new IntPtr(0x1000);
        var fakeDev = new IntPtr(0x2000);
        registry.SetRuntimeHandles(fakeGi, 11, 22);
        Assert.True(registry.OnDeviceConnected(fakeDev, BasicPad1, false));

        var callbackTask = Task.Run(() =>
        {
            callbackStarted.Set();
            unregisterEntered.Wait(TimeSpan.FromSeconds(2));
            registry.OnDeviceConnected(fakeDev, BasicPad1, false);
            callbackCanFinish.Set();
        });

        Assert.True(callbackStarted.Wait(TimeSpan.FromSeconds(2)));

        var disposeTask = Task.Run(() =>
        {
            registry.DisposePhased((_, token) =>
            {
                if (token == 22)
                {
                    unregisterEntered.Set();
                    Assert.True(callbackCanFinish.Wait(TimeSpan.FromSeconds(2)));
                }
            });
        });

        var allCompleted = Task.WhenAll(callbackTask, disposeTask);
        var finished = await Task.WhenAny(allCompleted, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(allCompleted, finished);
        await allCompleted;

        Assert.True(registry.IsDisposed);
        Assert.Equal(0, registry.DeviceCount);
        Assert.Equal(addRefs + 1, releases);
    }

    [Fact]
    public void C02_RawInputEnumerator_HandlesCountFailurePartialFailureRetryAndValidEmpty()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            RawInputEnumerator.NormalizePath(@"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#{4d1e55b2-f16f-11cf-88cb-001111000030}")
        };

        var failedCount = RawInputEnumerator.EnumeratePhysicalMatches(
            paths,
            (RawInputDeviceEntry[]? _, ref uint _, out int err) =>
            {
                err = 5;
                return RawInputEnumerator.RawInputErrorReturn;
            },
            (IntPtr _, out string? name, out int err) =>
            {
                name = null;
                err = 0;
                return 0;
            });
        Assert.False(failedCount.Succeeded);
        Assert.Equal(5, failedCount.LastWin32Error);

        var validEmpty = RawInputEnumerator.EnumeratePhysicalMatches(
            paths,
            (RawInputDeviceEntry[]? _, ref uint count, out int err) =>
            {
                count = 0;
                err = 0;
                return 0;
            },
            (IntPtr _, out string? name, out int err) =>
            {
                name = null;
                err = 0;
                return 0;
            });
        Assert.True(validEmpty.Succeeded);
        Assert.False(validEmpty.PartialFailure);
        Assert.Empty(validEmpty.PhysicalMatches);

        var partial = RawInputEnumerator.EnumeratePhysicalMatches(
            paths,
            (RawInputDeviceEntry[]? list, ref uint count, out int err) =>
            {
                err = 0;
                if (list is null)
                {
                    count = 2;
                    return 0;
                }

                list[0] = new RawInputDeviceEntry(new IntPtr(1), RawInputEnumerator.RawInputHidType);
                list[1] = new RawInputDeviceEntry(new IntPtr(2), RawInputEnumerator.RawInputHidType);
                count = 2;
                return 2;
            },
            (IntPtr handle, out string? name, out int err) =>
            {
                if (handle == new IntPtr(1))
                {
                    name = @"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
                    err = 0;
                    return (uint)name.Length;
                }

                name = null;
                err = 6;
                return RawInputEnumerator.RawInputErrorReturn;
            });
        Assert.False(partial.Succeeded);
        Assert.True(partial.PartialFailure);
        Assert.Equal(1, partial.DeviceInfoFailures);
        Assert.Single(partial.PhysicalMatches);

        var retryCall = 0;
        var retried = RawInputEnumerator.EnumeratePhysicalMatches(
            paths,
            (RawInputDeviceEntry[]? list, ref uint count, out int err) =>
            {
                if (list is null)
                {
                    count = 1;
                    err = 0;
                    return 0;
                }

                retryCall++;
                if (retryCall == 1)
                {
                    err = RawInputEnumerator.ErrorInsufficientBuffer;
                    return RawInputEnumerator.RawInputErrorReturn;
                }

                list[0] = new RawInputDeviceEntry(new IntPtr(1), RawInputEnumerator.RawInputHidType);
                count = 1;
                err = 0;
                return 1;
            },
            (IntPtr _, out string? name, out int err) =>
            {
                name = @"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
                err = 0;
                return (uint)name.Length;
            });
        Assert.True(retried.Succeeded);
        Assert.Equal(2, retried.Attempts);
        Assert.Single(retried.PhysicalMatches);
    }

    [Fact]
    public void A01_A04_ReconnectDuringPendingReadAndStaleQueuedEvents_DiscardsOldGeneration()
    {
        var registry = new GameInputDeviceRegistry(_ => { }, _ => { });
        var dev1 = new IntPtr(0x101);
        var dev2 = new IntPtr(0x202);
        Assert.True(registry.OnDeviceConnected(dev1, BasicPad1, false));
        var entry = registry.GetEntriesSnapshot()[0];
        Assert.True(registry.TryAcquireForRead(entry, out var snap1));
        registry.EnsurePnPEnriched(entry, ref snap1);

        var stalePressed = new GamepadState(GamepadButtons.X, new TriggerState(255, 0), ThumbstickState.Neutral);
        Assert.True(registry.TryEnqueueReadingFromCallback(dev1, 10, Stopwatch.GetTimestamp(), stalePressed));

        Assert.True(registry.OnDeviceConnected(dev2, BasicPad1, false));

        var committed = registry.TryCommitReading(entry, snap1.ConnectionGeneration, 11, Stopwatch.GetTimestamp(), stalePressed, out _);
        Assert.False(committed);

        Assert.True(entry.EnqueueEvent(new DeviceCaptureFrame(BasicPad1, stalePressed, true, 1, CaptureReadStatus.Valid, ConnectionGeneration: snap1.ConnectionGeneration)));
        var drained = new List<DeviceCaptureFrame>();
        var count = registry.DrainCurrentGenerationEvents(entry, entry.ConnectionGeneration, drained);
        Assert.Equal(0, count);
        Assert.Empty(drained);
        Assert.Equal(GamepadState.Neutral, entry.LastState);
    }

    [Fact]
    public async Task A02_ThreeConsecutiveNeutralizeFailures_RemovesVirtualAndDoesNotReportNeutralized()
    {
        var source = new ScriptedSource();
        var sink = new FailingSink { FailNeutralizeAlways = true };
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink, metrics);

        source.Frames = [new DeviceCaptureFrame(Pad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 1)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.Frames = [new DeviceCaptureFrame(Pad1, GamepadState.Neutral, false, 2)];
        var s1 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        var s2 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        var s3 = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.NeutralizeFaulted, s1[0].Status);
        Assert.Equal(DeviceProcessingStatus.NeutralizeFaulted, s2[0].Status);
        Assert.Equal(DeviceProcessingStatus.NeutralizeFailedRemoved, s3[0].Status);
        Assert.Equal(3, sink.NeutralizeAttempts);
        Assert.Equal(1, sink.RemoveCalls);
        Assert.Empty(coordinator.ActiveVirtualDeviceIds);
        Assert.Equal(1, metrics.GetSnapshot(EngineLifecycleState.Running).VirtualRemovalsAfterFailure);
    }

    [Fact]
    public async Task A02_ThreeNeutralizeFailuresAndFailedRemove_MarksRouteFaultedAndNotifies()
    {
        var source = new ScriptedSource();
        var sink = new FailingSink { FailNeutralizeAlways = true, FailRemoveAlways = true };
        string? faultedId = null;
        var coordinator = new RemappingCoordinator(
            source,
            new PnPDeviceIdentityResolver(),
            new DeterministicMappingEngine(),
            sink,
            onRouteFaulted: (id, _) => faultedId = id);

        source.Frames = [new DeviceCaptureFrame(Pad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 1)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.Frames = [new DeviceCaptureFrame(Pad1, GamepadState.Neutral, false, 2)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        var finalSnap = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.NeutralizeFaulted, finalSnap[0].Status);
        Assert.NotNull(faultedId);
        Assert.Single(coordinator.FaultedVirtualDeviceIds);
    }

    [Fact]
    public async Task A03_PersistentSubmitFailureOnPad1_DoesNotBlockPad2()
    {
        var source = new ScriptedSource();
        var resolver = new PnPDeviceIdentityResolver();
        var pad1VirtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(Pad1).PersistentKey);
        var pad2VirtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(Pad2).PersistentKey);
        var sink = new FailingSink { AlwaysFailSubmitForId = pad1VirtualId };
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        source.Frames =
        [
            new DeviceCaptureFrame(Pad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 1),
            new DeviceCaptureFrame(Pad2, new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral), true, 1)
        ];

        var r1 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.SubmitFailed, r1[0].Status);
        Assert.Equal(DeviceProcessingStatus.Mapped, r1[1].Status);
        Assert.Single(sink.SubmittedStates, s => s.Id == pad2VirtualId && s.State.Buttons == GamepadButtons.B);

        source.Frames =
        [
            new DeviceCaptureFrame(Pad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 2),
            new DeviceCaptureFrame(Pad2, GamepadState.Neutral, true, 2)
        ];
        var r2 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.SubmitFailed, r2[0].Status);
        Assert.Equal(DeviceProcessingStatus.Mapped, r2[1].Status);
        Assert.Contains(sink.SubmittedStates, s => s.Id == pad2VirtualId && s.State.Buttons == GamepadButtons.None);
    }

    [Fact]
    public void A05_ExternalProbeResultParser_RejectsExitZeroWithInvalidOrIncompleteJson()
    {
        var invalidJson = ExternalProbeResultParser.Parse(0, "{broken", string.Empty, 2);
        Assert.Equal(ProbeVerdict.Inconclusive, invalidJson.Verdict);

        var emptyJson = ExternalProbeResultParser.Parse(0, string.Empty, string.Empty, 2);
        Assert.Equal(ProbeVerdict.Inconclusive, emptyJson.Verdict);

        var missingExtended = JsonSerializer.Serialize(new
        {
            Scenario = "GAME_MODE",
            Verdict = "PASS",
            ExitCode = 0,
            ExpectedRoutes = 2,
            ConnectedXInputCount = 2,
            DirectInputControllerCount = 2,
            WinMmJoystickCount = 2,
            PhysicalDeviceCount = 2,
            VirtualDeviceCount = 2,
            AccessiblePhysicalCount = 0,
            BlockedPhysicalCount = 2,
            AmbiguousPhysicalErrorCount = 0,
            AccessibleVirtualCount = 2,
            RawInputPhysicalCount = 0,
            RawInputAccessiblePhysicalCount = 0,
            RawInputBlockedPhysicalCount = 0,
            RawInputOtherErrorCount = 0
        });
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, missingExtended, string.Empty, 2).Verdict);

        var withNotFound = JsonSerializer.Serialize(new
        {
            Scenario = "GAME_MODE",
            Verdict = "PASS",
            ExitCode = 0,
            ExpectedRoutes = 2,
            ConnectedXInputCount = 2,
            DirectInputControllerCount = 2,
            WinMmJoystickCount = 2,
            PhysicalDeviceCount = 2,
            VirtualDeviceCount = 2,
            AccessiblePhysicalCount = 0,
            BlockedPhysicalCount = 2,
            NotFoundPhysicalCount = 1,
            AmbiguousPhysicalErrorCount = 0,
            AccessibleVirtualCount = 2,
            RawInputEnumerationSucceeded = true,
            RawInputPartialFailure = false,
            RawInputPhysicalCount = 0,
            RawInputAccessiblePhysicalCount = 0,
            RawInputBlockedPhysicalCount = 0,
            RawInputNotFoundPhysicalCount = 0,
            RawInputOtherErrorCount = 0,
            HasIdentityOverlap = false
        });
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, withNotFound, string.Empty, 2).Verdict);

        var validPass = JsonSerializer.Serialize(new
        {
            SchemaVersion = 3,
            Scenario = "GAME_MODE",
            Verdict = "PASS",
            ExitCode = 0,
            ExpectedRoutes = 2,
            ExpectedMode = "game",
            ExpectedPhysicalKeysMatched = true,
            ExpectedVirtualIdsMatched = true,
            ForeignVirtualCount = 0,
            TopologyStable = true,
            ObservedVirtualInstanceIds = new[] { @"HID\VID_045E&PID_028E&IG_02\3&1&0&0000", @"HID\VID_045E&PID_028E&IG_03\3&2&0&0000" },
            ConnectedXInputCount = 2,
            DirectInputControllerCount = 2,
            WinMmJoystickCount = 2,
            GameInputAvailable = true,
            GameInputConnectedCount = 2,
            GameInputPhysicalCount = 0,
            GameInputVirtualCount = 2,
            GameInputOtherCount = 0,
            PhysicalDeviceCount = 2,
            VirtualDeviceCount = 2,
            PhysicalInterfaceCount = 2,
            AccessiblePhysicalInterfaceCount = 0,
            BlockedPhysicalInterfaceCount = 2,
            NotFoundPhysicalInterfaceCount = 0,
            AmbiguousPhysicalInterfaceErrorCount = 0,
            VirtualInterfaceCount = 2,
            AccessibleVirtualInterfaceCount = 2,
            AccessiblePhysicalCount = 0,
            BlockedPhysicalCount = 2,
            NotFoundPhysicalCount = 0,
            AmbiguousPhysicalErrorCount = 0,
            AccessibleVirtualCount = 2,
            RawInputEnumerationSucceeded = true,
            RawInputPartialFailure = false,
            RawInputPhysicalCount = 0,
            RawInputAccessiblePhysicalCount = 0,
            RawInputBlockedPhysicalCount = 0,
            RawInputNotFoundPhysicalCount = 0,
            RawInputOtherErrorCount = 0,
            HasIdentityOverlap = false
        });
        Assert.Equal(ProbeVerdict.Pass, ExternalProbeResultParser.Parse(0, validPass, string.Empty, 2).Verdict);
    }

    [Fact]
    public async Task M01_B01_HealthReporter_WaitsForInFlightPreventsCrossSessionAndRateLimitsErrors()
    {
        var entered = new ManualResetEventSlim(false);
        var allowExit = new ManualResetEventSlim(false);
        var tags = new List<string>();
        var errorReports = 0;

        using var reporter = new RateLimitedHealthReporter(
            TimeSpan.FromMilliseconds(20),
            async (tag, _) =>
            {
                lock (tags)
                {
                    tags.Add(tag);
                }

                if (tag == "session-A")
                {
                    entered.Set();
                    await Task.Run(() => allowExit.Wait(TimeSpan.FromSeconds(2)));
                }
            },
            (_, _) => Interlocked.Increment(ref errorReports),
            TimeSpan.FromMinutes(5));

        await reporter.StartAsync("session-A");
        Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));

        var stopTask = reporter.StopAsync();
        Assert.False(stopTask.IsCompleted);
        allowExit.Set();
        await stopTask;

        await reporter.StartAsync("session-B");
        await Task.Delay(50);
        await reporter.StopAsync();

        var sessionAIndex = tags.FindLastIndex(t => t == "session-A");
        var sessionBIndex = tags.FindIndex(t => t == "session-B");
        Assert.True(sessionBIndex > sessionAIndex);

        var errLogs = 0;
        using var errReporter = new RateLimitedHealthReporter(
            TimeSpan.FromMilliseconds(10),
            (_, _) => throw new InvalidOperationException("boom"),
            (_, _) => Interlocked.Increment(ref errLogs),
            TimeSpan.FromMinutes(5));

        await errReporter.StartAsync("err-session");
        await Task.Delay(120);
        await errReporter.StopAsync();

        Assert.True(errReporter.ErrorCount >= 3);
        Assert.Equal(1, errLogs);
    }

    [Fact]
    public async Task M02_B02_RecreatedVirtualInvalidatesDedupAndTracksDifferentiatedMetrics()
    {
        var source = new ScriptedSource();
        var resolver = new PnPDeviceIdentityResolver();
        var sink = new FailingSink();
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink, metrics);
        var virtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(Pad1).PersistentKey);
        var pressedA = new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral);

        source.Frames = [new DeviceCaptureFrame(Pad1, pressedA, true, 1)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        coordinator.NotifyVirtualRecreated(virtualId);
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        var snap = metrics.GetSnapshot(EngineLifecycleState.Running);
        Assert.Equal(1, snap.VirtualInitializations);
        Assert.Equal(2, snap.EffectiveSubmits);
        Assert.Equal(1, snap.SkippedUnchangedSubmits);
    }

    [Fact]
    public void M03_M04_DefersPnPEnrichmentAndExpiresHeldStateAfterReadError()
    {
        var pnpCalls = 0;
        var registry = new GameInputDeviceRegistry(
            _ => { },
            _ => { },
            (_, _) =>
            {
                Interlocked.Increment(ref pnpCalls);
                return Pad1;
            },
            TimeSpan.FromMilliseconds(50));

        var dev = new IntPtr(0x303);
        Assert.True(registry.OnDeviceConnected(dev, BasicPad1, false));
        Assert.Equal(0, pnpCalls);

        var entry = registry.GetEntriesSnapshot()[0];
        Assert.True(registry.TryAcquireForRead(entry, out var readSnap));
        registry.EnsurePnPEnriched(entry, ref readSnap);
        Assert.Equal(1, pnpCalls);

        var now = Stopwatch.GetTimestamp();
        Assert.True(registry.TryCommitReading(entry, readSnap.ConnectionGeneration, 1, now, new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral), out _));

        Assert.True(registry.TryHandleReadingNotFound(entry, readSnap.ConnectionGeneration, now + Stopwatch.Frequency, out var healthyIdle));
        Assert.Equal(CaptureReadStatus.Idle, healthyIdle.ReadStatus);
        Assert.Equal(GamepadButtons.X, healthyIdle.State.Buttons);

        Assert.True(registry.TryHandleReadFailure(entry, readSnap.ConnectionGeneration, now, -1, "transient", out var err1));
        Assert.Equal(CaptureReadStatus.TransientError, err1.ReadStatus);

        var afterExpiry = now + Stopwatch.Frequency;
        Assert.True(registry.TryHandleReadingNotFound(entry, readSnap.ConnectionGeneration, afterExpiry, out var expired));
        Assert.Equal(CaptureReadStatus.PersistentError, expired.ReadStatus);
        Assert.Equal(GamepadState.Neutral, expired.State);

        Assert.True(registry.OnDeviceDisconnected(dev));
        Assert.Equal(1, pnpCalls);
    }

    [Fact]
    public async Task M05_GameModeOrchestrator_EnablesRoutingOnlyAfterIsolationPassOrSupervisedOptIn()
    {
        var enabledCount = 0;
        var events = new List<string>();

        var blocked = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) =>
            {
                events.Add("probe");
                return Task.FromResult(new ExternalProbeResult(ProbeVerdict.Inconclusive, "blocked", "GAME_MODE_RAWINPUT_ENUM_VISIBLE", RawInputAccessBlocked: true, AllNonRawLayersIsolated: true));
            },
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "cleaned")),
            CancellationToken.None,
            allowSupervisedRawInputPending: false,
            enableRoutingAfterIsolationAsync: _ =>
            {
                enabledCount++;
                events.Add("enable");
                return Task.CompletedTask;
            });

        Assert.False(blocked.Success);
        Assert.Equal(0, enabledCount);

        var passed = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) =>
            {
                events.Add("probe-pass");
                return Task.FromResult(new ExternalProbeResult(ProbeVerdict.Pass, "PASS", "GAME_MODE", RawInputAccessBlocked: true));
            },
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "cleaned")),
            CancellationToken.None,
            allowSupervisedRawInputPending: false,
            enableRoutingAfterIsolationAsync: _ =>
            {
                enabledCount++;
                events.Add("enable-pass");
                return Task.CompletedTask;
            });

        Assert.True(passed.Success);
        Assert.Equal(1, enabledCount);
        Assert.True(events.IndexOf("probe-pass") < events.IndexOf("enable-pass"));
    }

    private sealed class ScriptedSource : IInputCaptureSource
    {
        public IReadOnlyList<DeviceCaptureFrame> Frames { get; set; } = [];

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Frames);
    }

    private sealed class FailingSink : IVirtualGamepadSink
    {
        public bool FailNeutralizeAlways { get; set; }

        public bool FailRemoveAlways { get; set; }

        public string? AlwaysFailSubmitForId { get; set; }

        public int NeutralizeAttempts { get; private set; }

        public int RemoveCalls { get; private set; }

        public List<(string Id, GamepadState State)> SubmittedStates { get; } = [];

        public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken)
        {
            if (AlwaysFailSubmitForId is not null && string.Equals(logicalDeviceId, AlwaysFailSubmitForId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated submit failure");
            }

            SubmittedStates.Add((logicalDeviceId, state));
            return Task.CompletedTask;
        }

        public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            NeutralizeAttempts++;
            if (FailNeutralizeAlways)
            {
                throw new InvalidOperationException("Simulated neutralize failure");
            }

            return Task.CompletedTask;
        }

        public Task NeutralizeAllAsync(CancellationToken cancellationToken) =>
            NeutralizeAsync("*", cancellationToken);

        public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            RemoveCalls++;
            if (FailRemoveAlways)
            {
                throw new InvalidOperationException("Simulated remove failure");
            }

            return Task.CompletedTask;
        }
    }
}
