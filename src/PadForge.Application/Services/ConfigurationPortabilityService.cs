using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Application.Services;

public static class ConfigurationPortabilityService
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxBundleBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string SerializeBundle(
        IReadOnlyList<MappingProfile> profiles,
        IReadOnlyList<DevicePreferences> assignments,
        PortableAppPreferences appPreferences,
        string appVersion,
        bool includePhysicalKeys)
    {
        var sanitizedProfiles = profiles
            .Select(p => p with { TargetDeviceKey = includePhysicalKeys ? p.TargetDeviceKey : string.Empty })
            .ToArray();

        var sanitizedAssignments = assignments
            .Select(a => new PortableDeviceAssignment(
                a.CustomName,
                a.VisualLayout,
                a.AssignedProfileId,
                includePhysicalKeys ? a.PersistentKey : null))
            .ToArray();

        var bundle = new PortableConfigurationBundle(
            CurrentSchemaVersion,
            DateTimeOffset.UtcNow,
            appVersion,
            sanitizedProfiles,
            sanitizedAssignments,
            appPreferences);

        return JsonSerializer.Serialize(bundle, JsonOptions);
    }

    public static PortableConfigValidationResult ValidateAndParse(
        string json,
        IReadOnlyList<MappingProfile> existingProfiles)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("El archivo de configuración está vacío.");
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxBundleBytes)
        {
            return Fail($"El archivo excede el límite máximo ({MaxBundleBytes / 1024} KB).");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return Fail($"JSON de configuración malformado: {ex.Message}");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Fail("La raíz de la configuración debe ser un objeto JSON.");
            }

            if (!doc.RootElement.TryGetProperty("schemaVersion", out var versionProp)
                || versionProp.ValueKind != JsonValueKind.Number
                || !versionProp.TryGetInt32(out var version))
            {
                return Fail("Falta el campo numérico obligatorio 'schemaVersion'.");
            }

            if (version != CurrentSchemaVersion)
            {
                return Fail($"Versión de esquema no compatible: {version} (soportada: {CurrentSchemaVersion}).");
            }
        }

        PortableConfigurationBundle? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<PortableConfigurationBundle>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Fail($"Error deserializando configuración: {ex.Message}");
        }

        if (parsed is null)
        {
            return Fail("Configuración vacía o inválida.");
        }

        var validatedProfiles = new List<MappingProfile>();
        var conflictCount = 0;
        var seenProfileIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingIds = new HashSet<string>(existingProfiles.Select(p => p.ProfileId), StringComparer.OrdinalIgnoreCase);

        foreach (var profile in parsed.Profiles ?? [])
        {
            var singleJson = JsonSerializer.Serialize(profile, JsonOptions);
            var check = ProfileImportService.ValidateJson(singleJson, existingProfiles);
            if (!check.IsValid || check.Profile is null)
            {
                return Fail($"Perfil inválido en el paquete ('{profile.ProfileId}'): {check.ErrorMessage}");
            }

            if (!seenProfileIds.Add(check.Profile.ProfileId))
            {
                return Fail($"Perfil duplicado dentro del paquete: '{check.Profile.ProfileId}'.");
            }

            if (existingIds.Contains(check.Profile.ProfileId))
            {
                conflictCount++;
            }

            validatedProfiles.Add(check.Profile);
        }

        var skippedPrivate = 0;
        var cleanAssignments = new List<PortableDeviceAssignment>();
        foreach (var a in parsed.DeviceAssignments ?? [])
        {
            var key = a.OptionalPhysicalKey;
            if (!string.IsNullOrWhiteSpace(key) && LooksLikeAbsolutePath(key))
            {
                key = null;
                skippedPrivate++;
            }

            cleanAssignments.Add(a with { OptionalPhysicalKey = key });
        }

        var prefs = parsed.Preferences ?? new PortableAppPreferences(ControllerLayoutId.Xbox360, 33, false, "Ctrl+Shift+F12", "Ctrl+Alt+Shift+F10", "Simulated");
        var clampedInterval = Math.Clamp(prefs.UiRefreshIntervalMs, 16, 100);
        var normalizedPrefs = prefs with { UiRefreshIntervalMs = clampedInterval };

        var normalizedBundle = parsed with
        {
            Profiles = validatedProfiles,
            DeviceAssignments = cleanAssignments,
            Preferences = normalizedPrefs
        };

        var summary = $"{validatedProfiles.Count} perfil(es), {cleanAssignments.Count} asignación(es), {conflictCount} conflicto(s) con perfiles existentes.";
        return new PortableConfigValidationResult(true, normalizedBundle, string.Empty, conflictCount, skippedPrivate, summary);
    }

    private static bool LooksLikeAbsolutePath(string value) =>
        value.Contains(":\\", StringComparison.Ordinal)
        || value.StartsWith("\\\\", StringComparison.Ordinal)
        || value.Contains("/Users/", StringComparison.OrdinalIgnoreCase);

    private static PortableConfigValidationResult Fail(string message) =>
        new(false, null, message, 0, 0, string.Empty);
}
