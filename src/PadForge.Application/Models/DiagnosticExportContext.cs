namespace PadForge.Application.Models;

public sealed record DiagnosticExportContext(
    string AppVersion,
    string DotNetVersion,
    string OsVersion,
    string OperationalMode,
    string HidHideSummary,
    IReadOnlyList<string> ActiveProfiles,
    string EngineMetricsSummary,
    bool AnonymizeIdentities = false);
