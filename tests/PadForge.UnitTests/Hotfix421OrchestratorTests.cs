using PadForge.Application.Models;
using PadForge.Application.Services;

namespace PadForge.UnitTests;

public sealed class Hotfix421OrchestratorTests
{
    [Fact]
    public async Task FinalizeIsolationAsync_Pass_EnablesGameModeWithoutCleanup()
    {
        var cleanupCalled = false;
        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(new ExternalProbeResult(ProbeVerdict.Pass, "PASS")),
            () => false,
            _ =>
            {
                cleanupCalled = true;
                return Task.FromResult(CleanStop());
            },
            CancellationToken.None);

        Assert.True(res.Success);
        Assert.Equal(OperationalMode.GameModeActive, res.ResultingMode);
        Assert.True(res.IsGameModeActive);
        Assert.True(res.IsExternalIsolationVerified);
        Assert.False(cleanupCalled);
    }

    [Theory]
    [InlineData(ProbeVerdict.Fail, "FAIL")]
    [InlineData(ProbeVerdict.Inconclusive, "INCONCLUSIVE")]
    [InlineData(ProbeVerdict.Missing, "MISSING")]
    public async Task FinalizeIsolationAsync_NonPass_BlocksGameModeAndRunsCleanup(ProbeVerdict verdict, string expectedTag)
    {
        var cleanupCalled = false;
        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => Task.FromResult(new ExternalProbeResult(verdict, "detail")),
            () => false,
            _ =>
            {
                cleanupCalled = true;
                return Task.FromResult(CleanStop());
            },
            CancellationToken.None);

        Assert.False(res.Success);
        Assert.NotEqual(OperationalMode.GameModeActive, res.ResultingMode);
        Assert.False(res.IsGameModeActive);
        Assert.False(res.IsExternalIsolationVerified);
        Assert.True(cleanupCalled);
        Assert.Contains(expectedTag, res.Message);
    }

    [Fact]
    public async Task FinalizeIsolationAsync_ProbeTimeout_BlocksGameModeAndRunsCleanup()
    {
        var cleanupCalled = false;
        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) => throw new TimeoutException("timed out"),
            () => false,
            _ =>
            {
                cleanupCalled = true;
                return Task.FromResult(CleanStop());
            },
            CancellationToken.None);

        Assert.False(res.Success);
        Assert.False(res.IsGameModeActive);
        Assert.True(cleanupCalled);
        Assert.Contains("TIMEOUT", res.Message);
    }

    [Fact]
    public async Task FinalizeIsolationAsync_EmergencyDuringProbe_AbortsAndRunsCleanup()
    {
        var emergency = false;
        var cleanupCalled = false;
        var res = await GameModeOrchestrator.FinalizeIsolationAsync(
            2,
            (_, _) =>
            {
                emergency = true;
                return Task.FromResult(new ExternalProbeResult(ProbeVerdict.Pass, "PASS"));
            },
            () => emergency,
            _ =>
            {
                cleanupCalled = true;
                return Task.FromResult(CleanStop(isEmergency: true));
            },
            CancellationToken.None);

        Assert.False(res.Success);
        Assert.Equal(OperationalMode.EmergencyStopped, res.ResultingMode);
        Assert.False(res.IsGameModeActive);
        Assert.True(cleanupCalled);
        Assert.Contains("emergencia", res.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExecuteIndependentCleanupAsync_VirtualRemovalFailure_ReportsRemainingAndStillRestoresHidHide()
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
                return Task.FromResult(new IsolationSessionOutcome(true, false, "OK", null));
            },
            isEmergency: true);

        Assert.False(result.Succeeded);
        Assert.False(result.VirtualsRemovedSucceeded);
        Assert.True(result.HidHideRestoredSucceeded);
        Assert.True(hidHideRestored);
        Assert.Equal(1, result.RemainingVirtualCount);
        Assert.DoesNotContain("0 virtuales activos", result.SummaryMessage);
        Assert.Contains("1 mando virtual", result.SummaryMessage);
    }

    [Fact]
    public async Task ExecuteIndependentCleanupAsync_HidHideRestoreFailure_SetsRequiresRecovery()
    {
        var result = await GameModeOrchestrator.ExecuteIndependentCleanupAsync(
            stopRealEngine: true,
            hadIsolation: true,
            _ => Task.CompletedTask,
            _ => throw new InvalidOperationException("neutralize boom"),
            _ => Task.FromResult(0),
            _ => Task.FromResult(new IsolationSessionOutcome(false, true, "still hidden", null)),
            isEmergency: true);

        Assert.False(result.Succeeded);
        Assert.True(result.RequiresRecovery);
        Assert.False(result.NeutralizeSucceeded);
        Assert.False(result.HidHideRestoredSucceeded);
        Assert.Contains("falló neutralización", result.SummaryMessage);
        Assert.Contains("recuperación manual", result.SummaryMessage);
    }

    [Fact]
    public async Task ExecuteIndependentCleanupAsync_AllStagesSucceed_ReportsCleanEmergencyMessage()
    {
        var result = await GameModeOrchestrator.ExecuteIndependentCleanupAsync(
            stopRealEngine: true,
            hadIsolation: true,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            _ => Task.FromResult(0),
            _ => Task.FromResult(new IsolationSessionOutcome(true, false, "OK", null)),
            isEmergency: true);

        Assert.True(result.Succeeded);
        Assert.False(result.RequiresRecovery);
        Assert.Contains("0 virtuales activos", result.SummaryMessage);
        Assert.Contains("aislamiento restaurado", result.SummaryMessage);
    }

    private static StopOperationResult CleanStop(bool isEmergency = false) =>
        new(
            true,
            false,
            true,
            true,
            true,
            true,
            0,
            [],
            isEmergency ? "PARADA DE EMERGENCIA completada." : "Detención completada.");
}
