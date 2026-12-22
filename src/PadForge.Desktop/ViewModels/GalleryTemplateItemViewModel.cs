using System.Windows.Media;
using PadForge.Domain;

namespace PadForge.Desktop.ViewModels;

public sealed class GalleryTemplateItemViewModel : ObservableObject
{
    private bool _isSelected;

    public GalleryTemplateItemViewModel(
        ControllerLayoutId layoutId,
        string displayName,
        string nomenclature,
        ImageSource imageSource,
        bool isSelected)
    {
        LayoutId = layoutId;
        DisplayName = displayName;
        Nomenclature = nomenclature;
        ImageSource = imageSource;
        _isSelected = isSelected;
    }

    public ControllerLayoutId LayoutId { get; }

    public string DisplayName { get; }

    public string Nomenclature { get; }

    public ImageSource ImageSource { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
