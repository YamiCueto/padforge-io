using System.Windows.Media;
using PadForge.Application.Models;
using PadForge.Desktop.Controls;
using PadForge.Domain;

namespace PadForge.Desktop.ViewModels;

public sealed class ControllerCardViewModel : ObservableObject
{
    private string _customName;
    private ControllerLayoutId _visualLayout;
    private string _assignedProfileId;
    private string _assignedProfileName;
    private string _connectionType;
    private bool _isConnected;
    private bool _isHighlighted;
    private bool _hasActivity;
    private bool _isRenaming;
    private bool _isSelectedInEditor;
    private bool _suppressProfileCallback;
    private GamepadState _inputState = GamepadState.Neutral;
    private GamepadState _outputState = GamepadState.Neutral;
    private string _instanceId = string.Empty;
    private string _containerId = string.Empty;
    private string _locationPath = string.Empty;
    private string _parentId = string.Empty;
    private string _enumeratorAndInf = string.Empty;
    private string _keyKind = string.Empty;
    private string _origin = string.Empty;
    private string _status = string.Empty;

    public ControllerCardViewModel(
        string persistentKey,
        string defaultName,
        ControllerLayoutId visualLayout,
        string assignedProfileId,
        string assignedProfileName,
        string connectionType)
    {
        PersistentKey = persistentKey;
        _customName = defaultName;
        _visualLayout = visualLayout;
        _assignedProfileId = assignedProfileId;
        _assignedProfileName = assignedProfileName;
        _connectionType = connectionType;
        ToggleRenameCommand = new RelayCommand(ToggleRename);
    }

    public Action<ControllerCardViewModel>? Renamed { get; set; }

    public Action<ControllerCardViewModel, string>? AssignedProfileChanged { get; set; }

    public RelayCommand ToggleRenameCommand { get; }

    public string PersistentKey { get; }

    public string CustomName
    {
        get => _customName;
        set => SetProperty(ref _customName, value);
    }

    public override string ToString() => _customName;

    public ControllerLayoutId VisualLayout
    {
        get => _visualLayout;
        set
        {
            if (SetProperty(ref _visualLayout, value))
            {
                OnPropertyChanged(nameof(VisualLayoutName));
                OnPropertyChanged(nameof(ThumbnailSource));
            }
        }
    }

    public string VisualLayoutName => ControllerArtworkCatalog.Get(_visualLayout).DisplayName;

    public ImageSource ThumbnailSource => ControllerArtworkCatalog.LoadBitmap(ControllerArtworkCatalog.Get(_visualLayout).PackUri);

    public bool IsRenaming
    {
        get => _isRenaming;
        set
        {
            if (SetProperty(ref _isRenaming, value))
            {
                OnPropertyChanged(nameof(IsNotRenaming));
                OnPropertyChanged(nameof(RenameActionLabel));
            }
        }
    }

    public bool IsNotRenaming => !_isRenaming;

    public string RenameActionLabel => _isRenaming ? "Listo" : "Renombrar";

    public bool IsSelectedInEditor
    {
        get => _isSelectedInEditor;
        set => SetProperty(ref _isSelectedInEditor, value);
    }

    public string AssignedProfileId
    {
        get => _assignedProfileId;
        set
        {
            if (SetProperty(ref _assignedProfileId, value) && !_suppressProfileCallback)
            {
                AssignedProfileChanged?.Invoke(this, value);
            }
        }
    }

    public void SetAssignedProfileSilent(string profileId, string profileName)
    {
        _suppressProfileCallback = true;
        try
        {
            AssignedProfileId = profileId;
            AssignedProfileName = profileName;
        }
        finally
        {
            _suppressProfileCallback = false;
        }
    }

    private void ToggleRename()
    {
        if (IsRenaming)
        {
            if (string.IsNullOrWhiteSpace(_customName))
            {
                CustomName = "Mando";
            }

            IsRenaming = false;
            Renamed?.Invoke(this);
        }
        else
        {
            IsRenaming = true;
        }
    }

    public string AssignedProfileName
    {
        get => _assignedProfileName;
        set => SetProperty(ref _assignedProfileName, value);
    }

    public string ConnectionType
    {
        get => _connectionType;
        private set => SetProperty(ref _connectionType, value);
    }

    public bool IsConnected
    {
        get => _isConnected;
        private set
        {
            if (SetProperty(ref _isConnected, value))
            {
                OnPropertyChanged(nameof(ConnectionBadgeText));
            }
        }
    }

