using System.Diagnostics;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;

namespace PadForge.UnitTests;

public sealed class EngineStabilizationTests
{
    private static readonly DeviceDescriptor PhysicalPad1 = new(
        @"USB\VID_045E&PID_028E\000000000001",
        @"USB\ROOT_HUB30\4&43afe80&0&0",
        "USB",
        "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
        "000000000001",
        "045E",
        "028E",
        "xusb22.inf",
        "Controller 1",
        0,
        "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}",
        [@"USB\ROOT_HUB30\4&43afe80&0&0"]);

    private static readonly DeviceDescriptor PhysicalPad2 = new(
        @"USB\VID_045E&PID_028E\5&230B0289&0&7",
        @"USB\ROOT_HUB30\4&43afe80&0&0",
        "USB",
        "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
        string.Empty,
        "045E",
        "028E",
        "xusb22.inf",
        "Controller 2",
        1,
        "{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}",
        [@"USB\ROOT_HUB30\4&43afe80&0&0"]);

    [Fact]
    public void EFootballProfile_SwapsOnlyXAndYAndPreservesAllOtherControls()
    {
        var profile = DefaultProfilesFactory.CreateSeedProfiles()
            .Single(p => p.ProfileId == DefaultProfilesFactory.EFootballExampleProfileId);
        var engine = new DeterministicMappingEngine();

        Assert.Equal(2, profile.ButtonRules.Count);
        Assert.Empty(profile.TriggerRules);

        Assert.Equal(GamepadButtons.Y, engine.Apply(new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral), profile).Buttons);
        Assert.Equal(GamepadButtons.X, engine.Apply(new GamepadState(GamepadButtons.Y, TriggerState.Neutral, ThumbstickState.Neutral), profile).Buttons);

        var unchanged = GamepadButtons.A | GamepadButtons.B | GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder
            | GamepadButtons.Start | GamepadButtons.Back | GamepadButtons.LeftThumb | GamepadButtons.RightThumb
            | GamepadButtons.DPadUp | GamepadButtons.DPadDown | GamepadButtons.DPadLeft | GamepadButtons.DPadRight;
        var sticks = new ThumbstickState(1234, -5678, 9012, -3456);
        var triggers = new TriggerState(180, 255);
        var output = engine.Apply(new GamepadState(unchanged, triggers, sticks), profile);

