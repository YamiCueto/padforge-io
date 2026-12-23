using PadForge.Application.Models;

namespace PadForge.Application.Contracts;

public interface IStructuredLogger
{
    string SessionId { get; }

    string LogsDirectory { get; }

    StructuredLogLevel MinimumLevel { get; set; }

    bool IsRemapTraceEnabled { get; set; }

    long WrittenCount { get; }

    long DroppedCount { get; }

    void Log(
        StructuredLogLevel level,
        string category,
        string eventName,
        string message,
        double durationMs = 0,
        string? physicalIdentity = null,
        string? virtualIdentity = null,
        string? profileId = null,
        string? result = null,
        string? detailsJson = null);

    Task FlushAsync(CancellationToken cancellationToken = default);

    Task<string> ExportDiagnosticBundleAsync(string destinationPath, CancellationToken cancellationToken = default);

    Task<string> ExportDiagnosticBundleAsync(string destinationPath, DiagnosticExportContext? context, CancellationToken cancellationToken = default) =>
        ExportDiagnosticBundleAsync(destinationPath, cancellationToken);

    Task<int> ClearHistoricalLogsAsync(CancellationToken cancellationToken = default);
}