    public string ConnectionBadgeText => _isConnected ? "Conectado" : "Desconectado";

    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetProperty(ref _isHighlighted, value);
    }

    public bool HasActivity
    {
        get => _hasActivity;
        private set => SetProperty(ref _hasActivity, value);
    }

    public GamepadState InputState
    {
        get => _inputState;
        private set
        {
            if (SetProperty(ref _inputState, value))
            {
                OnPropertyChanged(nameof(InputButtonsText));
                OnPropertyChanged(nameof(InputLeftTrigger));
                OnPropertyChanged(nameof(InputRightTrigger));
                OnPropertyChanged(nameof(InputSticksText));
            }
        }
    }

    public GamepadState OutputState
    {
        get => _outputState;
        private set
        {
            if (SetProperty(ref _outputState, value))
            {
                OnPropertyChanged(nameof(OutputButtonsText));
                OnPropertyChanged(nameof(OutputLeftTrigger));
                OnPropertyChanged(nameof(OutputRightTrigger));
                OnPropertyChanged(nameof(OutputSticksText));
            }
        }
    }

    public string InputButtonsText => _inputState.Buttons.ToString();

    public string OutputButtonsText => _outputState.Buttons.ToString();

    public byte InputLeftTrigger => _inputState.Triggers.Left;

    public byte InputRightTrigger => _inputState.Triggers.Right;

    public byte OutputLeftTrigger => _outputState.Triggers.Left;

    public byte OutputRightTrigger => _outputState.Triggers.Right;

    public string InputSticksText =>
        $"({_inputState.Thumbsticks.LeftX}, {_inputState.Thumbsticks.LeftY}) | ({_inputState.Thumbsticks.RightX}, {_inputState.Thumbsticks.RightY})";

    public string OutputSticksText =>
        $"({_outputState.Thumbsticks.LeftX}, {_outputState.Thumbsticks.LeftY}) | ({_outputState.Thumbsticks.RightX}, {_outputState.Thumbsticks.RightY})";

    public string InstanceId
    {
        get => _instanceId;
        private set => SetProperty(ref _instanceId, value);
    }

    public string ContainerId
    {
        get => _containerId;
        private set => SetProperty(ref _containerId, value);
    }

    public string LocationPath
    {
        get => _locationPath;
        private set => SetProperty(ref _locationPath, value);
    }

    public string ParentId
    {
        get => _parentId;
        private set => SetProperty(ref _parentId, value);
    }

    public string EnumeratorAndInf
    {
        get => _enumeratorAndInf;
        private set => SetProperty(ref _enumeratorAndInf, value);
    }

    public string KeyKind
    {
        get => _keyKind;
        private set => SetProperty(ref _keyKind, value);
    }

    public string Origin
    {
        get => _origin;
        private set => SetProperty(ref _origin, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public void UpdateFrom(DevicePipelineSnapshot snapshot, string connectionType)
    {
        ConnectionType = connectionType;
        IsConnected = snapshot.IsConnected;
        InputState = snapshot.InputState;
        OutputState = snapshot.OutputState;
        HasActivity = snapshot.IsConnected && (
            snapshot.InputState.Buttons != GamepadButtons.None
            || snapshot.InputState.Triggers.Left > 30
            || snapshot.InputState.Triggers.Right > 30
            || Math.Abs((int)snapshot.InputState.Thumbsticks.LeftX) > 6000
            || Math.Abs((int)snapshot.InputState.Thumbsticks.LeftY) > 6000);
        IsHighlighted = snapshot.IsConnected && (
            snapshot.InputState.Buttons != GamepadButtons.None
            || snapshot.InputState.Triggers.Left > 45
            || snapshot.InputState.Triggers.Right > 45);

        InstanceId = snapshot.Identity.InstanceId;
        ContainerId = string.IsNullOrWhiteSpace(snapshot.Identity.ContainerId) ? "(n/a)" : snapshot.Identity.ContainerId;
        LocationPath = string.IsNullOrWhiteSpace(snapshot.SourceDescriptor?.LocationPath) ? "(n/a)" : snapshot.SourceDescriptor.LocationPath;
        ParentId = string.IsNullOrWhiteSpace(snapshot.SourceDescriptor?.ParentInstanceId) ? "(n/a)" : snapshot.SourceDescriptor.ParentInstanceId;
        EnumeratorAndInf = $"{snapshot.SourceDescriptor?.EnumeratorName ?? "n/a"} | {snapshot.SourceDescriptor?.DriverInfPath ?? "n/a"}";
        KeyKind = snapshot.Identity.KeyKind.ToString();
        Origin = snapshot.Identity.Origin.ToString();
        Status = snapshot.Status.ToString();
    }
}
