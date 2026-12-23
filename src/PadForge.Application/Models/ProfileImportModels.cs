using PadForge.Domain;

namespace PadForge.Application.Models;

public enum ProfileImportConflictAction
{
    Cancel = 0,
    Replace = 1,
    ImportAsCopy = 2
}

public sealed record ProfileImportValidationResult(
    bool IsValid,
    MappingProfile? Profile,
    string ErrorMessage,
    bool HasIdConflict,
    string? ExistingProfileName,
    string RuleSummary);
