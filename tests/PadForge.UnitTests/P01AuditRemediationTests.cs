using System.Diagnostics;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Windows;

namespace PadForge.UnitTests;

public sealed class P01AuditRemediationTests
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
    public async Task C01_ViGEmSink_DisconnectFailure_RetainsControllerPropagatesErrorAndRecoversOnRetry()
    {
        var fakeClient = new FakeViGEmClient();
        using var sink = new ViGEmVirtualGamepadSink(() => fakeClient, maxDisconnectAttempts: 2);

        await sink.EnsureCreatedAsync("virtual:p1", CancellationToken.None);
        var ctrl = fakeClient.Controllers[0];
        ctrl.RemainingDisconnectFailures = 2;

        await Assert.ThrowsAsync<InvalidOperationException>(() => sink.RemoveAsync("virtual:p1", CancellationToken.None));

        Assert.Single(sink.ActiveDeviceIds);
        Assert.Contains("virtual:p1", sink.FaultedDeviceIds);
        Assert.Equal(0, sink.RemovedCount);
        Assert.Equal(2, sink.DisconnectFailureCount);

        await sink.RemoveAsync("virtual:p1", CancellationToken.None);

        Assert.Empty(sink.ActiveDeviceIds);
        Assert.Empty(sink.FaultedDeviceIds);
        Assert.Equal(1, sink.RemovedCount);
    }

    [Fact]
    public async Task C01_ViGEmSink_RemoveAll_PartialFailure_RemovesHealthyAndRetainsFailed()
    {
        var fakeClient = new FakeViGEmClient();
        using var sink = new ViGEmVirtualGamepadSink(() => fakeClient, maxDisconnectAttempts: 1);

        await sink.EnsureCreatedAsync("virtual:p1", CancellationToken.None);
        await sink.EnsureCreatedAsync("virtual:p2", CancellationToken.None);
        fakeClient.Controllers[0].RemainingDisconnectFailures = 1;

        await Assert.ThrowsAsync<InvalidOperationException>(() => sink.RemoveAllAsync(CancellationToken.None));

        Assert.Equal(["virtual:p1"], sink.ActiveDeviceIds);
        Assert.Equal(["virtual:p1"], sink.FaultedDeviceIds);
        Assert.Equal(1, sink.RemovedCount);
        Assert.True(fakeClient.Controllers[1].IsDisconnected);

        await sink.RemoveAllAsync(CancellationToken.None);

        Assert.Empty(sink.ActiveDeviceIds);
        Assert.Equal(2, sink.RemovedCount);
    }

    [Fact]
    public async Task C01_CleanupWithResidualVirtuals_StillRestoresHidHideAndSetsRecoveryRequired()
    {
        var hidHideRestored = false;
        var result = await GameModeOrchestrator.ExecuteIndependentCleanupAsync(
            stopRealEngine: true,
            hadIsolation: true,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            _ => Task.FromResult(1),
            _ =>
            {
                hidHideRestored = true;
                return Task.FromResult(new IsolationSessionOutcome(true, false, "HidHide restored", null));
            },
            isEmergency: false);

        Assert.True(hidHideRestored);
        Assert.False(result.Succeeded);
        Assert.False(result.VirtualsRemovedSucceeded);
        Assert.True(result.HidHideRestoredSucceeded);
        Assert.True(result.RequiresRecovery);
        Assert.Contains("recuperación manual requerida", result.SummaryMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void C02_IsolationProbeEvaluator_TwoInterfacesSameDevice_OneDeniedOneOpened_ReturnsFail()
    {
        var outcome = IsolationProbeEvaluator.Evaluate(new ProbeEvaluationInput(
            "game",
            1,
            ["loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)"],
            1,
            1,
            null,
            1,
            null,
            true,
            1,
            0,
            1,
            0,
            true,
            false,
            0,
            0,
            0,
            0,
            0,
            [
                new ProbeHidInterfaceObservation(
                    DeviceOrigin.Physical,
                    @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000",
                    "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                    @"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#a",
                    @"USB\VID_045E&PID_028E\000000000001",
                    ProbeHandleOpenKind.AccessDenied,
                    5,
                    "Denied"),
                new ProbeHidInterfaceObservation(
                    DeviceOrigin.Physical,
                    @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000",
                    "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                    @"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#b",
                    @"USB\VID_045E&PID_028E\000000000001",
                    ProbeHandleOpenKind.Opened,
                    0,
                    "OK"),
                new ProbeHidInterfaceObservation(
                    DeviceOrigin.VirtualKnown,
                    @"HID\VID_045E&PID_028E&IG_02\3&1&0&0000",
                    string.Empty,
                    @"\\?\HID#VID_045E&PID_028E&IG_02#3&1#0000#v",
                    @"USB\VID_045E&PID_028E\VIRTUAL",
                    ProbeHandleOpenKind.Opened,
                    0,
                    "OK")
            ]));

        Assert.Equal("FAIL", outcome.Verdict);
        Assert.Equal(IsolationProbeEvaluator.ExitFail, outcome.ExitCode);
        Assert.Equal(1, outcome.PhysicalDeviceCount);
        Assert.Equal(2, outcome.PhysicalInterfaceCount);
        Assert.Equal(1, outcome.AccessiblePhysicalInterfaceCount);
        Assert.Equal(0, outcome.BlockedPhysicalCount);
    }

    [Fact]
    public void C02_IsolationProbeEvaluator_TwoInterfacesSameDevice_OneDeniedOneNotFound_BlocksPass()
    {
        var outcome = IsolationProbeEvaluator.Evaluate(new ProbeEvaluationInput(
            "game",
            1,
            ["loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)"],
            1,
            1,
            null,
            1,
            null,
            true,
            1,
            0,
            1,
            0,
            true,
            false,
            0,
            0,
            0,
            0,
            0,
            [
                new ProbeHidInterfaceObservation(
                    DeviceOrigin.Physical,
                    @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000",
                    "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                    @"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#a",
                    @"USB\VID_045E&PID_028E\000000000001",
                    ProbeHandleOpenKind.AccessDenied,
                    5,
                    "Denied"),
                new ProbeHidInterfaceObservation(
                    DeviceOrigin.Physical,
                    @"HID\VID_045E&PID_028E&IG_00\7&1&0&0000",
                    "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                    @"\\?\HID#VID_045E&PID_028E&IG_00#7&1#0000#b",
                    @"USB\VID_045E&PID_028E\000000000001",
                    ProbeHandleOpenKind.NotFound,
                    2,
                    "Missing"),
                new ProbeHidInterfaceObservation(
                    DeviceOrigin.VirtualKnown,
                    @"HID\VID_045E&PID_028E&IG_02\3&1&0&0000",
                    string.Empty,
                    @"\\?\HID#VID_045E&PID_028E&IG_02#3&1#0000#v",
                    @"USB\VID_045E&PID_028E\VIRTUAL",
                    ProbeHandleOpenKind.Opened,
                    0,
                    "OK")
            ]));

        Assert.Equal("INCONCLUSIVE", outcome.Verdict);
        Assert.Equal(IsolationProbeEvaluator.ExitInconclusive, outcome.ExitCode);
        Assert.Equal(1, outcome.NotFoundPhysicalInterfaceCount);
    }

    [Fact]
    public async Task A01_GameInputSource_InitializeConcurrentWithDispose_ReleasesExactlyOnceWithoutDeadlock()
    {
        var initEntered = new ManualResetEventSlim(false);
        var allowInitContinue = new ManualResetEventSlim(false);
        var backend = new FakeGameInputNativeBackend
        {
            OnRegisterReading = () =>
            {
                initEntered.Set();
                allowInitContinue.Wait(TimeSpan.FromSeconds(3));
            }
        };

        var source = new GameInputV4PhysicalCaptureSource(new Win32PnPDeviceEnumerator(), backend);

        var initTask = Task.Run(() => source.EnsureInitialized());
        Assert.True(initEntered.Wait(TimeSpan.FromSeconds(2)));

        var disposeTask = Task.Run(() => source.Dispose());
        allowInitContinue.Set();

        var both = Task.WhenAll(initTask, disposeTask);
        Assert.Same(both, await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(3))));
        await both;

        Assert.False(source.IsRuntimeAvailable);
        Assert.Equal(1, backend.InitializeCalls);
        Assert.Equal(2, backend.UnregisterCalls);
        Assert.Equal(1, backend.ReleaseCalls);
    }

    [Fact]
    public async Task A01_GameInputSource_ConcurrentMultipleDisposeCalls_WaitSafelyAndReleaseOnce()
    {
        var unregisterEntered = new ManualResetEventSlim(false);
        var allowUnregisterFinish = new ManualResetEventSlim(false);
        var backend = new FakeGameInputNativeBackend
        {
            OnUnregister = () =>
            {
                unregisterEntered.Set();
                allowUnregisterFinish.Wait(TimeSpan.FromSeconds(3));
            }
        };

        var source = new GameInputV4PhysicalCaptureSource(new Win32PnPDeviceEnumerator(), backend);
        source.EnsureInitialized();
        Assert.True(source.IsRuntimeAvailable);

        var d1 = Task.Run(() => source.Dispose());
        Assert.True(unregisterEntered.Wait(TimeSpan.FromSeconds(2)));

        var d2 = Task.Run(() => source.Dispose());
        Assert.False(d2.IsCompleted);

        allowUnregisterFinish.Set();
        var both = Task.WhenAll(d1, d2);
        Assert.Same(both, await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(3))));
        await both;

        Assert.Equal(2, backend.UnregisterCalls);
        Assert.Equal(1, backend.ReleaseCalls);
    }

    [Fact]
    public void A04_LateDisconnectForPreviousPointer_DoesNotAffectReconnectedDevice()
    {
        var registry = new GameInputDeviceRegistry(_ => { }, _ => { });
        var oldPtr = new IntPtr(0x111);
        var newPtr = new IntPtr(0x222);

        Assert.True(registry.OnDeviceConnected(oldPtr, BasicPad1, false));
        Assert.True(registry.OnDeviceConnected(newPtr, BasicPad1, false));

        var disconnected = registry.OnDeviceDisconnected(oldPtr, BasicPad1.InstanceId);
        Assert.False(disconnected);

        var entry = registry.GetEntriesSnapshot()[0];
        Assert.True(entry.IsConnected);
        Assert.Equal(newPtr, entry.DevicePtr);
    }

    [Fact]
    public void A04_DrainEvents_OnlyReturnsCurrentGenerationAndRejectsOlderTimestamps()
    {
        var registry = new GameInputDeviceRegistry(_ => { }, _ => { });
        var dev = new IntPtr(0x444);
        Assert.True(registry.OnDeviceConnected(dev, BasicPad1, false));
        var entry = registry.GetEntriesSnapshot()[0];
        Assert.True(registry.TryAcquireForRead(entry, out var snap));
        registry.EnsurePnPEnriched(entry, ref snap);

        var stateNew = new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral);
        var stateOld = new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral);

        Assert.True(registry.TryEnqueueReadingFromCallback(dev, 100, Stopwatch.GetTimestamp(), stateNew));
        Assert.False(registry.TryEnqueueReadingFromCallback(dev, 90, Stopwatch.GetTimestamp(), stateOld));

        var drained = new List<DeviceCaptureFrame>();
        Assert.Equal(0, registry.DrainCurrentGenerationEvents(entry, snap.ConnectionGeneration + 1, drained));
        Assert.Equal(1, registry.DrainCurrentGenerationEvents(entry, snap.ConnectionGeneration, drained));
        Assert.Single(drained);
        Assert.Equal(GamepadButtons.A, drained[0].State.Buttons);
    }

    [Fact]
    public async Task A02_PressedButtonFollowedByPersistentSubmitFailures_QuarantinesWithoutInfiniteRecreateAndRateLimitsLogs()
    {
        var source = new ScriptedSource();
        var resolver = new PnPDeviceIdentityResolver();
        var logger = new RecordingLogger();
        var pad1VirtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(Pad1).PersistentKey);
        var sink = new ControllableSink();
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(
            source,
            resolver,
            new DeterministicMappingEngine(),
            sink,
            metrics,
            logger,
            submitErrorLogCooldown: TimeSpan.FromMinutes(5));

        source.Frames = [new DeviceCaptureFrame(Pad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 1)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        sink.FailSubmitForId = pad1VirtualId;
        source.Frames = [new DeviceCaptureFrame(Pad1, GamepadState.Neutral, true, 2)];

        var f1 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        var f2 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        var f3 = await coordinator.ProcessOnceAsync(CancellationToken.None);
        var f4 = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.SubmitFailed, f1[0].Status);
        Assert.Equal(DeviceProcessingStatus.SubmitFailed, f2[0].Status);
        Assert.Equal(DeviceProcessingStatus.NeutralizeFailedRemoved, f3[0].Status);
        Assert.Equal(DeviceProcessingStatus.NeutralizeFailedRemoved, f4[0].Status);
        Assert.Equal(1, sink.CreatedCalls);
        Assert.Equal(1, sink.NeutralizeCalls);
        Assert.Equal(1, sink.RemoveCalls);
        Assert.Equal(2, logger.Entries.Count(e => e.EventName == "SubmitReportFailed"));
    }

    [Fact]
    public async Task A02_PersistentSubmitFailureOnPad1WithFailedRemove_CallsOnRouteFaultedAndKeepsPad2Running()
    {
        var source = new ScriptedSource();
        var resolver = new PnPDeviceIdentityResolver();
        var pad1VirtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(Pad1).PersistentKey);
        var pad2VirtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(Pad2).PersistentKey);
        var sink = new ControllableSink { FailSubmitForId = pad1VirtualId, FailRemoveForId = pad1VirtualId };
        string? faultedRoute = null;
        var coordinator = new RemappingCoordinator(
            source,
            resolver,
            new DeterministicMappingEngine(),
            sink,
            onRouteFaulted: (id, _) => faultedRoute = id);

        source.Frames =
        [
            new DeviceCaptureFrame(Pad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 1),
            new DeviceCaptureFrame(Pad2, new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral), true, 1)
        ];

        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        var third = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.NeutralizeFaulted, third[0].Status);
        Assert.Equal(DeviceProcessingStatus.Mapped, third[1].Status);
        Assert.Equal(pad1VirtualId, faultedRoute);
        Assert.Contains(sink.SubmittedStates, s => s.Id == pad2VirtualId && s.State.Buttons == GamepadButtons.B);
    }

    [Fact]
    public void A03_ExternalProbeResultParser_RejectsContradictoryGameInputAndPreventsSupervisedFalsePositive()
    {
        var giUnavailable = BuildSchemaV2Json(gameInputAvailable: false);
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, giUnavailable, string.Empty, 2).Verdict);

        var giMismatch = BuildSchemaV2Json(giConnected: 3, giVirtual: 2, giPhysical: 0, giOther: 0);
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(2, giMismatch, string.Empty, 2).Verdict);

        var giPhysicalLeakOnExit2 = BuildSchemaV2Json(
            scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
            verdict: "INCONCLUSIVE",
            exitCode: 2,
            giConnected: 2,
            giVirtual: 1,
            giPhysical: 1,
            rawEnumCount: 2,
            rawBlockedCount: 2);
        var leakResult = ExternalProbeResultParser.Parse(2, giPhysicalLeakOnExit2, string.Empty, 2);
        Assert.Equal(ProbeVerdict.Fail, leakResult.Verdict);
        Assert.False(leakResult.AllNonRawLayersIsolated);
        Assert.False(leakResult.RawInputAccessBlocked);

        var negativeCount = BuildSchemaV2Json(diCount: -1);
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, negativeCount, string.Empty, 2).Verdict);

        var wrongSchema = BuildSchemaV2Json(schemaVersion: 1);
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, wrongSchema, string.Empty, 2).Verdict);
    }

    [Fact]
    public async Task A03_GameModeOrchestrator_BlocksSupervisedWhenAllNonRawLayersNotIsolated()
    {
        var probe = new ExternalProbeResult(
            ProbeVerdict.Inconclusive,
            "Contradiction",
            Scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
            RawInputAccessBlocked: true,
            RawInputAccessLeakDetected: false,
            AllNonRawLayersIsolated: false);

        var result = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(probe),
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK")),
            CancellationToken.None,
            allowSupervisedRawInputPending: true);

        Assert.False(result.Success);
        Assert.NotEqual(OperationalMode.SupervisedDiagnosticActive, result.ResultingMode);
    }

    [Fact]
    public void Section4_ReadingNotFoundPersistingWithoutPriorError_ExpiresHeldButtonToNeutral()
    {
        var registry = new GameInputDeviceRegistry(
            _ => { },
            _ => { },
            errorExpiryDuration: TimeSpan.FromMilliseconds(250),
            readingNotFoundExpiryDuration: TimeSpan.FromMilliseconds(100));

        var dev = new IntPtr(0x555);
        Assert.True(registry.OnDeviceConnected(dev, BasicPad1, false));
        var entry = registry.GetEntriesSnapshot()[0];
        Assert.True(registry.TryAcquireForRead(entry, out var snap));
        registry.EnsurePnPEnriched(entry, ref snap);

        var t0 = Stopwatch.GetTimestamp();
        Assert.True(registry.TryCommitReading(entry, snap.ConnectionGeneration, 1, t0, new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral), out _));

        Assert.True(registry.TryHandleReadingNotFound(entry, snap.ConnectionGeneration, t0, out var initialIdle));
        Assert.Equal(CaptureReadStatus.Idle, initialIdle.ReadStatus);
        Assert.Equal(GamepadButtons.X, initialIdle.State.Buttons);

        var afterExpiry = t0 + Stopwatch.Frequency;
        Assert.True(registry.TryHandleReadingNotFound(entry, snap.ConnectionGeneration, afterExpiry, out var expired));
        Assert.Equal(CaptureReadStatus.PersistentError, expired.ReadStatus);
        Assert.Equal(GamepadState.Neutral, expired.State);
    }

    [Fact]
    public async Task Section4_LateHealthTelemetryFromTimedOutSession_DoesNotPolluteNewSession()
    {
        var oldEntered = new ManualResetEventSlim(false);
        var releaseOld = new ManualResetEventSlim(false);
        var newSessionTags = new List<string>();
        var errorReports = 0;

        using var reporter = new RateLimitedHealthReporter(
            TimeSpan.FromMilliseconds(15),
            async (tag, _) =>
            {
                if (tag == "session-old")
                {
                    oldEntered.Set();
                    await Task.Run(() => releaseOld.Wait(TimeSpan.FromSeconds(3)));
                    throw new InvalidOperationException("late-old-error");
                }

                lock (newSessionTags)
                {
                    newSessionTags.Add(tag);
                }
            },
            (_, _) => Interlocked.Increment(ref errorReports),
            TimeSpan.FromMinutes(5),
            TimeSpan.FromMilliseconds(50));

        await reporter.StartAsync("session-old");
        Assert.True(oldEntered.Wait(TimeSpan.FromSeconds(2)));

        await reporter.StartAsync("session-new");
        releaseOld.Set();
        await Task.Delay(60);
        await reporter.StopAsync();

        Assert.Equal(0, reporter.ErrorCount);
        Assert.Equal(0, errorReports);
        Assert.NotEmpty(newSessionTags);
        Assert.All(newSessionTags, t => Assert.Equal("session-new", t));
    }

    private static string BuildSchemaV2Json(
        int schemaVersion = 3,
        string scenario = "GAME_MODE",
        string verdict = "PASS",
        int exitCode = 0,
        int diCount = 2,
        bool gameInputAvailable = true,
        int giConnected = 2,
        int giPhysical = 0,
        int giVirtual = 2,
        int giOther = 0,
        int rawEnumCount = 0,
        int rawBlockedCount = 0) =>
        JsonSerializer.Serialize(new
        {
            SchemaVersion = schemaVersion,
            Scenario = scenario,
            Verdict = verdict,
            ExitCode = exitCode,
            ExpectedRoutes = 2,
            ExpectedMode = "game",
            ExpectedPhysicalKeysMatched = true,
            ObservedPhysicalKeys = new[] { "loc:p1", "loc:p2" },
            ExpectedVirtualIdsMatched = true,
            ForeignVirtualCount = 0,
            TopologyStable = true,
            ObservedVirtualInstanceIds = new[] { "virt:1", "virt:2" },
            ConnectedXInputCount = 2,
            DirectInputControllerCount = diCount,
            WinMmJoystickCount = 2,
            GameInputAvailable = gameInputAvailable,
            GameInputConnectedCount = giConnected,
            GameInputPhysicalCount = giPhysical,
            GameInputVirtualCount = giVirtual,
            GameInputOtherCount = giOther,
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
            RawInputPhysicalCount = rawEnumCount,
            RawInputAccessiblePhysicalCount = 0,
            RawInputBlockedPhysicalCount = rawBlockedCount,
            RawInputNotFoundPhysicalCount = 0,
            RawInputOtherErrorCount = 0,
            HasIdentityOverlap = false
        });

    private sealed class FakeViGEmClient : IViGEmClientAdapter
    {
        public List<FakeViGEmController> Controllers { get; } = [];

        public IViGEmXbox360Controller CreateXbox360Controller()
        {
            var ctrl = new FakeViGEmController();
            Controllers.Add(ctrl);
            return ctrl;
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeViGEmController : IViGEmXbox360Controller
    {
        public int RemainingDisconnectFailures { get; set; }

        public bool IsDisconnected { get; private set; }

        public void Connect()
        {
        }

        public void Disconnect()
        {
            if (RemainingDisconnectFailures > 0)
            {
                RemainingDisconnectFailures--;
                throw new InvalidOperationException("Simulated native ViGEm disconnect failure");
            }

            IsDisconnected = true;
        }

        public void ApplyAndSubmit(GamepadState state)
        {
        }
    }

    private sealed class FakeGameInputNativeBackend : IGameInputNativeBackend
    {
        public Action? OnRegisterReading { get; set; }

        public Action? OnUnregister { get; set; }

        public int InitializeCalls { get; private set; }

        public int UnregisterCalls { get; private set; }

        public int ReleaseCalls { get; private set; }

        public bool IsSupported => true;

        public int Initialize(out IntPtr gameInput)
        {
            InitializeCalls++;
            gameInput = new IntPtr(0x1000);
            return 0;
        }

        public void SetFocusPolicy(IntPtr gameInput)
        {
        }

        public int RegisterDeviceCallback(IntPtr gameInput, uint kindMask, IntPtr callbackPtr, out ulong token)
        {
            token = 101;
            return 0;
        }

        public int RegisterReadingCallback(IntPtr gameInput, uint kindMask, IntPtr callbackPtr, out ulong token)
        {
            OnRegisterReading?.Invoke();
            token = 202;
            return 0;
        }

        public void UnregisterCallback(IntPtr gameInput, ulong token)
        {
            Interlocked.Increment(ref _unregisterCalls);
            OnUnregister?.Invoke();
            UnregisterCalls = Volatile.Read(ref _unregisterCalls);
        }

        private int _unregisterCalls;

        public void AddRef(IntPtr comObject)
        {
        }

        public void Release(IntPtr comObject)
        {
            Interlocked.Increment(ref _releaseCalls);
            ReleaseCalls = Volatile.Read(ref _releaseCalls);
        }

        private int _releaseCalls;

        public int GetCurrentReading(IntPtr gameInput, uint kindMask, IntPtr devicePtr, out IntPtr reading)
        {
            reading = IntPtr.Zero;
            return unchecked((int)0x838A0003);
        }

        public bool TryReadGamepadState(IntPtr reading, out GamepadState state, out ulong timestamp)
        {
            state = GamepadState.Neutral;
            timestamp = 0;
            return false;
        }

        public IntPtr GetReadingDevice(IntPtr reading) => IntPtr.Zero;

        public DeviceDescriptor BuildBasicDescriptor(IntPtr device, out int deviceFamily)
        {
            deviceFamily = 0;
            return BasicPad1;
        }

        public string ReadDevicePnpPath(IntPtr device) => BasicPad1.DevicePath;
    }

    private sealed class ScriptedSource : IInputCaptureSource
    {
        public IReadOnlyList<DeviceCaptureFrame> Frames { get; set; } = [];

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Frames);
    }

    private sealed class ControllableSink : IVirtualGamepadSink
    {
        public string? FailSubmitForId { get; set; }

        public string? FailRemoveForId { get; set; }

        public int CreatedCalls { get; private set; }

        public int NeutralizeCalls { get; private set; }

        public int RemoveCalls { get; private set; }

        public List<(string Id, GamepadState State)> SubmittedStates { get; } = [];

        public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            CreatedCalls++;
            return Task.CompletedTask;
        }

        public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken)
        {
            if (FailSubmitForId is not null && string.Equals(logicalDeviceId, FailSubmitForId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated submit failure");
            }

            SubmittedStates.Add((logicalDeviceId, state));
            return Task.CompletedTask;
        }

        public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            NeutralizeCalls++;
            return Task.CompletedTask;
        }

        public Task NeutralizeAllAsync(CancellationToken cancellationToken) =>
            NeutralizeAsync("*", cancellationToken);

        public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            RemoveCalls++;
            if (FailRemoveForId is not null && string.Equals(logicalDeviceId, FailRemoveForId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated remove failure");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger : IStructuredLogger
    {
        public List<StructuredLogEntry> Entries { get; } = [];

        public string SessionId => "test";

        public string LogsDirectory => string.Empty;

        public string CurrentFilePath => string.Empty;

        public StructuredLogLevel MinimumLevel { get; set; } = StructuredLogLevel.Trace;

        public bool IsRemapTraceEnabled { get; set; }

        public long WrittenCount => Entries.Count;

        public long DroppedCount => 0;

        public void Log(
            StructuredLogLevel level,
            string category,
            string eventName,
            string message,
            double durationMs = 0,
            string? physicalIdentity = null,
            string? virtualIdentity = null,
            string? profileId = null,
            string? result = null,
            string? detailsJson = null)
        {
            lock (Entries)
            {
                Entries.Add(new StructuredLogEntry(DateTimeOffset.UtcNow, SessionId, level, category, eventName, message, durationMs, physicalIdentity, virtualIdentity, profileId, result, detailsJson));
            }
        }

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<string> ExportDiagnosticBundleAsync(string destinationPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(destinationPath);

        public Task<string> ExportDiagnosticBundleAsync(string destinationPath, DiagnosticExportContext? context, CancellationToken cancellationToken = default) =>
            Task.FromResult(destinationPath);

        public Task<int> ClearHistoricalLogsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
