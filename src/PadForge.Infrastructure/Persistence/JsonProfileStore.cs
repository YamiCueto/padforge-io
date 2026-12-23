using System.Text.Json;
using System.Text.Json.Serialization;
using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Infrastructure.Persistence;

public sealed class JsonProfileStore : IProfileStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _directoryPath;

    public JsonProfileStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _directoryPath = Path.GetFullPath(directoryPath);
    }

    public string DirectoryPath => _directoryPath;

    public async Task SaveAsync(MappingProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Directory.CreateDirectory(_directoryPath);

        var filePath = GetValidatedPath(profile.ProfileId);
        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, profile, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, filePath, overwrite: true);
    }

    public string? CreateBackup(string profileId)
    {
        var filePath = GetValidatedPath(profileId);
        if (!File.Exists(filePath))
        {
            return null;
        }

        var backupDir = Path.Combine(_directoryPath, "backups");
        Directory.CreateDirectory(backupDir);
        var backupPath = Path.Combine(backupDir, $"{profileId}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.json.bak");
        File.Copy(filePath, backupPath, overwrite: true);
        return backupPath;
    }

    public void RestoreBackup(string profileId, string backupPath)
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
        {
            return;
        }

        var filePath = GetValidatedPath(profileId);
        var tempPath = $"{filePath}.{Guid.NewGuid():N}.restore.tmp";
        File.Copy(backupPath, tempPath, overwrite: true);
        File.Move(tempPath, filePath, overwrite: true);
    }

    public async Task<MappingProfile?> LoadAsync(string profileId, CancellationToken cancellationToken)
    {
        var filePath = GetValidatedPath(profileId);
        if (!File.Exists(filePath))
        {
            return null;
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<MappingProfile>(stream, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MappingProfile>> ListAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_directoryPath))
        {
            return [];
        }

        var profiles = new List<MappingProfile>();
        foreach (var file in Directory.EnumerateFiles(_directoryPath, "*.json"))
        {
            try
            {
                await using var stream = File.OpenRead(file);
                var profile = await JsonSerializer.DeserializeAsync<MappingProfile>(
                    stream,
                    SerializerOptions,
                    cancellationToken).ConfigureAwait(false);
                if (profile is not null && !string.IsNullOrWhiteSpace(profile.ProfileId))
                {
                    profiles.Add(profile);
                }
            }
            catch (JsonException)
            {
            }
        }

        return profiles;
    }

    public Task DeleteAsync(string profileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var filePath = GetValidatedPath(profileId);
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        return Task.CompletedTask;
    }

    public async Task ExportToFileAsync(MappingProfile profile, string filePath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        await using var stream = File.Create(filePath);
        await JsonSerializer.SerializeAsync(stream, profile, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<MappingProfile?> ImportFromFileAsync(string filePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            return null;
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<MappingProfile>(stream, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    private string GetValidatedPath(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)
            || profileId.Contains('/')
            || profileId.Contains('\\')
            || profileId.Contains("..", StringComparison.Ordinal)
            || profileId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Profile identifier contains invalid characters.", nameof(profileId));
        }

        var fullPath = Path.GetFullPath(Path.Combine(_directoryPath, $"{profileId}.json"));
        var directoryWithSeparator = _directoryPath.EndsWith(Path.DirectorySeparatorChar)
            ? _directoryPath
            : _directoryPath + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(directoryWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Profile path resolves outside the configured directory.", nameof(profileId));
        }

        return fullPath;
    }
}
