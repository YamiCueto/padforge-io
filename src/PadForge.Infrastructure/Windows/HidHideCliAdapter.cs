using System.Diagnostics;
using System.Text.Json;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;

namespace PadForge.Infrastructure.Windows;

public sealed class HidHideCliAdapter : IHidHideAdapter
{
    private const int MaxLogs = 128;

    private readonly HidHideInstallationDetector _detector;
    private readonly TimeSpan _commandTimeout;
    private readonly IStructuredLogger _logger;
    private readonly Queue<IsolationOperationLogEntry> _logs = new();
    private readonly object _logGate = new();

    public HidHideCliAdapter(
        HidHideInstallationDetector? detector = null,
        TimeSpan? commandTimeout = null,
        IStructuredLogger? logger = null)
    {
        _detector = detector ?? new HidHideInstallationDetector();
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(5);
        _logger = logger ?? NullStructuredLogger.Instance;
    }

    public IReadOnlyList<IsolationOperationLogEntry> RecentLogs
    {
        get
        {
            lock (_logGate)
            {
                return _logs.ToArray();
            }
        }
    }

    public HidHideInstallationInfo DetectInstallation() => _detector.Detect();

    public async Task<IsolationStateSnapshot> GetStateAsync(CancellationToken cancellationToken)
    {
        var cloakOut = await RunAsync(["--cloak-state"], cancellationToken).ConfigureAwait(false);
        var invOut = await RunAsync(["--inv-state"], cancellationToken).ConfigureAwait(false);
        var appOut = await RunAsync(["--app-list"], cancellationToken).ConfigureAwait(false);
        var devOut = await RunAsync(["--dev-list"], cancellationToken).ConfigureAwait(false);

        var cloakOn = cloakOut.Contains("--cloak-on", StringComparison.OrdinalIgnoreCase);
        var invOn = invOut.Contains("--inv-on", StringComparison.OrdinalIgnoreCase);
        var apps = ParseQuotedArgumentLines(appOut, "--app-reg");
        var devices = ParseQuotedArgumentLines(devOut, "--dev-hide");

        return new IsolationStateSnapshot(cloakOn, invOn, apps, devices, DateTimeOffset.UtcNow);
    }

    public async Task<IReadOnlyList<IsolationGamingDevice>> ListGamingDevicesAsync(CancellationToken cancellationToken)
    {
        var json = await RunAsync(["--dev-gaming"], cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var list = new List<IsolationGamingDevice>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var group in doc.RootElement.EnumerateArray())
        {
            var friendlyName = group.TryGetProperty("friendlyName", out var fn) ? fn.GetString() ?? string.Empty : string.Empty;
            if (!group.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var d in devices.EnumerateArray())
            {
                list.Add(new IsolationGamingDevice(
                    friendlyName,
                    d.TryGetProperty("deviceInstancePath", out var ip) ? ip.GetString() ?? string.Empty : string.Empty,
                    d.TryGetProperty("baseContainerDeviceInstancePath", out var bp) ? bp.GetString() ?? string.Empty : string.Empty,
                    d.TryGetProperty("present", out var pr) && pr.GetBoolean(),
                    d.TryGetProperty("gamingDevice", out var gd) && gd.GetBoolean(),
                    d.TryGetProperty("usage", out var u) ? u.GetString() ?? string.Empty : string.Empty));
            }
        }

        return list;
    }

    public async Task RegisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
    {
        ValidatePathArgument(executablePath, "executablePath");
        await RunAsync(["--app-reg", executablePath], cancellationToken).ConfigureAwait(false);
    }

    public async Task UnregisterApplicationAsync(string executablePath, CancellationToken cancellationToken)
    {
        ValidatePathArgument(executablePath, "executablePath");
        await RunAsync(["--app-unreg", executablePath], cancellationToken).ConfigureAwait(false);
    }

