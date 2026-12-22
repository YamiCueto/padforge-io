using System.Text.Json;
using System.Text.Json.Serialization;
using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Infrastructure.Persistence;

public sealed class JsonDevicePreferencesStore : IDevicePreferencesStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;

    public JsonDevicePreferencesStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task<IReadOnlyList<DevicePreferences>> LoadAllAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        try
        {
            await using var stream = File.OpenRead(_filePath);
            var list = await JsonSerializer.DeserializeAsync<List<DevicePreferences>>(
                stream,
                SerializerOptions,
                cancellationToken).ConfigureAwait(false);
            return list ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public async Task SaveAllAsync(IReadOnlyList<DevicePreferences> preferences, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var stream = File.Create(_filePath);
        await JsonSerializer.SerializeAsync(stream, preferences, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
    }
}
