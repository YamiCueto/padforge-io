using PadForge.Domain;

namespace PadForge.Desktop.ViewModels;

public sealed class VisualTargetChipViewModel : ObservableObject
{
    private bool _isSelected;

    public VisualTargetChipViewModel(LogicalInput input, string shortLabel, string fullLabel, bool isSelected)
    {
        Input = input;
        ShortLabel = shortLabel;
        FullLabel = fullLabel;
        _isSelected = isSelected;
    }

    public LogicalInput Input { get; }

    public string ShortLabel { get; }

    public string FullLabel { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