        Assert.Equal(unchanged, output.Buttons);
        Assert.Equal(triggers, output.Triggers);
        Assert.Equal(sticks, output.Thumbsticks);
    }

    [Fact]
    public async Task RemappingEngineService_RunsIndependentlyAndPreventsDuplicateStarts()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        using var engine = new RemappingEngineService(TimeSpan.FromMilliseconds(2));
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink, engine.Metrics);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, GamepadState.Neutral, true, Stopwatch.GetTimestamp())];

        await engine.StartAsync(coordinator);
        await engine.StartAsync(coordinator);
        await Task.Delay(120);

        var metrics = engine.GetMetricsSnapshot();
        Assert.Equal(EngineLifecycleState.Running, metrics.State);
        Assert.True(metrics.ProcessedCycles >= 3, $"Cycles={metrics.ProcessedCycles}, Errors={metrics.ErrorCount}, LastError={metrics.LastError}");
        Assert.NotEmpty(engine.CurrentSnapshot);

        await engine.EmergencyStopAsync();
        await engine.EmergencyStopAsync();

        Assert.Equal(EngineLifecycleState.Stopped, engine.State);
        Assert.Empty(engine.CurrentSnapshot);
    }

    [Fact]
    public async Task RemappingCoordinator_PreservesRapidPressAndReleaseOrder()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);
        var now = Stopwatch.GetTimestamp();

        source.NextFrames =
        [
            new DeviceCaptureFrame(PhysicalPad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, now),
            new DeviceCaptureFrame(PhysicalPad1, new GamepadState(GamepadButtons.A | GamepadButtons.B, new TriggerState(255, 255), ThumbstickState.Neutral), true, now + 1),
            new DeviceCaptureFrame(PhysicalPad1, GamepadState.Neutral, true, now + 2)
        ];

        var snapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(3, snapshots.Count);
        Assert.Equal(3, sink.SubmittedStates.Count);
        Assert.Equal(GamepadButtons.A, sink.SubmittedStates[0].State.Buttons);
        Assert.Equal(GamepadButtons.A | GamepadButtons.B, sink.SubmittedStates[1].State.Buttons);
        Assert.Equal((byte)255, sink.SubmittedStates[1].State.Triggers.Left);
        Assert.Equal((byte)255, sink.SubmittedStates[1].State.Triggers.Right);
        Assert.Equal(GamepadButtons.None, sink.SubmittedStates[2].State.Buttons);
    }

    [Fact]
    public async Task RemappingCoordinator_HoldsButtonOnIdleAndNeutralizesOnPersistentErrorUntilRecovered()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink, metrics);
        var held = new GamepadState(GamepadButtons.A, new TriggerState(200, 100), ThumbstickState.Neutral);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, held, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Valid)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, held, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Idle)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(0, sink.NeutralizeCalls);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, held, true, Stopwatch.GetTimestamp(), CaptureReadStatus.TransientError, "glitch", -1)];
        var transient = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.TransientErrorHeld, transient[0].Status);
        Assert.Equal(0, sink.NeutralizeCalls);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, GamepadState.Neutral, true, Stopwatch.GetTimestamp(), CaptureReadStatus.PersistentError, "lost", -2)];
        var persistent = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.ErrorNeutralized, persistent[0].Status);
        Assert.Equal(1, sink.NeutralizeCalls);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, held, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Idle)];
        var stillWaiting = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.ErrorNeutralized, stillWaiting[0].Status);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, held, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Recovered)];
        var recovered = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.Mapped, recovered[0].Status);
        Assert.Equal(GamepadButtons.A, recovered[0].OutputState.Buttons);
    }

    [Fact]
    public async Task RemappingCoordinator_RetriesFailedNeutralizationAndMarksOnlyAfterSuccess()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink { NeutralizeFailuresRemaining = 2 };
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink, metrics);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral), true, Stopwatch.GetTimestamp())];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, GamepadState.Neutral, false, Stopwatch.GetTimestamp(), CaptureReadStatus.Disconnected)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(3, sink.NeutralizeAttempts);
        Assert.Equal(1, sink.NeutralizeCalls);
        var snap = metrics.GetSnapshot(EngineLifecycleState.Running);
        Assert.Equal(2, snap.NeutralizeFailures);
        Assert.Equal(2, snap.RetryCount);
    }

    [Fact]
    public async Task RemappingCoordinator_NeutralizeAllPropagatesCancellationWithoutMarkingNeutralized()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink { ThrowCancellationOnNeutralize = true };
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, Stopwatch.GetTimestamp())];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        await Assert.ThrowsAsync<OperationCanceledException>(() => coordinator.NeutralizeAllAsync(CancellationToken.None));

        sink.ThrowCancellationOnNeutralize = false;
        await coordinator.NeutralizeAllAsync(CancellationToken.None);
        Assert.Equal(1, sink.NeutralizeCalls);
    }

    [Fact]
    public async Task RemappingCoordinator_SupportsTwoIndependentDevicesProfileSwapAndOwnedVirtualExclusion()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        var resolver = new PnPDeviceIdentityResolver();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        var key1 = resolver.Resolve(PhysicalPad1).PersistentKey;
        var key2 = resolver.Resolve(PhysicalPad2).PersistentKey;
        coordinator.RegisterOwnedVirtualDevice(key2);
        coordinator.SetProfile(new MappingProfile("p1", "Swap X/Y", key1, [new ButtonMappingRule(GamepadButtons.X, GamepadButtons.Y)], []));

        source.NextFrames =
        [
            new DeviceCaptureFrame(PhysicalPad1, new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral), true, Stopwatch.GetTimestamp()),
            new DeviceCaptureFrame(PhysicalPad2, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, Stopwatch.GetTimestamp())
        ];

        var blocked = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.Mapped, blocked[0].Status);
        Assert.Equal(GamepadButtons.Y, blocked[0].OutputState.Buttons);
        Assert.Equal(DeviceProcessingStatus.IgnoredVirtual, blocked[1].Status);

        coordinator.UnregisterOwnedVirtualDevice(key2);
        coordinator.SetProfile(new MappingProfile("p1-live", "Swap X/B", key1, [new ButtonMappingRule(GamepadButtons.X, GamepadButtons.B)], []));
        coordinator.SetProfile(new MappingProfile("p2", "Swap A/Y", key2, [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.Y)], []));

        var live = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(GamepadButtons.B, live[0].OutputState.Buttons);
        Assert.Equal(GamepadButtons.Y, live[1].OutputState.Buttons);
    }

    [Fact]
    public async Task RemappingCoordinator_InternalPipelineMeetsLatencyTargets()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink, metrics);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, new GamepadState(GamepadButtons.A, new TriggerState(128, 255), ThumbstickState.Neutral), true, Stopwatch.GetTimestamp())];
        for (var i = 0; i < 500; i++)
        {
            await coordinator.ProcessOnceAsync(CancellationToken.None);
        }

        var snap = metrics.GetSnapshot(EngineLifecycleState.Running);
        Assert.True(snap.TotalInternal.P95Ms < 5.0, $"Expected P95 < 5 ms, got {snap.TotalInternal.P95Ms:F3} ms");
        Assert.True(snap.TotalInternal.P99Ms < 10.0, $"Expected P99 < 10 ms, got {snap.TotalInternal.P99Ms:F3} ms");
    }

    [Fact]
    public async Task RemappingCoordinator_SkipsRedundantSubmitWhenStateUnchanged()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, GamepadState.Neutral, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Idle)];
        for (var i = 0; i < 10; i++)
        {
            await coordinator.ProcessOnceAsync(CancellationToken.None);
        }

        Assert.Single(sink.SubmittedStates);

        var pressedA = new GamepadState(GamepadButtons.A, new TriggerState(128, 0), ThumbstickState.Neutral);
        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, pressedA, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Valid)];
        for (var i = 0; i < 10; i++)
        {
            await coordinator.ProcessOnceAsync(CancellationToken.None);
        }

        Assert.Equal(2, sink.SubmittedStates.Count);

        var pressedB = new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral);
        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, pressedB, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Valid)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(3, sink.SubmittedStates.Count);

        await coordinator.NeutralizeAllAsync(CancellationToken.None);
        Assert.Equal(1, sink.NeutralizeCalls);

        await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(4, sink.SubmittedStates.Count);
        Assert.Equal(GamepadButtons.B, sink.SubmittedStates[^1].State.Buttons);
    }

    [Fact]
    public async Task RemappingCoordinator_RetriesSubmitAfterTransientSubmitFailure()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink { SubmitFailuresRemaining = 1 };
        var metrics = new EngineMetrics();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink, metrics);
        var pressedX = new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral);

        source.NextFrames = [new DeviceCaptureFrame(PhysicalPad1, pressedX, true, Stopwatch.GetTimestamp(), CaptureReadStatus.Valid)];

        var first = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.SubmitFailed, first[0].Status);
        Assert.Empty(sink.SubmittedStates);

        var second = await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(DeviceProcessingStatus.Mapped, second[0].Status);
        Assert.Single(sink.SubmittedStates);
        Assert.Equal(GamepadButtons.X, sink.SubmittedStates[0].State.Buttons);
        var snap = metrics.GetSnapshot(EngineLifecycleState.Running);
        Assert.Equal(1, snap.SubmitErrors);
        Assert.Equal(1, snap.EffectiveSubmits);
    }

    [Fact]
    public async Task RemappingCoordinator_TwoPadsDeduplicateIndependently()
    {
        var source = new ScriptedCaptureSource();
        var sink = new RecordingVirtualSink();
        var resolver = new PnPDeviceIdentityResolver();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        var state1 = new GamepadState(GamepadButtons.None, TriggerState.Neutral, ThumbstickState.Neutral);
        var state2A = new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral);
        var state2B = new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral);

        source.NextFrames =
        [
            new DeviceCaptureFrame(PhysicalPad1, state1, true, 1),
            new DeviceCaptureFrame(PhysicalPad2, state1, true, 1)
        ];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.NextFrames =
        [
            new DeviceCaptureFrame(PhysicalPad1, state1, true, 2),
            new DeviceCaptureFrame(PhysicalPad2, state2A, true, 2)
        ];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.NextFrames =
        [
            new DeviceCaptureFrame(PhysicalPad1, state1, true, 3),
            new DeviceCaptureFrame(PhysicalPad2, state2B, true, 3)
        ];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        var id1 = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(PhysicalPad1).PersistentKey);
        var id2 = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(PhysicalPad2).PersistentKey);

        Assert.Equal(1, sink.SubmittedStates.Count(s => s.Id == id1));
        Assert.Equal(3, sink.SubmittedStates.Count(s => s.Id == id2));
    }

    [Fact]
    public void SnapshotPublisher_ReplacesImmutableArraySafely()
    {
        var publisher = new SnapshotPublisher();
        var list = new List<DevicePipelineSnapshot>
        {
            new(new DeviceIdentity("k1", DeviceIdentityKeyKind.LocationPath, DeviceOrigin.Physical, "id1", "Pad 1"), GamepadState.Neutral, GamepadState.Neutral, true, DeviceProcessingStatus.Mapped, "p1", 1)
        };

        publisher.Publish(list);
        list.Clear();

        Assert.Single(publisher.Current);
        Assert.Equal(1, publisher.Version);
    }

    private sealed class ScriptedCaptureSource : IInputCaptureSource
    {
        public IReadOnlyList<DeviceCaptureFrame> NextFrames { get; set; } = [];

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(NextFrames);
        }
    }

    private sealed class RecordingVirtualSink : IVirtualGamepadSink
    {
        public List<(string Id, GamepadState State)> SubmittedStates { get; } = [];

        public int NeutralizeFailuresRemaining { get; set; }

        public int SubmitFailuresRemaining { get; set; }

        public bool ThrowCancellationOnNeutralize { get; set; }

        public int NeutralizeAttempts { get; private set; }

        public int NeutralizeCalls { get; private set; }

        public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken)
        {
            if (SubmitFailuresRemaining > 0)
            {
                SubmitFailuresRemaining--;
                throw new InvalidOperationException("Simulated submit fault");
            }

            SubmittedStates.Add((logicalDeviceId, state));
            return Task.CompletedTask;
        }

        public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
        {
            NeutralizeAttempts++;
            if (ThrowCancellationOnNeutralize)
            {
                throw new OperationCanceledException("Simulated cancel");
            }

            if (NeutralizeFailuresRemaining > 0)
            {
                NeutralizeFailuresRemaining--;
                throw new InvalidOperationException("Simulated neutralize fault");
            }

            NeutralizeCalls++;
            return Task.CompletedTask;
        }

        public Task NeutralizeAllAsync(CancellationToken cancellationToken) =>
            NeutralizeAsync("*", cancellationToken);

        public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
