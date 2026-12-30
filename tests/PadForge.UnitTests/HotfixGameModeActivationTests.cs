using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;

namespace PadForge.UnitTests;

public sealed class HotfixGameModeActivationTests
{
    [Fact]
    public async Task RawInputEnumOnly_WithoutSupervisedOptIn_ReturnsActivationBlockedInconclusive_AndRunsCleanup()
    {
        var cleanupCalled = false;
        var probe = new ExternalProbeResult(
            ProbeVerdict.Inconclusive,
            "RawInput enumera 2 nodos físicos pero acceso bloqueado (Win32=5).",
            Scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
            RawInputAccessBlocked: true,
            RawInputAccessLeakDetected: false,
            AllNonRawLayersIsolated: true);

        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(probe),
            () => false,
            _ =>
            {
                cleanupCalled = true;
                return Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK"));
            },
            CancellationToken.None,
            allowSupervisedRawInputPending: false);

        Assert.False(res.Success);
        Assert.Equal(OperationalMode.ActivationBlockedInconclusive, res.ResultingMode);
        Assert.False(res.IsGameModeActive);
        Assert.False(res.IsExternalIsolationVerified);
        Assert.True(cleanupCalled);
        Assert.Contains("Diagnóstico supervisado", res.Message);
    }

    [Fact]
    public async Task RawInputAccessLeak_EvenWithSupervisedOptIn_BlocksAndReturnsFaulted()
    {
        var cleanupCalled = false;
        var leakProbe = new ExternalProbeResult(
            ProbeVerdict.Inconclusive,
            "Fuga detectada en RawInput.",
            Scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
            RawInputAccessBlocked: false,
            RawInputAccessLeakDetected: true);

        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(leakProbe),
            () => false,
            _ =>
            {
                cleanupCalled = true;
                return Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK"));
            },
            CancellationToken.None,
            allowSupervisedRawInputPending: true);

        Assert.False(res.Success);
        Assert.Equal(OperationalMode.Faulted, res.ResultingMode);
        Assert.False(res.IsGameModeActive);
        Assert.True(cleanupCalled);
    }

    [Fact]
    public async Task RawInputEnumOnly_WithSupervisedOptIn_StartsSupervisedWithoutClaimingPass()
    {
        var probe = new ExternalProbeResult(
            ProbeVerdict.Inconclusive,
            "RawInput enumera 2 nodos físicos pero acceso bloqueado (Win32=5).",
            Scenario: "GAME_MODE_RAWINPUT_ENUM_VISIBLE",
            RawInputAccessBlocked: true,
            RawInputAccessLeakDetected: false,
            AllNonRawLayersIsolated: true);

        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(probe),
            () => false,
            _ => Task.FromResult(new StopOperationResult(true, false, true, true, true, true, 0, [], "OK")),
            CancellationToken.None,
            allowSupervisedRawInputPending: true);

        Assert.True(res.Success);
        Assert.Equal(OperationalMode.SupervisedDiagnosticActive, res.ResultingMode);
        Assert.False(res.IsGameModeActive);
        Assert.False(res.IsExternalIsolationVerified);
    }

    [Fact]
    public async Task SimulatedInputCaptureSource_UsesSyntheticNonCollidingIdentities()
    {
        var sim = new SimulatedInputCaptureSource();
        var resolver = new PnPDeviceIdentityResolver();
        var frames = await sim.ReadFramesAsync(CancellationToken.None);

        Assert.Equal(2, frames.Count);
        foreach (var frame in frames)
        {
            Assert.DoesNotContain("PCIROOT(80)", frame.Descriptor.LocationPath, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("000000000001", frame.Descriptor.InstanceId, StringComparison.OrdinalIgnoreCase);
            var id = resolver.Resolve(frame.Descriptor);
            Assert.Equal(DeviceOrigin.Physical, id.Origin);
            Assert.Contains("SIM", id.PersistentKey, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void OperationalStatusInfo_DifferentiatesAllUiStates()
    {
        var preview = OperationalStatusInfo.For(OperationalMode.Preview);
        var starting = OperationalStatusInfo.For(OperationalMode.Starting);
        var game = OperationalStatusInfo.For(OperationalMode.GameModeActive);
        var supervised = OperationalStatusInfo.For(OperationalMode.SupervisedDiagnosticActive);
        var blocked = OperationalStatusInfo.For(OperationalMode.ActivationBlockedInconclusive);
        var faulted = OperationalStatusInfo.For(OperationalMode.Faulted);

        Assert.Equal(OperationalTone.Accent, preview.Tone);
        Assert.Equal(OperationalTone.Accent, starting.Tone);
        Assert.Equal(OperationalTone.Success, game.Tone);
        Assert.Equal(OperationalTone.Warning, supervised.Tone);
        Assert.Equal(OperationalTone.Warning, blocked.Tone);
        Assert.Equal(OperationalTone.Error, faulted.Tone);
        Assert.NotEqual(supervised.Title, game.Title);
        Assert.NotEqual(blocked.Title, faulted.Title);
    }
}
