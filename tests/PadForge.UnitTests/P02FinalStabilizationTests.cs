using System.Diagnostics;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Windows;

namespace PadForge.UnitTests;

public sealed class P02FinalStabilizationTests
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
    public async Task Engine_BlockedLoopExceedingTimeout_RemainsFaultedKeepsTaskAndBlocksRestart()
    {
        var entered = new ManualResetEventSlim(false);
        var releaseLoop = new ManualResetEventSlim(false);
        var source = new BlockingCaptureSource(entered, releaseLoop);
        var sink = new NoOpSink();
        var engine = new RemappingEngineService(TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(80));
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);

        await engine.StartAsync(coordinator);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));

        await Assert.ThrowsAsync<TimeoutException>(() => engine.StopAsync());

        Assert.Equal(EngineLifecycleState.Faulted, engine.State);
        Assert.True(engine.HasActiveLoopTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(coordinator));

        var cleanupResult = await GameModeOrchestrator.ExecuteIndependentCleanupAsync(
            stopRealEngine: true,
            hadIsolation: false,
            ct => engine.StopAsync(true, ct),
            _ => Task.CompletedTask,
            _ => Task.FromResult(0),
            _ => Task.FromResult(new IsolationSessionOutcome(true, false, "OK", null)),
            isEmergency: true);

        Assert.False(cleanupResult.EngineStoppedSucceeded);
        Assert.True(cleanupResult.RequiresRecovery);

        releaseLoop.Set();
        await engine.StopAsync();
        Assert.Equal(EngineLifecycleState.Stopped, engine.State);
        Assert.False(engine.HasActiveLoopTask);

        engine.Dispose();
    }

    [Fact]
    public async Task ViGEmSink_BlockedNativeSubmit_SeparatesCancelVsTimeoutAndKeepsOtherControllerUnblocked()
    {
        var fakeClient = new FakeViGEmClient();
        using var sink = new ViGEmVirtualGamepadSink(() => fakeClient, maxDisconnectAttempts: 1, operationLockTimeout: TimeSpan.FromMilliseconds(80));

        await sink.EnsureCreatedAsync("virtual:p1", CancellationToken.None);
        await sink.EnsureCreatedAsync("virtual:p2", CancellationToken.None);

        var entered = new ManualResetEventSlim(false);
        var releaseSubmit = new ManualResetEventSlim(false);
        fakeClient.Controllers[0].BlockNextSubmit(entered, releaseSubmit);

        var stuckTask = Task.Run(() => sink.SubmitAsync("virtual:p1", new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), CancellationToken.None));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));

        using (var canceledCts = new CancellationTokenSource())
        {
            canceledCts.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                sink.SubmitAsync("virtual:p1", GamepadState.Neutral, canceledCts.Token));
        }

        await Assert.ThrowsAsync<TimeoutException>(() =>
            sink.SubmitAsync("virtual:p1", GamepadState.Neutral, CancellationToken.None));
        Assert.True(sink.OperationTimeoutCount >= 1);

        await sink.SubmitAsync("virtual:p2", new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral), CancellationToken.None);
        Assert.Equal(1, fakeClient.Controllers[1].SubmittedCount);

        await Assert.ThrowsAsync<TimeoutException>(() => sink.RemoveAsync("virtual:p1", CancellationToken.None));
        Assert.Contains("virtual:p1", sink.ActiveDeviceIds);
        Assert.Contains("virtual:p1", sink.FaultedDeviceIds);

        releaseSubmit.Set();
        await stuckTask;

        await sink.RemoveAsync("virtual:p1", CancellationToken.None);
        Assert.DoesNotContain("virtual:p1", sink.ActiveDeviceIds);
    }

    [Fact]
    public async Task GameInput_NativeCleanupFailure_SignalsCompletionRetainsResourcesAndRecovers()
    {
        var backend = new FaultableGameInputBackend { RemainingUnregisterFailures = 2 };
        var source = new GameInputV4PhysicalCaptureSource(new Win32PnPDeviceEnumerator(), backend);

        source.EnsureInitialized();
        Assert.True(source.IsRuntimeAvailable);

        var d1 = Task.Run(() => source.Dispose());
        var d2 = Task.Run(() => source.Dispose());
        var both = Task.WhenAll(d1, d2);
        Assert.Same(both, await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(2))));
        await both;

        Assert.False(source.IsRuntimeAvailable);
        Assert.True(source.HasRetainedNativeResources);
        Assert.True(source.HasUnregisteredCallbacksRemaining);
        Assert.Equal(0, backend.ReleaseCalls);
        Assert.NotEmpty(source.CleanupErrors);

        Assert.True(source.TryRecoverRetainedResources());
        Assert.False(source.HasRetainedNativeResources);
        Assert.False(source.HasUnregisteredCallbacksRemaining);
        Assert.Equal(1, backend.ReleaseCalls);
    }

    [Fact]
    public async Task GameInput_LateInitializationAfterDispose_NeverPublishesAvailable()
    {
        var beforeCommit = new ManualResetEventSlim(false);
        var allowCommit = new ManualResetEventSlim(false);
        var backend = new FaultableGameInputBackend
        {
            OnRegisterReading = () =>
            {
                beforeCommit.Set();
                allowCommit.Wait(TimeSpan.FromSeconds(3));
            }
        };

        var source = new GameInputV4PhysicalCaptureSource(new Win32PnPDeviceEnumerator(), backend);
        var initTask = Task.Run(() => source.EnsureInitialized());
        Assert.True(beforeCommit.Wait(TimeSpan.FromSeconds(2)));

        var disposeTask = Task.Run(() => source.Dispose());
        allowCommit.Set();

        var both = Task.WhenAll(initTask, disposeTask);
        Assert.Same(both, await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(3))));
        await both;

        Assert.False(source.IsRuntimeAvailable);
        Assert.False(source.IsReadingCallbackActive);
        Assert.Equal(1, backend.ReleaseCalls);
    }

    [Fact]
    public async Task RouteFaultRecovery_ResidualVirtualTriggersTeardownAndRecoveryRequired_OffEngineThread()
    {
        var teardownCalled = false;
        OperationalMode? observedMode = null;

        using var recovery = new RouteFaultRecoveryCoordinator(
            (_, _) => Task.FromResult(false),
            () => ["virtual:p2"],
            _ =>
            {
                teardownCalled = true;
                return Task.FromResult(new StopOperationResult(false, true, true, true, false, true, 1, ["residual"], "INCOMPLETA"));
            },
            (mode, _) => observedMode = mode);

        recovery.ScheduleRecovery("virtual:p1", "Disconnect failed");
        var pending = recovery.ActiveRecoveryTask;
        Assert.NotNull(pending);
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(teardownCalled);
        Assert.Equal(OperationalMode.RecoveryRequired, observedMode);
    }

    [Fact]
    public async Task RouteFaultRecovery_RemovedFaultedVirtualWithHealthyRoute_PreservesHealthySession()
    {
        var teardownCalled = false;
        OperationalMode? observedMode = null;

        using var recovery = new RouteFaultRecoveryCoordinator(
            (_, _) => Task.FromResult(true),
            () => ["virtual:p2"],
            _ =>
            {
                teardownCalled = true;
                return Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK"));
            },
            (mode, _) => observedMode = mode);

        recovery.ScheduleRecovery("virtual:p1", "Removed cleanly");
        var pending = recovery.ActiveRecoveryTask;
        Assert.NotNull(pending);
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(teardownCalled);
        Assert.Null(observedMode);
        Assert.Empty(recovery.FaultedVirtualIds);
    }

    [Fact]
    public void IsolationProbe_ForeignVirtualMatchingExpectedCount_ReturnsInconclusiveAndBlocksSupervised()
    {
        var eval = IsolationProbeEvaluator.Evaluate(new ProbeEvaluationInput(
            "game",
            2,
            ["loc:p1", "loc:p2"],
            2,
            2,
            null,
            2,
            null,
            true,
            2,
            0,
            2,
            0,
            true,
            false,
            0,
            0,
            0,
            0,
            0,
            [
                new ProbeHidInterfaceObservation(DeviceOrigin.Physical, "HID\\P1", "loc:p1", @"\\?\P1", "USB\\P1", ProbeHandleOpenKind.AccessDenied, 5, "Denied"),
                new ProbeHidInterfaceObservation(DeviceOrigin.Physical, "HID\\P2", "loc:p2", @"\\?\P2", "USB\\P2", ProbeHandleOpenKind.AccessDenied, 5, "Denied"),
                new ProbeHidInterfaceObservation(DeviceOrigin.VirtualKnown, "HID\\V_OWNED_1", string.Empty, @"\\?\V1", "USB\\V1", ProbeHandleOpenKind.Opened, 0, "OK"),
                new ProbeHidInterfaceObservation(DeviceOrigin.VirtualKnown, "HID\\V_FOREIGN", string.Empty, @"\\?\VF", "USB\\VF", ProbeHandleOpenKind.Opened, 0, "OK")
            ],
            ExpectedVirtualInstanceIds: ["HID\\V_OWNED_1", "HID\\V_OWNED_2"],
            TopologyStable: true));

        Assert.Equal("INCONCLUSIVE_VIRTUAL_IDENTITY_MISMATCH", eval.Scenario);
        Assert.Equal("INCONCLUSIVE", eval.Verdict);
        Assert.False(eval.ExpectedVirtualIdsMatched);
        Assert.Equal(1, eval.ForeignVirtualCount);

        var parsed = ExternalProbeResultParser.Parse(
            2,
            BuildSchemaV3Json(
                scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
                verdict: "INCONCLUSIVE",
                exitCode: 2,
                rawEnumCount: 2,
                rawBlockedCount: 2,
                observedVirtuals: ["HID\\V_OWNED_1", "HID\\V_FOREIGN"],
                foreignVirtualCount: 1,
                expectedVirtualsMatched: false),
            string.Empty,
            2,
            "game",
            ["loc:p1", "loc:p2"],
            ["HID\\V_OWNED_1", "HID\\V_OWNED_2"]);

        Assert.Equal(ProbeVerdict.Inconclusive, parsed.Verdict);
        Assert.False(parsed.AllNonRawLayersIsolated);
        Assert.False(parsed.RawInputAccessBlocked);
    }

    [Fact]
    public void IsolationProbe_DefaultsAndIncompleteEvidence_AreFailClosed()
    {
        var defaultProbe = new ExternalProbeResult(ProbeVerdict.Inconclusive, "pending");
        Assert.False(defaultProbe.AllNonRawLayersIsolated);

        var unstableEval = IsolationProbeEvaluator.Evaluate(new ProbeEvaluationInput(
            "game",
            1,
            ["loc:p1"],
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
                new ProbeHidInterfaceObservation(DeviceOrigin.Physical, "HID\\P1", "loc:p1", @"\\?\P1", "USB\\P1", ProbeHandleOpenKind.AccessDenied, 5, "Denied"),
                new ProbeHidInterfaceObservation(DeviceOrigin.VirtualKnown, "HID\\V1", string.Empty, @"\\?\V1", "USB\\V1", ProbeHandleOpenKind.Opened, 0, "OK")
            ],
            ExpectedVirtualInstanceIds: ["HID\\V1"],
            TopologyStable: false));

        Assert.Equal("INCONCLUSIVE_UNSTABLE_TOPOLOGY", unstableEval.Scenario);
        Assert.Equal("INCONCLUSIVE", unstableEval.Verdict);

        var unstableJson = BuildSchemaV3Json(topologyStable: false);
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, unstableJson, string.Empty, 2).Verdict);

        var oldSchemaJson = BuildSchemaV3Json(schemaVersion: 2);
        Assert.Equal(ProbeVerdict.Inconclusive, ExternalProbeResultParser.Parse(0, oldSchemaJson, string.Empty, 2).Verdict);
    }

    [Fact]
    public async Task TopologyStability_SequenceA_B_B_ReturnsUnstable()
    {
        var sequenceABB = new Queue<string>(["B", "B"]);
        var resultABB = await IsolationProbeEvaluator.VerifyTopologyStabilityAsync(
            "A",
            () => Task.FromResult(sequenceABB.Dequeue()),
            confirmationChecks: 2);
        Assert.False(resultABB.Stable);
        Assert.Equal(1, resultABB.Checks);

        var sequenceAAB = new Queue<string>(["A", "B"]);
        var resultAAB = await IsolationProbeEvaluator.VerifyTopologyStabilityAsync(
            "A",
            () => Task.FromResult(sequenceAAB.Dequeue()),
            confirmationChecks: 2);
        Assert.False(resultAAB.Stable);
        Assert.Equal(2, resultAAB.Checks);

        var sequenceAAA = new Queue<string>(["A", "A"]);
        var resultAAA = await IsolationProbeEvaluator.VerifyTopologyStabilityAsync(
            "A",
            () => Task.FromResult(sequenceAAA.Dequeue()),
            confirmationChecks: 2);
        Assert.True(resultAAA.Stable);
        Assert.Equal(2, resultAAA.Checks);
    }

    [Fact]
    public async Task RouteFaultRecovery_StaleRecoveryFromPreviousSession_DoesNotMutateNewSession()
    {
        var oldEntered = new ManualResetEventSlim(false);
        var allowOldFinish = new ManualResetEventSlim(false);
        var teardownCalls = 0;
        var transitions = new List<OperationalMode>();

        using var recovery = new RouteFaultRecoveryCoordinator(
            async (_, _) =>
            {
                oldEntered.Set();
                await Task.Run(() => allowOldFinish.Wait(TimeSpan.FromSeconds(3)));
                return false;
            },
            () => [],
            _ =>
            {
                Interlocked.Increment(ref teardownCalls);
                return Task.FromResult(new StopOperationResult(false, true, true, true, false, true, 1, ["residual"], "INCOMPLETA"));
            },
            (mode, _) =>
            {
                lock (transitions)
                {
                    transitions.Add(mode);
                }
            });

        var gen1 = recovery.BeginSession();
        recovery.ScheduleRecovery("virtual:old", "Old fault", gen1);
        var pendingOld = recovery.ActiveRecoveryTask;
        Assert.NotNull(pendingOld);
        Assert.True(oldEntered.Wait(TimeSpan.FromSeconds(2)));

        var gen2 = recovery.BeginSession();
        Assert.True(gen2 > gen1);

        recovery.ScheduleRecovery("virtual:old-late", "Late fault", gen1);
        Assert.Empty(recovery.FaultedVirtualIds);

        allowOldFinish.Set();
        await pendingOld.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, teardownCalls);
        Assert.Empty(transitions);
        Assert.Empty(recovery.FaultedVirtualIds);
    }

    private static string BuildSchemaV3Json(
        int schemaVersion = 3,
        string scenario = "GAME_MODE",
        string verdict = "PASS",
        int exitCode = 0,
        int rawEnumCount = 0,
        int rawBlockedCount = 0,
        string[]? observedVirtuals = null,
        int foreignVirtualCount = 0,
        bool expectedVirtualsMatched = true,
        bool topologyStable = true) =>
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
            ExpectedVirtualIdsMatched = expectedVirtualsMatched,
            ForeignVirtualCount = foreignVirtualCount,
            TopologyStable = topologyStable,
            ObservedVirtualInstanceIds = observedVirtuals ?? ["HID\\V_OWNED_1", "HID\\V_OWNED_2"],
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
            RawInputPhysicalCount = rawEnumCount,
            RawInputAccessiblePhysicalCount = 0,
            RawInputBlockedPhysicalCount = rawBlockedCount,
            RawInputNotFoundPhysicalCount = 0,
            RawInputOtherErrorCount = 0,
            HasIdentityOverlap = false
        });

    private sealed class BlockingCaptureSource(ManualResetEventSlim entered, ManualResetEventSlim release) : IInputCaptureSource
    {
        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken)
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>([new DeviceCaptureFrame(Pad1, GamepadState.Neutral, true, 1)]);
        }
    }

    private sealed class NoOpSink : IVirtualGamepadSink
    {
        public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task NeutralizeAllAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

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
        private ManualResetEventSlim? _blockEntered;
        private ManualResetEventSlim? _blockRelease;

        public int SubmittedCount { get; private set; }

        public void BlockNextSubmit(ManualResetEventSlim entered, ManualResetEventSlim release)
        {
            _blockEntered = entered;
            _blockRelease = release;
        }

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void ApplyAndSubmit(GamepadState state)
        {
            var entered = Interlocked.Exchange(ref _blockEntered, null);
            var release = Interlocked.Exchange(ref _blockRelease, null);
            if (entered is not null && release is not null)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(5));
                return;
            }

            if (state != GamepadState.Neutral)
            {
                SubmittedCount++;
            }
        }
    }

    private sealed class FaultableGameInputBackend : IGameInputNativeBackend
    {
        private int _releaseCalls;

        public Action? OnRegisterReading { get; set; }

        public int RemainingUnregisterFailures { get; set; }

        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

        public bool IsSupported => true;

        public int Initialize(out IntPtr gameInput)
        {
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
            if (RemainingUnregisterFailures > 0)
            {
                RemainingUnregisterFailures--;
                throw new InvalidOperationException("Simulated unregister failure");
            }
        }

        public void AddRef(IntPtr comObject)
        {
        }

        public void Release(IntPtr comObject)
        {
            Interlocked.Increment(ref _releaseCalls);
        }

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
}
