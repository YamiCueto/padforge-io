using PadForge.Application.Models;

namespace PadForge.Desktop.ViewModels;

public sealed class GamepadCardViewModel : ObservableObject
{
    private string _title = string.Empty;
    private string _instanceId = string.Empty;
    private string _containerId = string.Empty;
    private string _locationPath = string.Empty;
    private string _parentId = string.Empty;
    private string _enumeratorAndInf = string.Empty;
    private string _persistentKey = string.Empty;
    private string _keyKind = string.Empty;
    private string _origin = string.Empty;
    private string _status = string.Empty;
    private string _profileId = "identity";
    private bool _isConnected;
    private string _inputButtons = "None";
    private string _outputButtons = "None";
    private byte _inputLeftTrigger;
    private byte _inputRightTrigger;
    private byte _outputLeftTrigger;
    private byte _outputRightTrigger;
    private string _inputSticks = "(0, 0) | (0, 0)";
    private string _outputSticks = "(0, 0) | (0, 0)";

    public GamepadCardViewModel(string key, string title)
    {
        Key = key;
        _title = title;
    }

    public string Key { get; }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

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

    public string PersistentKey
    {
        get => _persistentKey;
        private set => SetProperty(ref _persistentKey, value);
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

    public string ProfileId
    {
        get => _profileId;
        private set => SetProperty(ref _profileId, value);
    }

    public bool IsConnected
    {
        get => _isConnected;
        private set => SetProperty(ref _isConnected, value);
    }

    public string InputButtons
    {
        get => _inputButtons;
        private set => SetProperty(ref _inputButtons, value);
    }

    public string OutputButtons
    {
        get => _outputButtons;
        private set => SetProperty(ref _outputButtons, value);
    }

    public byte InputLeftTrigger
    {
        get => _inputLeftTrigger;
        private set => SetProperty(ref _inputLeftTrigger, value);
    }

    public byte InputRightTrigger
    {
        get => _inputRightTrigger;
        private set => SetProperty(ref _inputRightTrigger, value);
    }

    public byte OutputLeftTrigger
    {
        get => _outputLeftTrigger;
        private set => SetProperty(ref _outputLeftTrigger, value);
    }

    public byte OutputRightTrigger
    {
        get => _outputRightTrigger;
        private set => SetProperty(ref _outputRightTrigger, value);
    }

    public string InputSticks
    {
        get => _inputSticks;
        private set => SetProperty(ref _inputSticks, value);
    }

    public string OutputSticks
    {
        get => _outputSticks;
        private set => SetProperty(ref _outputSticks, value);
    }

    public void UpdateFrom(DevicePipelineSnapshot snapshot)
    {
        Title = snapshot.Identity.DisplayName;
        InstanceId = snapshot.Identity.InstanceId;
        ContainerId = string.IsNullOrWhiteSpace(snapshot.Identity.ContainerId) ? "(n/a)" : snapshot.Identity.ContainerId;
        LocationPath = string.IsNullOrWhiteSpace(snapshot.SourceDescriptor?.LocationPath) ? "(n/a)" : snapshot.SourceDescriptor.LocationPath;
        ParentId = string.IsNullOrWhiteSpace(snapshot.SourceDescriptor?.ParentInstanceId) ? "(n/a)" : snapshot.SourceDescriptor.ParentInstanceId;
        EnumeratorAndInf = $"{snapshot.SourceDescriptor?.EnumeratorName ?? "n/a"} | {snapshot.SourceDescriptor?.DriverInfPath ?? "n/a"}";
        PersistentKey = string.IsNullOrEmpty(snapshot.Identity.PersistentKey)
            ? "(none)"
            : snapshot.Identity.PersistentKey;
        KeyKind = snapshot.Identity.KeyKind.ToString();
        Origin = snapshot.Identity.Origin.ToString();
        Status = snapshot.Status.ToString();
        ProfileId = snapshot.ProfileId ?? "none";
        IsConnected = snapshot.IsConnected;

        InputButtons = snapshot.InputState.Buttons.ToString();
        OutputButtons = snapshot.OutputState.Buttons.ToString();
        InputLeftTrigger = snapshot.InputState.Triggers.Left;
        InputRightTrigger = snapshot.InputState.Triggers.Right;
        OutputLeftTrigger = snapshot.OutputState.Triggers.Left;
        OutputRightTrigger = snapshot.OutputState.Triggers.Right;
        InputSticks = $"({snapshot.InputState.Thumbsticks.LeftX}, {snapshot.InputState.Thumbsticks.LeftY}) | ({snapshot.InputState.Thumbsticks.RightX}, {snapshot.InputState.Thumbsticks.RightY})";
        OutputSticks = $"({snapshot.OutputState.Thumbsticks.LeftX}, {snapshot.OutputState.Thumbsticks.LeftY}) | ({snapshot.OutputState.Thumbsticks.RightX}, {snapshot.OutputState.Thumbsticks.RightY})";
    }
}
