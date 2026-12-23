namespace PadForge.Application.Models;

public enum StructuredLogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5
}

public sealed record StructuredLogEntry(
    DateTimeOffset TimestampUtc,
    string SessionId,
    StructuredLogLevel Level,
    string Category,
    string EventName,
    string Message,
    double DurationMs = 0,
    string? PhysicalIdentity = null,
    string? VirtualIdentity = null,
    string? ProfileId = null,
    string? Result = null,
    string? DetailsJson = null);

public sealed record LoggingOptions(
    StructuredLogLevel MinimumLevel = StructuredLogLevel.Information,
    bool RemapTraceEnabled = false,
    long MaxFileSizeBytes = 5 * 1024 * 1024,
    int MaxRetainedFiles = 10,
    int RetentionDays = 14,
    int QueueCapacity = 4096);
