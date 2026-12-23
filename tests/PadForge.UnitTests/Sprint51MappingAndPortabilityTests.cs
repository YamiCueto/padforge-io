using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Persistence;

namespace PadForge.UnitTests;

public sealed class Sprint51MappingAndPortabilityTests
{
    [Fact]
    public void InputClarificationNote_SeparatesLogicalInputFromSwitchProShellLabel()
    {
        Assert.Equal("X", ControllerLayoutCatalog.GetLogicalInputLabel(LogicalInput.X));
        Assert.Equal("Y", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.X, ControllerLayoutId.SwitchPro));

        var note = ControllerLayoutCatalog.GetInputClarificationNote(LogicalInput.X, ControllerLayoutId.SwitchPro);
        Assert.Contains("Entrada lógica reportada: X", note);
        Assert.Contains("Etiqueta Nintendo: Y", note);
        Assert.Contains("Botón izquierdo", note);
        Assert.Contains("DATA FROG S80", note);

        var xboxTargetEquiv = ControllerLayoutCatalog.GetEquivalenceLabel(LogicalInput.Y);
        Assert.Equal("Xbox Y = PlayStation Triángulo", xboxTargetEquiv);
    }

    [Fact]
    public void SpanishText_DistinguishesSimulatedFromConnectedPhysicalControllers()
    {
        Assert.Equal("2 mandos simulados", SpanishText.FormatSimulatedControllers(2));
        Assert.Equal("1 mando simulado", SpanishText.FormatSimulatedControllers(1));
        Assert.Equal("2 mandos conectados", SpanishText.FormatConnectedControllers(2));
    }

    [Fact]
    public void ProfileImport_AcceptsDataFrogS80ReferenceJson_AndDetectsConflictAndCopyId()
    {
        var json = """
        {
          "profileId": "data-frog-s80-efootball",
          "name": "Data Frog S80 - eFootball",
          "targetDeviceKey": "",
          "buttonRules": [
            { "source": "X", "target": "Y" },
            { "source": "Y", "target": "X" },
            { "source": "A", "target": "B" },
            { "source": "B", "target": "A" }
          ],
          "triggerRules": []
        }
        """;

        var existing = DefaultProfilesFactory.CreateSeedProfiles();
        var result = ProfileImportService.ValidateJson(json, existing);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Profile);
        Assert.True(result.HasIdConflict);
        Assert.Contains("X → Y", result.RuleSummary);
        Assert.Equal("data-frog-s80-efootball-copia", ProfileImportService.BuildCopyProfileId("data-frog-s80-efootball", existing));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{invalid json")]
    [InlineData("[]")]
    [InlineData("{\"profileId\":\"../evil\",\"name\":\"Bad\",\"buttonRules\":[],\"triggerRules\":[]}")]
    [InlineData("{\"profileId\":\"bad-enum\",\"name\":\"Bad\",\"buttonRules\":[{\"source\":\"Foo\",\"target\":\"A\"}],\"triggerRules\":[]}")]
    [InlineData("{\"profileId\":\"dup\",\"name\":\"Dup\",\"buttonRules\":[{\"source\":\"X\",\"target\":\"Y\"},{\"source\":\"X\",\"target\":\"A\"}],\"triggerRules\":[]}")]
    [InlineData("{\"profileId\":\"none-rule\",\"name\":\"None\",\"buttonRules\":[{\"source\":\"None\",\"target\":\"A\"}],\"triggerRules\":[]}")]
    public void ProfileImport_RejectsInvalidMalformedOrDuplicateJson(string json)
    {
        var result = ProfileImportService.ValidateJson(json, []);
        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ProfileImport_RejectsOversizedPayload()
    {
        var huge = new string('a', ProfileImportService.MaxProfileJsonBytes + 64);
        var result = ProfileImportService.ValidateJson(huge, []);
        Assert.False(result.IsValid);
        Assert.Contains("límite", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task JsonProfileStore_AtomicSaveBackupAndRollback_PreservesOriginalContent()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"padforge-s51-store-{Guid.NewGuid():N}");
        try
        {
            var store = new JsonProfileStore(dir);
            var original = new MappingProfile("custom-1", "Original", "", [new ButtonMappingRule(GamepadButtons.X, GamepadButtons.Y)], []);
            await store.SaveAsync(original, CancellationToken.None);

            var backupPath = store.CreateBackup("custom-1");
            Assert.NotNull(backupPath);
            Assert.True(File.Exists(backupPath));

            var modified = original with { Name = "Modified" };
            await store.SaveAsync(modified, CancellationToken.None);
            Assert.Equal("Modified", (await store.LoadAsync("custom-1", CancellationToken.None))!.Name);

            store.RestoreBackup("custom-1", backupPath);
            Assert.Equal("Original", (await store.LoadAsync("custom-1", CancellationToken.None))!.Name);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void ConfigurationPortability_RoundTrip_ExcludesPhysicalKeysAndOperationalState()
    {
        var profiles = new[]
        {
            new MappingProfile("p1", "Perfil 1", "loc:PCIROOT(80)#USB(2)", [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)], [])
        };
        var assignments = new[]
        {
            new DevicePreferences("loc:PCIROOT(80)#USB(2)", "Mando 1", ControllerLayoutId.SwitchPro, "p1")
        };
        var prefs = new PortableAppPreferences(ControllerLayoutId.SwitchPro, 50, true, "Ctrl+Shift+F12", "Ctrl+Alt+Shift+F10", "GameInputV4");

        var json = ConfigurationPortabilityService.SerializeBundle(profiles, assignments, prefs, "1.0.0-beta.2", includePhysicalKeys: false);
        Assert.DoesNotContain("PCIROOT(80)", json);
        Assert.DoesNotContain("hidHide", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("recovery", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("virtualDevice", json, StringComparison.OrdinalIgnoreCase);

        var parsed = ConfigurationPortabilityService.ValidateAndParse(json, profiles);
        Assert.True(parsed.IsValid);
        Assert.NotNull(parsed.Bundle);
        Assert.Equal(1, parsed.Bundle.SchemaVersion);
        Assert.Equal(1, parsed.ProfileConflictCount);
        Assert.Equal(string.Empty, parsed.Bundle.Profiles[0].TargetDeviceKey);
        Assert.Null(parsed.Bundle.DeviceAssignments[0].OptionalPhysicalKey);
        Assert.Equal(50, parsed.Bundle.Preferences.UiRefreshIntervalMs);
    }

    [Fact]
    public void ConfigurationPortability_RejectsUnsupportedSchemaVersion_AndStripsAbsolutePaths()
    {
        var badVersion = "{\"schemaVersion\":99,\"profiles\":[],\"deviceAssignments\":[],\"preferences\":{\"defaultLayout\":\"Xbox360\",\"uiRefreshIntervalMs\":33,\"minimizeToTray\":false,\"emergencyHotkey\":\"Ctrl+Shift+F12\",\"globalEmergencyHotkey\":\"Ctrl+Alt+Shift+F10\",\"preferredCaptureMode\":\"Simulated\"}}";
        var badRes = ConfigurationPortabilityService.ValidateAndParse(badVersion, []);
        Assert.False(badRes.IsValid);
        Assert.Contains("no compatible", badRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var withAbsPath = "{\"schemaVersion\":1,\"profiles\":[],\"deviceAssignments\":[{\"aliasName\":\"M1\",\"visualLayout\":\"Xbox360\",\"assignedProfileId\":\"predeterminado\",\"optionalPhysicalKey\":\"C:\\\\Users\\\\Secret\\\\pad\"}],\"preferences\":{\"defaultLayout\":\"Xbox360\",\"uiRefreshIntervalMs\":200,\"minimizeToTray\":false,\"emergencyHotkey\":\"Ctrl+Shift+F12\",\"globalEmergencyHotkey\":\"Ctrl+Alt+Shift+F10\",\"preferredCaptureMode\":\"Simulated\"}}";
        var okRes = ConfigurationPortabilityService.ValidateAndParse(withAbsPath, []);
        Assert.True(okRes.IsValid);
        Assert.Equal(1, okRes.SkippedPrivatePathCount);
        Assert.Null(okRes.Bundle!.DeviceAssignments[0].OptionalPhysicalKey);
        Assert.Equal(100, okRes.Bundle.Preferences.UiRefreshIntervalMs);
    }
}
