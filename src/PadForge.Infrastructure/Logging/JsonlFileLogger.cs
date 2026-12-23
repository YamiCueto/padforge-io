using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using PadForge.Application.Contracts;
using PadForge.Application.Models;

namespace PadForge.Infrastructure.Logging;

public sealed class JsonlFileLogger : IStructuredLogger, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly LoggingOptions _options;
    private readonly Channel<StructuredLogEntry> _channel;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writerTask;
    private readonly object _fileGate = new();
    private StreamWriter? _writer;
    private string _currentFilePath = string.Empty;
    private long _currentFileBytes;
    private int _partIndex;
    private int _minimumLevel;
    private int _remapTraceEnabled;
    private long _writtenCount;
    private long _droppedCount;
    private long _pendingCount;
    private long _lastReportedDropped;
    private bool _disposed;

    public JsonlFileLogger(string? logsDirectory = null, LoggingOptions? options = null, string? sessionId = null)
    {
        _options = options ?? new LoggingOptions();
        SessionId = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N")[..12] : sessionId;
        LogsDirectory = logsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PADFORGE-IO",
            "logs");
        _minimumLevel = (int)_options.MinimumLevel;
        _remapTraceEnabled = _options.RemapTraceEnabled ? 1 : 0;

        Directory.CreateDirectory(LogsDirectory);
        ApplyRetention();
        OpenNewFile();

        _channel = Channel.CreateBounded<StructuredLogEntry>(new BoundedChannelOptions(Math.Max(16, _options.QueueCapacity))
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });

        _writerTask = Task.Factory.StartNew(ProcessLoopAsync, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
    }

    public string SessionId { get; }

    public string LogsDirectory { get; }

    public string CurrentFilePath
    {
        get
        {
            lock (_fileGate)
            {
                return _currentFilePath;
            }
        }
    }

    public StructuredLogLevel MinimumLevel
    {
        get => (StructuredLogLevel)Volatile.Read(ref _minimumLevel);
        set => Volatile.Write(ref _minimumLevel, (int)value);
    }

    public bool IsRemapTraceEnabled
    {
        get => Volatile.Read(ref _remapTraceEnabled) != 0;
        set => Volatile.Write(ref _remapTraceEnabled, value ? 1 : 0);
    }

    public long WrittenCount => Interlocked.Read(ref _writtenCount);

    public long DroppedCount => Interlocked.Read(ref _droppedCount);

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
        if (_disposed || (int)level < Volatile.Read(ref _minimumLevel))
        {
            return;
        }

        var entry = new StructuredLogEntry(
            DateTimeOffset.UtcNow,
            SessionId,
            level,
            category,
            eventName,
            message,
            durationMs,
            physicalIdentity,
            virtualIdentity,
            profileId,
            result,
            detailsJson);

        Interlocked.Increment(ref _pendingCount);
        if (!_channel.Writer.TryWrite(entry))
        {
            Interlocked.Decrement(ref _pendingCount);
            Interlocked.Increment(ref _droppedCount);
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while ((Interlocked.Read(ref _pendingCount) > 0 || _channel.Reader.Count > 0)
            && DateTimeOffset.UtcNow < deadline
            && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }

        lock (_fileGate)
        {
            _writer?.Flush();
        }
    }

    public Task<string> ExportDiagnosticBundleAsync(string destinationPath, CancellationToken cancellationToken = default) =>
        ExportDiagnosticBundleAsync(destinationPath, null, cancellationToken);

    public async Task<string> ExportDiagnosticBundleAsync(
        string destinationPath,
        DiagnosticExportContext? context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        await FlushAsync(cancellationToken).ConfigureAwait(false);

        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(destinationPath))
        {
            File.Delete(destinationPath);
        }

        var anonymize = context?.AnonymizeIdentities == true;
        var tempCopyDir = Path.Combine(Path.GetTempPath(), $"padforge-diag-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCopyDir);
        try
        {
            lock (_fileGate)
            {
                _writer?.Flush();
            }

            foreach (var file in Directory.GetFiles(LogsDirectory, "*.jsonl"))
            {
                var dest = Path.Combine(tempCopyDir, Path.GetFileName(file));
                using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(src, Encoding.UTF8);
                var raw = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                var content = anonymize ? AnonymizeJsonlContent(raw) : raw;
                await File.WriteAllTextAsync(dest, content, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            }

            var meta = new
            {
                exportedUtc = DateTimeOffset.UtcNow,
                sessionId = SessionId,
                writtenCount = WrittenCount,
                droppedCount = DroppedCount,
                minimumLevel = MinimumLevel.ToString(),
                remapTraceEnabled = IsRemapTraceEnabled,
                anonymizedIdentities = anonymize,
                appVersion = context?.AppVersion ?? typeof(JsonlFileLogger).Assembly.GetName().Version?.ToString() ?? "unknown",
                dotNetVersion = context?.DotNetVersion ?? Environment.Version.ToString(),
                osVersion = context?.OsVersion ?? Environment.OSVersion.VersionString,
                operationalMode = context?.OperationalMode ?? "Unknown",
                hidHideSummary = context?.HidHideSummary ?? "N/A",
                activeProfiles = context?.ActiveProfiles ?? [],
                engineMetricsSummary = context?.EngineMetricsSummary ?? "N/A"
            };
            await File.WriteAllTextAsync(
                Path.Combine(tempCopyDir, "summary.json"),
                JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
                cancellationToken).ConfigureAwait(false);

            ZipFile.CreateFromDirectory(tempCopyDir, destinationPath);
            return destinationPath;
        }
        finally
        {
            if (Directory.Exists(tempCopyDir))
            {
                Directory.Delete(tempCopyDir, recursive: true);
            }
        }
    }

    private static string AnonymizeJsonlContent(string raw)
    {
        var lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder(raw.Length);
        var idPattern = new Regex(@"(?:virtual:)?(?:loc:[^""\\,}\s]+|serial:[^""\\,}\s]+|(?:USB|HID|ROOT|VHF)\\\\?[^""\s,}\]]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (var line in lines)
        {
            try
            {
                var scrubbed = idPattern.Replace(line, m => HashToken(m.Value));
                sb.AppendLine(scrubbed);
            }
            catch
            {
                sb.AppendLine(line);
            }
        }

        return sb.ToString();
    }

    private static string HashToken(string value)
    {
        var isVirtual = value.StartsWith("virtual:", StringComparison.OrdinalIgnoreCase);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant()));
        var hex = Convert.ToHexString(bytes)[..10].ToLowerInvariant();
        return isVirtual ? $"virtual:anon-{hex}" : $"anon-{hex}";
    }

    public Task<int> ClearHistoricalLogsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var deleted = 0;
        var activeName = Path.GetFileName(CurrentFilePath);

        foreach (var file in Directory.GetFiles(LogsDirectory, "*.jsonl"))
        {
            if (string.Equals(Path.GetFileName(file), activeName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                File.Delete(file);
                deleted++;
            }
            catch
            {
            }
        }

        Log(StructuredLogLevel.Information, "Logging", "HistoricalCleared", $"Registros históricos eliminados: {deleted}.");
        return Task.FromResult(deleted);
    }

    private async Task ProcessLoopAsync()
    {
        var reader = _channel.Reader;
        try
        {
            while (await reader.WaitToReadAsync(_cts.Token).ConfigureAwait(false))
            {
                while (reader.TryRead(out var entry))
                {
                    WriteEntry(entry);
                    Interlocked.Decrement(ref _pendingCount);
                }

                ReportDropsIfNeeded();

                lock (_fileGate)
                {
                    _writer?.Flush();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            while (reader.TryRead(out var remaining))
            {
                WriteEntry(remaining);
                Interlocked.Decrement(ref _pendingCount);
            }

            ReportDropsIfNeeded();
            lock (_fileGate)
            {
                _writer?.Flush();
            }
        }
    }

    private void WriteEntry(StructuredLogEntry entry)
    {
        var json = JsonSerializer.Serialize(entry, JsonOptions);
        var byteCount = System.Text.Encoding.UTF8.GetByteCount(json) + Environment.NewLine.Length;

        lock (_fileGate)
        {
            if (_currentFileBytes + byteCount > _options.MaxFileSizeBytes)
            {
                OpenNewFile();
                ApplyRetention();
            }

            _writer?.WriteLine(json);
            _currentFileBytes += byteCount;
        }

        Interlocked.Increment(ref _writtenCount);
    }

    private void ReportDropsIfNeeded()
    {
        var total = Interlocked.Read(ref _droppedCount);
        var previous = Interlocked.Read(ref _lastReportedDropped);
        if (total <= previous)
        {
            return;
        }

        Interlocked.Exchange(ref _lastReportedDropped, total);
        var delta = total - previous;
        var warning = new StructuredLogEntry(
            DateTimeOffset.UtcNow,
            SessionId,
            StructuredLogLevel.Warning,
            "Logging",
            "LogQueueSaturated",
            $"Se descartaron {delta} eventos de registro por saturación (total acumulado: {total}).",
            Result: "Dropped");
        WriteEntry(warning);
    }

    private void OpenNewFile()
    {
        _writer?.Dispose();
        _partIndex++;
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
        var suffix = _partIndex == 1 ? string.Empty : $"-p{_partIndex}";
        _currentFilePath = Path.Combine(LogsDirectory, $"padforge-{stamp}-{SessionId}{suffix}.jsonl");
        var stream = new FileStream(_currentFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream);
        _currentFileBytes = stream.Length;
    }

    private void ApplyRetention()
    {
        var files = new DirectoryInfo(LogsDirectory)
            .GetFiles("*.jsonl")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToArray();

        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, _options.RetentionDays));
        for (var i = 0; i < files.Length; i++)
        {
            var f = files[i];
            if (string.Equals(f.FullName, _currentFilePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i >= _options.MaxRetainedFiles || f.LastWriteTimeUtc < cutoff.UtcDateTime)
            {
                try
                {
                    f.Delete();
                }
                catch
                {
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _channel.Writer.TryComplete();
        _cts.Cancel();
        try
        {
            _writerTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
        }

        lock (_fileGate)
        {
            _writer?.Dispose();
            _writer = null;
        }

        _cts.Dispose();
    }
}
