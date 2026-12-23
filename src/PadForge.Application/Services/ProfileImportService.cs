using System.Text.Json;
using System.Text.Json.Serialization;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public static class ProfileImportService
{
    public const int MaxProfileJsonBytes = 256 * 1024;

    private static readonly JsonSerializerOptions StrictJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static ProfileImportValidationResult ValidateJson(
        string json,
        IReadOnlyList<MappingProfile> existingProfiles)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("El archivo JSON está vacío.");
        }

        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxProfileJsonBytes)
        {
            return Fail($"El archivo excede el límite permitido ({MaxProfileJsonBytes / 1024} KB).");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return Fail($"JSON malformado: {ex.Message}");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Fail("El JSON de perfil debe ser un objeto en la raíz.");
            }
        }

        MappingProfile? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<MappingProfile>(json, StrictJsonOptions);
        }
        catch (JsonException ex)
        {
            return Fail($"Error de estructura o valor de enumeración inválido: {ex.Message}");
        }

        if (parsed is null)
        {
            return Fail("No se pudo deserializar el perfil.");
        }

        var rawId = parsed.ProfileId?.Trim() ?? string.Empty;
        var rawName = parsed.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawId) || string.IsNullOrWhiteSpace(rawName))
        {
            return Fail("Los campos 'profileId' y 'name' son obligatorios.");
        }

        if (rawId.Contains('/') || rawId.Contains('\\') || rawId.Contains("..", StringComparison.Ordinal)
            || rawId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return Fail($"El identificador '{rawId}' contiene caracteres no permitidos.");
        }

        var safeButtons = parsed.ButtonRules ?? [];
        var safeTriggers = parsed.TriggerRules ?? [];
        var normalized = parsed with
        {
            ProfileId = rawId,
            Name = rawName,
            TargetDeviceKey = parsed.TargetDeviceKey ?? string.Empty,
            ButtonRules = safeButtons,
            TriggerRules = safeTriggers
        };

        var seenBtnSources = new HashSet<GamepadButtons>();
        foreach (var rule in normalized.ButtonRules)
        {
            if (rule.Source == GamepadButtons.None || rule.Target == GamepadButtons.None)
            {
                return Fail("Las reglas de botones no pueden contener valores vacíos (None).");
            }

            if (!Enum.IsDefined(rule.Source) || !Enum.IsDefined(rule.Target))
            {
                return Fail($"Regla de botón inválida: {rule.Source} -> {rule.Target}.");
            }

            if (!seenBtnSources.Add(rule.Source))
            {
                return Fail($"Regla duplicada para el botón de entrada '{rule.Source}'.");
            }
        }

        var seenTrigSources = new HashSet<TriggerSource>();
        foreach (var rule in normalized.TriggerRules)
        {
            if (!Enum.IsDefined(rule.Source) || !Enum.IsDefined(rule.Target))
            {
                return Fail($"Regla de gatillo inválida: {rule.Source} -> {rule.Target}.");
            }

            if (!seenTrigSources.Add(rule.Source))
            {
                return Fail($"Regla duplicada para el gatillo de entrada '{rule.Source}'.");
            }
        }

        var validation = ProfileValidator.Validate(normalized);
        if (!validation.IsValid)
        {
            return Fail(string.Join(" ", validation.Errors));
        }

        var existing = existingProfiles.FirstOrDefault(p => string.Equals(p.ProfileId, rawId, StringComparison.OrdinalIgnoreCase));
        var ruleParts = new List<string>();
        foreach (var b in normalized.ButtonRules)
        {
            ruleParts.Add($"{b.Source} → {b.Target}");
        }

        foreach (var t in normalized.TriggerRules)
        {
            ruleParts.Add($"{t.Source} → {t.Target} (≥{t.ActivationThreshold})");
        }

        var summary = ruleParts.Count == 0
            ? "Sin reglas (1:1)."
            : string.Join(", ", ruleParts);

        return new ProfileImportValidationResult(
            true,
            normalized,
            string.Empty,
            existing is not null,
            existing?.Name,
            summary);
    }

    public static string BuildCopyProfileId(string baseId, IReadOnlyList<MappingProfile> existingProfiles)
    {
        var existingIds = new HashSet<string>(existingProfiles.Select(p => p.ProfileId), StringComparer.OrdinalIgnoreCase);
        var candidate = $"{baseId}-copia";
        var counter = 2;
        while (existingIds.Contains(candidate))
        {
            candidate = $"{baseId}-copia-{counter}";
            counter++;
        }

        return candidate;
    }

    private static ProfileImportValidationResult Fail(string message) =>
        new(false, null, message, false, null, string.Empty);
}
