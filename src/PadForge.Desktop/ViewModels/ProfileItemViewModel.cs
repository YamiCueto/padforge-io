using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.Desktop.ViewModels;

public sealed class ProfileItemViewModel : ObservableObject
{
    private MappingProfile _profile;
    private bool _isDirty;

    public ProfileItemViewModel(MappingProfile profile)
    {
        _profile = profile;
    }

    public MappingProfile Profile
    {
        get => _profile;
        set
        {
            if (SetProperty(ref _profile, value))
            {
                OnPropertyChanged(nameof(ProfileId));
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(RuleCountSummary));
                OnPropertyChanged(nameof(Validation));
                OnPropertyChanged(nameof(HasConflicts));
                OnPropertyChanged(nameof(ConflictSummary));
                OnPropertyChanged(nameof(Note));
            }
        }
    }

    public string ProfileId => _profile.ProfileId;

    public string Name => _profile.Name;

    public string RuleCountSummary =>
        SpanishText.FormatRuleCount(_profile.ButtonRules.Count, _profile.TriggerRules.Count);

    public override string ToString() => Name;

    public string Note =>
        _profile.ProfileId switch
        {
            DefaultProfilesFactory.DataFrogS80EFootballProfileId => "Perfil Data Frog S80 (X ↔ Y, A ↔ B) — validación manual en eFootball.",
            DefaultProfilesFactory.EFootballExampleProfileId => "Perfil de ejemplo editable (X ↔ Y) — compatibilidad con eFootball pendiente de validación manual.",
            _ => "Perfil local editable."
        };

    public ProfileValidationResult Validation => ProfileValidator.Validate(_profile);

    public bool HasConflicts => Validation.Conflicts.Count > 0;

    public string ConflictSummary =>
        HasConflicts
            ? string.Join(" ", Validation.Conflicts.Select(c => c.Message))
            : "Sin conflictos detectados.";

    public bool IsDirty
    {
        get => _isDirty;
        set => SetProperty(ref _isDirty, value);
    }
}
