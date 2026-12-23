using PadForge.Application.Contracts;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class NullStructuredLogger : IStructuredLogger
{
    public static NullStructuredLogger Instance { get; } = new();

    public string SessionId => "noop";

    public string LogsDirectory => string.Empty;

    public StructuredLogLevel MinimumLevel { get; set; } = StructuredLogLevel.Information;

    public bool IsRemapTraceEnabled { get; set; }

    public long WrittenCount => 0;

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
    }

    public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<string> ExportDiagnosticBundleAsync(string destinationPath, CancellationToken cancellationToken = default) =>
        Task.FromResult(destinationPath);

    public Task<int> ClearHistoricalLogsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
}