    public async Task HideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
    {
        ValidatePathArgument(deviceInstancePath, "deviceInstancePath");
        await RunAsync(["--dev-hide", deviceInstancePath], cancellationToken).ConfigureAwait(false);
    }

    public async Task UnhideDeviceAsync(string deviceInstancePath, CancellationToken cancellationToken)
    {
        ValidatePathArgument(deviceInstancePath, "deviceInstancePath");
        await RunAsync(["--dev-unhide", deviceInstancePath], cancellationToken).ConfigureAwait(false);
    }

    public async Task SetCloakingEnabledAsync(bool enabled, CancellationToken cancellationToken)
    {
        await RunAsync([enabled ? "--cloak-on" : "--cloak-off"], cancellationToken).ConfigureAwait(false);
    }

    public static IReadOnlyList<string> ParseQuotedArgumentLines(string output, string prefix)
    {
        var items = new List<string>();
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = line[prefix.Length..].Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(value))
            {
                items.Add(value);
            }
        }

        return items;
    }

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var info = _detector.Detect();
        if (!File.Exists(info.CliPath))
        {
            var entry = new IsolationOperationLogEntry(DateTimeOffset.UtcNow, string.Join(' ', arguments), -1, false, "HidHideCLI.exe no encontrado.");
            AddLog(entry);
            throw new FileNotFoundException("HidHideCLI.exe no encontrado.", info.CliPath);
        }

        var psi = new ProcessStartInfo
        {
            FileName = info.CliPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        var commandText = string.Join(' ', arguments);
        _logger.Log(
            StructuredLogLevel.Debug,
            "HidHide",
            "CliCommandStarted",
            commandText,
            detailsJson: JsonSerializer.Serialize(new { timeoutMs = (int)_commandTimeout.TotalMilliseconds }));

        var sw = Stopwatch.StartNew();
        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("No se pudo iniciar HidHideCLI.exe.");

        process.StandardInput.Close();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_commandTimeout);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            TryKill(process);
            var reason = cancellationToken.IsCancellationRequested ? "Cancelado por el usuario." : $"Timeout tras {_commandTimeout.TotalSeconds:F1} s.";
            AddLog(new IsolationOperationLogEntry(DateTimeOffset.UtcNow, commandText, -2, false, reason));
            _logger.Log(StructuredLogLevel.Error, "HidHide", "CliCommandAborted", $"{commandText}: {reason}", sw.Elapsed.TotalMilliseconds, result: "Aborted");
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new TimeoutException($"HidHideCLI.exe excedió el tiempo límite ({_commandTimeout.TotalSeconds:F1} s).");
        }

        sw.Stop();
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        var ok = process.ExitCode == 0;
        AddLog(new IsolationOperationLogEntry(
            DateTimeOffset.UtcNow,
            commandText,
            process.ExitCode,
            ok,
            ok ? "OK" : (string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim())));
        _logger.Log(
            ok ? StructuredLogLevel.Debug : StructuredLogLevel.Error,
            "HidHide",
            "CliCommandCompleted",
            $"{commandText} (exit={process.ExitCode})",
            sw.Elapsed.TotalMilliseconds,
            result: ok ? "OK" : "Error",
            detailsJson: ok ? null : JsonSerializer.Serialize(new { stdout = stdout.Trim(), stderr = stderr.Trim(), exitCode = process.ExitCode }));

        if (!ok)
        {
            throw new InvalidOperationException($"HidHideCLI falló (código {process.ExitCode}): {(string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim())}");
        }

        return stdout;
    }

    private static void ValidatePathArgument(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("El argumento no puede estar vacío.", paramName);
        }

        if (value.Contains('\0') || value.Contains('\r') || value.Contains('\n'))
        {
            throw new ArgumentException("El argumento contiene caracteres no permitidos.", paramName);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    private void AddLog(IsolationOperationLogEntry entry)
    {
        lock (_logGate)
        {
            if (_logs.Count >= MaxLogs)
            {
                _logs.Dequeue();
            }

            _logs.Enqueue(entry);
        }
    }
}
