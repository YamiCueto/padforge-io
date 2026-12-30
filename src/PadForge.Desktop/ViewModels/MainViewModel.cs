using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Desktop.Controls;
using PadForge.Desktop.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Persistence;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly CaptureSessionService _session;
    private readonly IStructuredLogger _logger;
    private readonly VirtualLabService _virtualLab;
    private string _logStatusMessage = "Registro JSONL activo (traza de pulsaciones desactivada por defecto).";
    private string _backupStatusMessage = "Exporta tus perfiles y preferencias en formato JSON portable (schemaVersion=1).";
    private bool _includePhysicalKeysInExport;
    private bool _anonymizeDiagnosticExport = true;
    private bool _hasOrphanHidHideState;
    private HidHideOrphanDiagnosis? _lastOrphanDiagnosis;
    private readonly JsonProfileStore _profileStore;
    private readonly IDevicePreferencesStore _preferencesStore;
    private readonly DispatcherTimer _timer;
    private readonly CaptureMetricsTracker _uiRefreshMetrics = new();
    private readonly Dictionary<string, DevicePreferences> _preferencesByKey = new(StringComparer.OrdinalIgnoreCase);
    private MappingEditHistory? _editHistory;
    private AppSection _currentSection = AppSection.Home;
    private CaptureMode _activeMode = CaptureMode.Simulated;
    private ControllerLayoutId _defaultLayout = ControllerLayoutId.Xbox360;
    private int _uiRefreshIntervalMs = 33;
    private bool _isRunning = true;
    private bool _hasUnsavedEditorChanges;
    private bool _suppressSelectionSync;
    private bool _isLearningMode;
    private GamepadButtons _lastLearningButtons;
    private long _sampleCount;
    private long _lastDiagnosticTick;
    private ControllerCardViewModel? _selectedController;
    private ControllerCardViewModel? _realRouteController1;
    private ControllerCardViewModel? _realRouteController2;
    private ProfileItemViewModel? _realRouteProfile1;
    private ProfileItemViewModel? _realRouteProfile2;
    private int _realRouteCount = 1;
    private string _emergencyHotkeyText = "Ctrl+Shift+F12";
    private string _globalEmergencyHotkeyText = "Ctrl+Alt+Shift+F10";
    private string _globalHotkeyStatus = "Atajo global pendiente de registro.";
    private string _hidHideStatusText = "HidHide: comprobando...";
    private string _isolationRecoveryStatus = "Sin recuperaciones pendientes.";
    private bool _hasPendingRecovery;
    private bool _useHidHideIsolation = true;
    private bool _minimizeToTray;
    private string _realRoutingStatus = "Inactivo (inicio seguro: sin dispositivos virtuales creados)";
    private string _realRoute1Summary = "Ruta 1: sin iniciar";
    private string _realRoute2Summary = "Ruta 2: sin iniciar";
    private string _engineMetricsSummary = "Motor: inicializando...";
    private ProfileItemViewModel? _selectedProfile;
    private ProfileItemViewModel? _editingProfile;
    private LogicalInput _selectedLogicalInput = LogicalInput.A;
    private LogicalInput _selectedTargetInput = LogicalInput.A;
    private byte _selectedTriggerThreshold;
    private string _editableProfileName = string.Empty;
    private string _newProfileName = string.Empty;
    private string _statusMessage = "Vista previa simulada lista. Ningún juego está recibiendo salidas virtuales.";
    private string _telemetrySummary = "Cadencia de ciclo (NO latencia E2E): inicializando...";
    private string _xinputDiagnostics = "XInput (diagnóstico sin vincular a PnP): pendiente...";
    private string _rejectedSummary = "Nodos rechazados (fail-closed): 0";
    private string _virtualLabStatus = "ViGEmBus experimental: inactivo (no vinculado a entrada física)";
    private string _lifecycleLogText = "Sin eventos experimentales aún.";
    private string _editorConflictText = string.Empty;
    private bool _editorHasConflicts;
    private HashSet<LogicalInput> _remappedInputs = [];

    public MainViewModel(
        SimulatedInputCaptureSource simulatedSource,
        GameInputV4PhysicalCaptureSource gameInputSource,
        DirectHidPhysicalCaptureSource directHidSource,
        PnPDeviceIdentityResolver identityResolver,
        IMappingEngine mappingEngine,
        SimulatedVirtualGamepadSink virtualSink,
        ViGEmVirtualGamepadSink experimentalViGEmSink,
        XInputDiagnosticProbe xinputProbe,
        JsonProfileStore profileStore,
        IDevicePreferencesStore preferencesStore,
        DeviceIsolationService isolationService,
        IStructuredLogger? logger = null)
    {
        _logger = logger ?? NullStructuredLogger.Instance;
        _session = new CaptureSessionService(
            simulatedSource,
            gameInputSource,
            directHidSource,
            identityResolver,
            mappingEngine,
            virtualSink,
            experimentalViGEmSink,
            xinputProbe,
            isolationService,
            _logger);
        _virtualLab = new VirtualLabService(experimentalViGEmSink);
        _profileStore = profileStore;
        _preferencesStore = preferencesStore;

        RouteCountOptions = [1, 2];

        Controllers = [];
        Profiles = [];
        LayoutOptions = ControllerLayoutCatalog.Layouts
            .Select(l => new LayoutOption(l.Id, l.DisplayName))
            .ToArray();
        TargetOptions = [];
        GalleryTemplates = [];
        VisualTargetButtons = [];

        NavigateCommand = new RelayCommand(param =>
        {
            if (param is string name && Enum.TryParse<AppSection>(name, out var section))
            {
                TryNavigate(section);
            }
            else if (param is AppSection direct)
            {
                TryNavigate(direct);
            }
        });
        OpenControllerEditorCommand = new RelayCommand(param =>
        {
            if (param is ControllerCardViewModel card)
            {
                SelectedController = card;
            }

            TryNavigate(AppSection.Editor);
        });
        OpenTemplateGalleryForControllerCommand = new RelayCommand(param =>
        {
            if (param is ControllerCardViewModel card)
            {
                SelectedController = card;
            }

            RefreshGallerySelection();
            TryNavigate(AppSection.Templates);
        });
        SelectTemplateControllerCommand = new RelayCommand(param =>
        {
            if (param is ControllerCardViewModel card)
            {
                SelectedController = card;
                RefreshGallerySelection();
            }
        });
        SelectEditorControllerCommand = new RelayCommand(param =>
        {
            if (param is ControllerCardViewModel card)
            {
                SelectedController = card;
            }
        });
        PickGalleryTemplateCommand = new RelayCommand(param =>
        {
            if (param is ControllerLayoutId layoutId)
            {
                EditorLayoutId = layoutId;
                RefreshGallerySelection();
            }
        });
        ApplyTemplateAndOpenEditorCommand = new RelayCommand(() =>
        {
            RefreshGallerySelection();
            TryNavigate(AppSection.Editor);
        });
        AssignVisualTargetCommand = new RelayCommand(param =>
        {
            if (param is LogicalInput target)
            {
                SelectedTargetInput = target;
            }
        });
        SelectEditorInputCommand = new RelayCommand(param =>
        {
            if (param is LogicalInput input)
            {
                SelectedLogicalInput = input;
            }
        });
        SelectSimulatedModeCommand = new RelayCommand(() => _ = SwitchModeAsync(CaptureMode.Simulated));
        SelectGameInputModeCommand = new RelayCommand(() => _ = SwitchModeAsync(CaptureMode.GameInputV4));
        SelectDirectHidModeCommand = new RelayCommand(() => _ = SwitchModeAsync(CaptureMode.DirectHid));
        ToggleSimulationCommand = new RelayCommand(ToggleSimulation);
        RescanPnPCommand = new RelayCommand(RescanPnP);
        ToggleDisconnectController1Command = new RelayCommand(() => ToggleDisconnect(0));
        ToggleDisconnectController2Command = new RelayCommand(() => ToggleDisconnect(1));
        NeutralizeAllCommand = new RelayCommand(() => _ = NeutralizeAllAsync());
        CreateVirtual1Command = new RelayCommand(() => _ = CreateExperimentalVirtualAsync(VirtualLabService.ExperimentalVirtual1));
        CreateVirtual2Command = new RelayCommand(() => _ = CreateExperimentalVirtualAsync(VirtualLabService.ExperimentalVirtual2));
        EmitSyntheticVirtualTestCommand = new RelayCommand(() => _ = EmitSyntheticVirtualTestAsync());
        NeutralizeVirtualsCommand = new RelayCommand(() => _ = NeutralizeExperimentalVirtualsAsync());
        RemoveVirtualsCommand = new RelayCommand(() => _ = RemoveExperimentalVirtualsAsync());
        StartRealRoutingCommand = new RelayCommand(() => _ = StartRealRoutingAsync());
        StopRealRoutingCommand = new RelayCommand(() => _ = StopRealRoutingAsync());
        EmergencyStopCommand = new RelayCommand(() => _ = EmergencyStopAsync());
        NeutralizeRealVirtualsCommand = new RelayCommand(() => _ = NeutralizeExperimentalVirtualsAsync());
        RemoveRealVirtualsCommand = new RelayCommand(() => _ = RemoveAllRealVirtualsAsync());
        ActivateGameModeCommand = new RelayCommand(() => _ = ActivateGameModeAsync());
        StartSupervisedDiagnosticCommand = new RelayCommand(() => _ = StartSupervisedDiagnosticAsync());
        DeactivateGameModeCommand = new RelayCommand(() => _ = StopRealRoutingAsync());
        ToggleGameModeCommand = new RelayCommand(() =>
        {
            if (IsAnyRealRoutingActive)
            {
                _ = StopRealRoutingAsync();
            }
            else
            {
                _ = ActivateGameModeAsync();
            }
        });
        RefreshHidHideCommand = new RelayCommand(RefreshHidHideStatus);
        RecoverIsolationCommand = new RelayCommand(() => _ = RecoverPendingIsolationAsync());
        ApplyGlobalHotkeyCommand = new RelayCommand(() => GlobalHotkeyRegistrationRequested?.Invoke(_globalEmergencyHotkeyText));
        OpenLogsFolderCommand = new RelayCommand(OpenLogsFolder);
        ExportDiagnosticsCommand = new RelayCommand(() => _ = ExportDiagnosticsAsync());
        ClearHistoricalLogsCommand = new RelayCommand(() => _ = ClearHistoricalLogsAsync());
        DiagnoseOrphanStateCommand = new RelayCommand(() => _ = DiagnoseOrphanStateAsync());
        RestoreOrphanBaselineCommand = new RelayCommand(() => _ = RestoreOrphanBaselineAsync());
        ExportConfigurationCommand = new RelayCommand(() => _ = ExportConfigurationAsync());
        ImportConfigurationCommand = new RelayCommand(() => _ = ImportConfigurationAsync());
        RestoreFactoryDefaultsCommand = new RelayCommand(() => _ = RestoreFactoryDefaultsAsync());

        UndoCommand = new RelayCommand(UndoEdit, () => CanUndo);
        RedoCommand = new RelayCommand(RedoEdit, () => CanRedo);
        ResetSingleInputCommand = new RelayCommand(ResetSelectedInput);
        ResetAllMappingsCommand = new RelayCommand(ResetAllMappings);
        SaveEditorProfileCommand = new RelayCommand(() => _ = SaveEditorProfileAsync());

        CreateProfileCommand = new RelayCommand(() => _ = CreateProfileAsync());
        RenameProfileCommand = new RelayCommand(() => _ = RenameSelectedProfileAsync());
        DuplicateProfileCommand = new RelayCommand(() => _ = DuplicateSelectedProfileAsync());
        DeleteProfileCommand = new RelayCommand(() => _ = DeleteSelectedProfileAsync());
        ImportProfileCommand = new RelayCommand(() => _ = ImportProfileAsync());
        ExportProfileCommand = new RelayCommand(() => _ = ExportProfileAsync());
        AssignSelectedProfileCommand = new RelayCommand(() => _ = AssignSelectedProfileToControllerAsync());
        SavePreferencesCommand = new RelayCommand(() => _ = SavePreferencesAsync());

        BuildGalleryTemplates();
        RebuildTargetOptions();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_uiRefreshIntervalMs)
        };
        _timer.Tick += (_, _) => RefreshUiFromSnapshot();

        _ = InitializeAsync();
    }

    public IReadOnlyList<int> RouteCountOptions { get; }

    public ObservableCollection<ControllerCardViewModel> Controllers { get; }

    public ObservableCollection<ProfileItemViewModel> Profiles { get; }

    public IReadOnlyList<LayoutOption> LayoutOptions { get; }

    public ObservableCollection<InputTargetOption> TargetOptions { get; }

    public ObservableCollection<GalleryTemplateItemViewModel> GalleryTemplates { get; }

    public ObservableCollection<VisualTargetChipViewModel> VisualTargetButtons { get; }

    public RelayCommand NavigateCommand { get; }

    public RelayCommand OpenControllerEditorCommand { get; }

    public RelayCommand OpenTemplateGalleryForControllerCommand { get; }

    public RelayCommand SelectTemplateControllerCommand { get; }

    public RelayCommand SelectEditorControllerCommand { get; }

    public RelayCommand PickGalleryTemplateCommand { get; }

    public RelayCommand ApplyTemplateAndOpenEditorCommand { get; }

    public RelayCommand AssignVisualTargetCommand { get; }

    public RelayCommand SelectEditorInputCommand { get; }

    public RelayCommand SelectSimulatedModeCommand { get; }

    public RelayCommand SelectGameInputModeCommand { get; }

    public RelayCommand SelectDirectHidModeCommand { get; }

    public RelayCommand ToggleSimulationCommand { get; }

    public RelayCommand RescanPnPCommand { get; }

    public RelayCommand ToggleDisconnectController1Command { get; }

    public RelayCommand ToggleDisconnectController2Command { get; }

    public RelayCommand NeutralizeAllCommand { get; }

    public RelayCommand CreateVirtual1Command { get; }

    public RelayCommand CreateVirtual2Command { get; }

    public RelayCommand EmitSyntheticVirtualTestCommand { get; }

    public RelayCommand NeutralizeVirtualsCommand { get; }

    public RelayCommand RemoveVirtualsCommand { get; }

    public RelayCommand StartRealRoutingCommand { get; }

    public RelayCommand StopRealRoutingCommand { get; }

    public RelayCommand EmergencyStopCommand { get; }

    public RelayCommand NeutralizeRealVirtualsCommand { get; }

    public RelayCommand RemoveRealVirtualsCommand { get; }

    public RelayCommand ActivateGameModeCommand { get; }

    public RelayCommand StartSupervisedDiagnosticCommand { get; }

    public RelayCommand DeactivateGameModeCommand { get; }

    public RelayCommand ToggleGameModeCommand { get; }

    public RelayCommand RefreshHidHideCommand { get; }

    public RelayCommand RecoverIsolationCommand { get; }

    public RelayCommand ApplyGlobalHotkeyCommand { get; }

    public RelayCommand OpenLogsFolderCommand { get; }

    public RelayCommand ExportDiagnosticsCommand { get; }

    public RelayCommand ClearHistoricalLogsCommand { get; }

    public RelayCommand DiagnoseOrphanStateCommand { get; }

    public RelayCommand RestoreOrphanBaselineCommand { get; }

    public RelayCommand ExportConfigurationCommand { get; }

    public RelayCommand ImportConfigurationCommand { get; }

    public RelayCommand RestoreFactoryDefaultsCommand { get; }

    public event Action<string>? GlobalHotkeyRegistrationRequested;

    public event Action? OperationalStatusChanged;

    public RelayCommand UndoCommand { get; }

    public RelayCommand RedoCommand { get; }

    public RelayCommand ResetSingleInputCommand { get; }

    public RelayCommand ResetAllMappingsCommand { get; }

    public RelayCommand SaveEditorProfileCommand { get; }

    public RelayCommand CreateProfileCommand { get; }

    public RelayCommand RenameProfileCommand { get; }

    public RelayCommand DuplicateProfileCommand { get; }

    public RelayCommand DeleteProfileCommand { get; }

    public RelayCommand ImportProfileCommand { get; }

    public RelayCommand ExportProfileCommand { get; }

    public RelayCommand AssignSelectedProfileCommand { get; }

    public RelayCommand SavePreferencesCommand { get; }

    public AppSection CurrentSection
    {
        get => _currentSection;
        private set
        {
            if (SetProperty(ref _currentSection, value))
            {
                OnPropertyChanged(nameof(IsHomeVisible));
                OnPropertyChanged(nameof(IsControllersVisible));
                OnPropertyChanged(nameof(IsTemplatesVisible));
                OnPropertyChanged(nameof(IsEditorVisible));
                OnPropertyChanged(nameof(IsProfilesVisible));
                OnPropertyChanged(nameof(IsDiagnosticsVisible));
                OnPropertyChanged(nameof(IsSettingsVisible));
            }
        }
    }

    public bool IsHomeVisible => _currentSection == AppSection.Home;

    public bool IsControllersVisible => _currentSection == AppSection.Controllers;

    public bool IsTemplatesVisible => _currentSection == AppSection.Templates;

    public bool IsEditorVisible => _currentSection == AppSection.Editor;

    public bool IsProfilesVisible => _currentSection == AppSection.Profiles;

    public bool IsDiagnosticsVisible => _currentSection == AppSection.Diagnostics;

    public bool IsSettingsVisible => _currentSection == AppSection.Settings;

    public CaptureMode ActiveMode
    {
        get => _activeMode;
        private set
        {
            if (SetProperty(ref _activeMode, value))
            {
                OnPropertyChanged(nameof(ActiveModeDisplayName));
                OnPropertyChanged(nameof(IsSimulatedMode));
                OnPropertyChanged(nameof(IsGameInputMode));
                OnPropertyChanged(nameof(IsDirectHidMode));
                OnPropertyChanged(nameof(FooterConnectionLabel));
            }
        }
    }

    public bool IsSimulatedMode => _activeMode == CaptureMode.Simulated;

    public bool IsGameInputMode => _activeMode == CaptureMode.GameInputV4;

    public bool IsDirectHidMode => _activeMode == CaptureMode.DirectHid;

    public string ActiveModeDisplayName =>
        _activeMode switch
        {
            CaptureMode.GameInputV4 => "GameInput v4",
            CaptureMode.DirectHid => "Direct HID",
            _ => "Simulado"
        };

    public string FooterConnectionLabel
    {
        get
        {
            if (_activeMode == CaptureMode.Simulated)
            {
                return "Simulado";
            }

            var first = Controllers.FirstOrDefault(c => c.IsConnected);
            return first?.ConnectionType ?? "Sin conexión";
        }
    }

    public bool IsLearningMode
    {
        get => _isLearningMode;
        set
        {
            if (SetProperty(ref _isLearningMode, value))
            {
                _lastLearningButtons = _selectedController?.InputState.Buttons ?? GamepadButtons.None;
            }
        }
    }

    public ControllerLayoutId DefaultLayout
    {
        get => _defaultLayout;
        set => SetProperty(ref _defaultLayout, value);
    }

    public int UiRefreshIntervalMs
    {
        get => _uiRefreshIntervalMs;
        set
        {
            var clamped = Math.Clamp(value, 16, 100);
            if (SetProperty(ref _uiRefreshIntervalMs, clamped))
            {
                _timer.Interval = TimeSpan.FromMilliseconds(clamped);
            }
        }
    }

    public string ProfileDirectoryPath => _profileStore.DirectoryPath;

    public bool HasControllers => Controllers.Count > 0;

    public bool HasNoControllers => Controllers.Count == 0;

    public int ConnectedControllersCount => Controllers.Count(c => c.IsConnected);

    public string ConnectedControllersSummary =>
        ActiveMode == CaptureMode.Simulated
            ? SpanishText.FormatSimulatedControllers(ConnectedControllersCount)
            : SpanishText.FormatConnectedControllers(ConnectedControllersCount);

    public string ActiveProfileLabel => EditingProfile?.Name ?? SelectedProfile?.Name ?? "Predeterminado";

    public ProfileItemViewModel? ActiveEditorProfileItem
    {
        get => EditingProfile;
        set
        {
            if (value is null || ReferenceEquals(value, EditingProfile))
            {
                return;
            }

            if (_selectedController is not null)
            {
                _selectedController.SetAssignedProfileSilent(value.ProfileId, value.Name);
                ApplyProfileToCoordinator(_selectedController.PersistentKey, value.ProfileId);
                _ = SavePreferencesAsync();
            }

            EditingProfile = value;
            _editHistory = new MappingEditHistory(value.Profile);
            HasUnsavedEditorChanges = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ActiveProfileLabel));
            RefreshEditorIndicators();
            SyncSelectedTargetFromProfile();
        }
    }

    public ControllerCardViewModel? SelectedController
    {
        get => _selectedController;
        set
        {
            if (SetProperty(ref _selectedController, value))
            {
                foreach (var c in Controllers)
                {
                    c.IsSelectedInEditor = ReferenceEquals(c, value);
                }

                OnPropertyChanged(nameof(EditorLayoutId));
                OnPropertyChanged(nameof(EditorLayoutName));
                OnPropertyChanged(nameof(EditorLiveState));
                OnPropertyChanged(nameof(EditorOutputState));
                OnPropertyChanged(nameof(EditorControllerTitle));
                OnPropertyChanged(nameof(EditorControllerConnected));
                OnPropertyChanged(nameof(EditorVirtualTargetLabel));
                OnPropertyChanged(nameof(EditorLayoutNotice));
                RefreshGallerySelection();
                RebuildTargetOptions();
                LoadAssignedProfileIntoEditor();
                RefreshEditorSymbols();
            }
        }
    }

    public string EditorLayoutName => ControllerArtworkCatalog.Get(EditorLayoutId).DisplayName;

    public ControllerLayoutId EditorLayoutId
    {
        get => _selectedController?.VisualLayout ?? _defaultLayout;
        set
        {
            if (_selectedController is not null)
            {
                _selectedController.VisualLayout = value;
                _ = SavePreferencesAsync();
            }
            else
            {
                DefaultLayout = value;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(EditorLayoutName));
            OnPropertyChanged(nameof(EditorLayoutNotice));
            OnPropertyChanged(nameof(SelectedInputDisplayLabel));
            OnPropertyChanged(nameof(SelectedInputEquivalence));
            RefreshGallerySelection();
            RebuildTargetOptions();
            RefreshEditorSymbols();
        }
    }

    public string EditorLayoutNotice
    {
        get
        {
            var layout = ControllerLayoutCatalog.Get(EditorLayoutId);
            return layout.IsFullyImplemented
                ? $"Plantilla visual: {layout.DisplayName}. Cambiarla no altera las reglas de remapeo."
                : $"Plantilla visual: {layout.DisplayName} (vista previa basada en plantilla equivalente; sin garantía física).";
        }
    }

    public string EditorControllerTitle =>
        _selectedController?.CustomName ?? "Sin mando seleccionado";

    public bool EditorControllerConnected => _selectedController?.IsConnected ?? false;

    public string EditorVirtualTargetLabel =>
        _selectedController is null
            ? OperationalTitle
            : (IsRealRoutingActive
                ? $"Salida real: Xbox 360 virtual ({_selectedController.CustomName})"
                : VirtualOutputTarget.Preview(_selectedController.PersistentKey).DisplayName);

    public GamepadState EditorLiveState => _selectedController?.InputState ?? GamepadState.Neutral;

    public GamepadState EditorOutputState => _selectedController?.OutputState ?? GamepadState.Neutral;

    public LogicalInput SelectedLogicalInput
    {
        get => _selectedLogicalInput;
        set
        {
            if (SetProperty(ref _selectedLogicalInput, value))
            {
                OnPropertyChanged(nameof(SelectedInputDisplayLabel));
                OnPropertyChanged(nameof(SelectedInputEquivalence));
                OnPropertyChanged(nameof(IsSelectedInputTrigger));
                RebuildTargetOptions();
                SyncSelectedTargetFromProfile();
                RefreshEditorSymbols();
            }
        }
    }

    public string SelectedInputDisplayLabel =>
        ControllerLayoutCatalog.GetLogicalInputLabel(_selectedLogicalInput);

    public string SelectedInputShortSymbol =>
        ControllerLayoutCatalog.GetLogicalInputLabel(_selectedLogicalInput);

    public string SelectedInputClarificationNote =>
        ControllerLayoutCatalog.GetInputClarificationNote(_selectedLogicalInput, EditorLayoutId);

    public string SelectedTargetShortSymbol =>
        ControllerLayoutCatalog.GetShortSymbol(_selectedTargetInput, ControllerLayoutId.Xbox360);

    public string SelectedTargetDisplayLabel =>
        ControllerLayoutCatalog.GetDisplayLabel(_selectedTargetInput, ControllerLayoutId.Xbox360);

    public string EditorCalloutText =>
        $"{SelectedInputShortSymbol} → {SelectedTargetShortSymbol}";

    public string SelectedInputEquivalence =>
        ControllerLayoutCatalog.GetEquivalenceLabel(_selectedTargetInput);

    public bool IsSelectedInputTrigger => ControllerLayoutCatalog.IsTrigger(_selectedLogicalInput);

    public LogicalInput SelectedTargetInput
    {
        get => _selectedTargetInput;
        set
        {
            if (SetProperty(ref _selectedTargetInput, value))
            {
                if (!_suppressSelectionSync)
                {
                    ApplySelectedMappingRule(value, _selectedTriggerThreshold);
                }

                RefreshEditorSymbols();
            }
        }
    }

    public byte SelectedTriggerThreshold
    {
        get => _selectedTriggerThreshold;
        set
        {
            if (SetProperty(ref _selectedTriggerThreshold, value) && !_suppressSelectionSync && IsSelectedInputTrigger)
            {
                ApplySelectedMappingRule(_selectedTargetInput, value);
            }
        }
    }

    public HashSet<LogicalInput> RemappedInputs
    {
        get => _remappedInputs;
        private set => SetProperty(ref _remappedInputs, value);
    }

    public bool HasUnsavedEditorChanges
    {
        get => _hasUnsavedEditorChanges;
        private set => SetProperty(ref _hasUnsavedEditorChanges, value);
    }

    public bool CanUndo => _editHistory?.CanUndo ?? false;

    public bool CanRedo => _editHistory?.CanRedo ?? false;

    public string EditorConflictText
    {
        get => _editorConflictText;
        private set => SetProperty(ref _editorConflictText, value);
    }

    public bool EditorHasConflicts
    {
        get => _editorHasConflicts;
        private set => SetProperty(ref _editorHasConflicts, value);
    }

    public ProfileItemViewModel? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetProperty(ref _selectedProfile, value))
            {
                EditableProfileName = value?.Name ?? string.Empty;
            }
        }
    }

    public ProfileItemViewModel? EditingProfile
    {
        get => _editingProfile;
        private set => SetProperty(ref _editingProfile, value);
    }

    public string EditableProfileName
    {
        get => _editableProfileName;
        set => SetProperty(ref _editableProfileName, value);
    }

    public string NewProfileName
    {
        get => _newProfileName;
        set => SetProperty(ref _newProfileName, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set => SetProperty(ref _isRunning, value);
    }

    public long SampleCount
    {
        get => _sampleCount;
        private set => SetProperty(ref _sampleCount, value);
    }

    public int NeutralizeCount => _session.PreviewNeutralizeCount;

    public bool IsRealRoutingActive => _session.IsRealRoutingActive;

    public int RealRouteCount
    {
        get => _realRouteCount;
        set
        {
            if (SetProperty(ref _realRouteCount, Math.Clamp(value, 1, 2)))
            {
                OnPropertyChanged(nameof(IsSecondRouteEnabled));
            }
        }
    }

    public bool IsSecondRouteEnabled => _realRouteCount == 2;

    public ControllerCardViewModel? RealRouteController1
    {
        get => _realRouteController1;
        set => SetProperty(ref _realRouteController1, value);
    }

    public ControllerCardViewModel? RealRouteController2
    {
        get => _realRouteController2;
        set => SetProperty(ref _realRouteController2, value);
    }

    public ProfileItemViewModel? RealRouteProfile1
    {
        get => _realRouteProfile1;
        set => SetProperty(ref _realRouteProfile1, value);
    }

    public ProfileItemViewModel? RealRouteProfile2
    {
        get => _realRouteProfile2;
        set => SetProperty(ref _realRouteProfile2, value);
    }

    public string EmergencyHotkeyText
    {
        get => _emergencyHotkeyText;
        set => SetProperty(ref _emergencyHotkeyText, value);
    }

    public string RealRoutingStatus
    {
        get => _realRoutingStatus;
        private set => SetProperty(ref _realRoutingStatus, value);
    }

    public string RealRoute1Summary
    {
        get => _realRoute1Summary;
        private set => SetProperty(ref _realRoute1Summary, value);
    }

    public string RealRoute2Summary
    {
        get => _realRoute2Summary;
        private set => SetProperty(ref _realRoute2Summary, value);
    }

    public string EngineMetricsSummary
    {
        get => _engineMetricsSummary;
        private set => SetProperty(ref _engineMetricsSummary, value);
    }

    public OperationalMode CurrentOperationalMode => _session.CurrentOperationalMode;

    public OperationalStatusInfo CurrentOperationalStatus => _session.CurrentOperationalStatus;

    public string OperationalTitle => _session.CurrentOperationalStatus.Title;

    public string OperationalDescription => _session.CurrentOperationalStatus.Description;

    public OperationalTone OperationalTone => _session.CurrentOperationalStatus.Tone;

    public bool IsGameModeActive => _session.IsGameModeActive;

    public bool IsSupervisedDiagnosticActive => _session.IsSupervisedDiagnosticActive;

    public bool IsAnyRealRoutingActive => _session.IsRealRoutingActive || _session.IsGameModeActive || _session.IsSupervisedDiagnosticActive;

    public bool IsNotAnyRealRoutingActive => !IsAnyRealRoutingActive;

    public bool CanActivateGameMode =>
        !IsAnyRealRoutingActive
        && !HasPendingRecovery
        && CurrentOperationalMode != OperationalMode.RecoveryRequired
        && _session.ResidualVirtualDeviceIds.Count == 0;

    public bool IsNotGameModeActive => !_session.IsGameModeActive;

    public bool CanOfferSupervisedRetry => _session.LastActivationCanOfferSupervised && !IsAnyRealRoutingActive;

    public string PrimarySessionButtonText =>
        IsGameModeActive
            ? "Desactivar modo juego"
            : (IsSupervisedDiagnosticActive
                ? "Detener diagnóstico supervisado"
                : (IsRealRoutingActive ? "Detener enrutamiento" : "ACTIVAR MODO JUEGO"));

    public string TrayToggleActionLabel =>
        IsAnyRealRoutingActive ? PrimarySessionButtonText : "Activar modo juego";

    public string BackupStatusMessage
    {
        get => _backupStatusMessage;
        private set => SetProperty(ref _backupStatusMessage, value);
    }

    public bool IncludePhysicalKeysInExport
    {
        get => _includePhysicalKeysInExport;
        set => SetProperty(ref _includePhysicalKeysInExport, value);
    }

    public bool IsRemapTraceEnabled
    {
        get => _logger.IsRemapTraceEnabled;
        set
        {
            if (_logger.IsRemapTraceEnabled == value)
            {
                return;
            }

            _logger.IsRemapTraceEnabled = value;
            _logger.MinimumLevel = value ? StructuredLogLevel.Trace : StructuredLogLevel.Information;
            _logger.Log(
                StructuredLogLevel.Information,
                "Logging",
                value ? "RemapTraceEnabled" : "RemapTraceDisabled",
                value ? "Depuración de remapeo activada." : "Depuración de remapeo desactivada.");
            LogStatusMessage = value
                ? "Traza de remapeo ACTIVA (nivel Trace en JSONL)."
                : "Traza de remapeo desactivada (nivel Information).";
            OnPropertyChanged();
        }
    }

    public bool AllowSupervisedDiagnosticSession
    {
        get => _session.AllowSupervisedDiagnosticSession;
        set
        {
            if (_session.AllowSupervisedDiagnosticSession == value)
            {
                return;
            }

            _session.AllowSupervisedDiagnosticSession = value;
            _logger.Log(
                StructuredLogLevel.Warning,
                "GameMode",
                "SupervisedOptionChanged",
                value
                    ? "Usuario habilitó sesión de diagnóstico supervisada para RawInput pendiente."
                    : "Usuario deshabilitó sesión de diagnóstico supervisada.");
            OnPropertyChanged();
        }
    }

    public string LogSessionId => _logger.SessionId;

    public long LogWrittenCount => _logger.WrittenCount;

    public long LogDroppedCount => _logger.DroppedCount;

    public string LogsDirectoryPath => _logger.LogsDirectory;

    public string LogStatusMessage
    {
        get => _logStatusMessage;
        private set => SetProperty(ref _logStatusMessage, value);
    }

    public bool AnonymizeDiagnosticExport
    {
        get => _anonymizeDiagnosticExport;
        set => SetProperty(ref _anonymizeDiagnosticExport, value);
    }

    public bool HasOrphanHidHideState
    {
        get => _hasOrphanHidHideState;
        private set => SetProperty(ref _hasOrphanHidHideState, value);
    }

    public bool UseHidHideIsolation
    {
        get => _useHidHideIsolation;
        set
        {
            if (SetProperty(ref _useHidHideIsolation, value))
            {
                OnPropertyChanged(nameof(GameModeSummaryText));
            }
        }
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set => SetProperty(ref _minimizeToTray, value);
    }

    public string GlobalEmergencyHotkeyText
    {
        get => _globalEmergencyHotkeyText;
        set => SetProperty(ref _globalEmergencyHotkeyText, value);
    }

    public string GlobalHotkeyStatus
    {
        get => _globalHotkeyStatus;
        set => SetProperty(ref _globalHotkeyStatus, value);
    }

    public string HidHideStatusText
    {
        get => _hidHideStatusText;
        private set => SetProperty(ref _hidHideStatusText, value);
    }

    public string IsolationRecoveryStatus
    {
        get => _isolationRecoveryStatus;
        private set => SetProperty(ref _isolationRecoveryStatus, value);
    }

    public bool HasPendingRecovery
    {
        get => _hasPendingRecovery;
        private set => SetProperty(ref _hasPendingRecovery, value);
    }

    public string GameModeSummaryText
    {
        get
        {
            var r1 = RealRouteController1 is null
                ? "Mando 1 → Sin seleccionar"
                : $"{RealRouteController1.CustomName} → {RealRouteProfile1?.Name ?? "Predeterminado"}";
            var r2 = RealRouteCount == 2
                ? (RealRouteController2 is null
                    ? "\nMando 2 → Sin seleccionar"
                    : $"\nMando 2 → {RealRouteController2.CustomName} · {RealRouteProfile2?.Name ?? "Predeterminado"}")
                : string.Empty;
            var iso = _useHidHideIsolation
                ? (_session.Isolation.DetectInstallation().IsInstalled ? "HidHide detectado (se verificará externamente al activar)" : "HidHide no disponible")
                : "Sin aislamiento (solo experimental)";
            return $"{r1}{r2}\nSalida → Xbox 360 virtual ({SpanishText.FormatRoutes(RealRouteCount)})\nAislamiento → {iso}";
        }
    }

    public string ActiveRoutesBadgeText => SpanishText.FormatRoutes(RealRouteCount);

    public string PhysicalIsolationWarning =>
        "Los mandos físicos y virtuales pueden ser visibles simultáneamente para otras aplicaciones.";

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string TelemetrySummary
    {
        get => _telemetrySummary;
        private set => SetProperty(ref _telemetrySummary, value);
    }

    public string XInputDiagnostics
    {
        get => _xinputDiagnostics;
        private set => SetProperty(ref _xinputDiagnostics, value);
    }

    public string RejectedSummary
    {
        get => _rejectedSummary;
        private set => SetProperty(ref _rejectedSummary, value);
    }

    public string VirtualLabStatus
    {
        get => _virtualLabStatus;
        private set => SetProperty(ref _virtualLabStatus, value);
    }

    public string LifecycleLogText
    {
        get => _lifecycleLogText;
        private set => SetProperty(ref _lifecycleLogText, value);
    }

    public bool TryNavigate(AppSection target)
    {
        if (_currentSection == AppSection.Editor && target != AppSection.Editor && HasUnsavedEditorChanges)
        {
            var answer = MessageBox.Show(
                "Tienes cambios sin guardar en el Editor de mapeo. ¿Quieres guardarlos antes de salir?",
                "Cambios pendientes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (answer == MessageBoxResult.Cancel)
            {
                return false;
            }

            if (answer == MessageBoxResult.Yes)
            {
                _ = SaveEditorProfileAsync();
            }
            else
            {
                HasUnsavedEditorChanges = false;
                LoadAssignedProfileIntoEditor();
            }
        }

        CurrentSection = target;
        return true;
    }

    private async Task InitializeAsync()
    {
        var savedPrefs = await _preferencesStore.LoadAllAsync(CancellationToken.None);
        foreach (var pref in savedPrefs)
        {
            _preferencesByKey[pref.PersistentKey] = pref;
        }

        var loadedProfiles = await _profileStore.ListAsync(CancellationToken.None);
        if (loadedProfiles.Count == 0)
        {
            foreach (var seed in DefaultProfilesFactory.CreateSeedProfiles())
            {
                await _profileStore.SaveAsync(seed, CancellationToken.None);
            }

            loadedProfiles = await _profileStore.ListAsync(CancellationToken.None);
        }

        Profiles.Clear();
        foreach (var profile in loadedProfiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            Profiles.Add(new ProfileItemViewModel(profile));
        }

        SelectedProfile = Profiles.FirstOrDefault(p => p.ProfileId == DefaultProfilesFactory.DefaultProfileId)
            ?? Profiles.FirstOrDefault();
        RealRouteProfile1 ??= Profiles.FirstOrDefault(p => p.ProfileId == DefaultProfilesFactory.EFootballExampleProfileId)
            ?? SelectedProfile;
        RealRouteProfile2 ??= SelectedProfile;

        RefreshHidHideStatus();
        await DiagnoseOrphanStateAsync();

        await _session.StartPreviewEngineAsync();
        NotifyOperationalStatusChanged();
        _timer.Start();
        RefreshUiFromSnapshot();
    }

    public async Task SwitchModeAsync(CaptureMode mode)
    {
        if (ActiveMode == mode)
        {
            return;
        }

        if (IsRealRoutingActive)
        {
            await StopRealRoutingAsync();
        }

        ActiveMode = mode;
        _uiRefreshMetrics.Reset();
        Controllers.Clear();
        SelectedController = null;
        RealRouteController1 = null;
        RealRouteController2 = null;
        StatusMessage = await _session.SwitchPreviewModeAsync(mode);
        NotifyOperationalStatusChanged();
        OnPropertyChanged(nameof(HasControllers));
        OnPropertyChanged(nameof(HasNoControllers));
        OnPropertyChanged(nameof(ConnectedControllersCount));
        OnPropertyChanged(nameof(ConnectedControllersSummary));
        OnPropertyChanged(nameof(FooterConnectionLabel));
        OnPropertyChanged(nameof(NeutralizeCount));
        RefreshUiFromSnapshot();
    }

    public Task StepAsync()
    {
        RefreshUiFromSnapshot();
        return Task.CompletedTask;
    }

    private void RefreshUiFromSnapshot()
    {
        var snapshots = _session.CurrentDisplaySnapshots;
        var tick = Stopwatch.GetTimestamp();
        _uiRefreshMetrics.RecordSample(tick);

        var rejectedCount = 0;

        foreach (var snapshot in snapshots)
        {
            if (snapshot.Status is DeviceProcessingStatus.IgnoredAmbiguous or DeviceProcessingStatus.IgnoredVirtual)
            {
                rejectedCount++;
                continue;
            }

            var key = snapshot.Identity.PersistentKey;
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            var card = Controllers.FirstOrDefault(c => string.Equals(c.PersistentKey, key, StringComparison.OrdinalIgnoreCase));
            if (card is null)
            {
                var pref = _preferencesByKey.TryGetValue(key, out var stored)
                    ? stored
                    : new DevicePreferences(
                        key,
                        $"Mando {Controllers.Count + 1}",
                        _defaultLayout,
                        DefaultProfilesFactory.DefaultProfileId);

                var profileName = Profiles.FirstOrDefault(p => p.ProfileId == pref.AssignedProfileId)?.Name ?? "Predeterminado";
                card = new ControllerCardViewModel(
                    key,
                    pref.CustomName,
                    pref.VisualLayout,
                    pref.AssignedProfileId,
                    profileName,
                    ResolveConnectionType(snapshot))
                {
                    Renamed = renamedCard =>
                    {
                        _ = SavePreferencesAsync();
                    },
                    AssignedProfileChanged = OnCardProfileChanged
                };
                Controllers.Add(card);
                ApplyProfileToCoordinator(key, pref.AssignedProfileId);

                if (SelectedController is null)
                {
                    SelectedController = card;
                }

                if (RealRouteController1 is null)
                {
                    RealRouteController1 = card;
                    RealRouteProfile1 = Profiles.FirstOrDefault(p => p.ProfileId == card.AssignedProfileId) ?? RealRouteProfile1;
                }
                else if (RealRouteController2 is null && !ReferenceEquals(RealRouteController1, card))
                {
                    RealRouteController2 = card;
                    RealRouteProfile2 = Profiles.FirstOrDefault(p => p.ProfileId == card.AssignedProfileId) ?? RealRouteProfile2;
                    if (RealRouteCount < 2)
                    {
                        RealRouteCount = 2;
                    }
                }
            }

            card.UpdateFrom(snapshot, ResolveConnectionType(snapshot));
        }

        if (_isLearningMode && _selectedController is not null && _selectedController.IsConnected)
        {
            TryCaptureLearningButton(_selectedController.InputState);
        }

        OnPropertyChanged(nameof(HasControllers));
        OnPropertyChanged(nameof(HasNoControllers));
        OnPropertyChanged(nameof(ConnectedControllersCount));
        OnPropertyChanged(nameof(ConnectedControllersSummary));
        OnPropertyChanged(nameof(FooterConnectionLabel));
        OnPropertyChanged(nameof(EditorLiveState));
        OnPropertyChanged(nameof(EditorOutputState));
        OnPropertyChanged(nameof(EditorControllerConnected));
        OnPropertyChanged(nameof(IsRealRoutingActive));

        UpdateRouteSummaries();
        NotifyOperationalStatusChanged();
        OnPropertyChanged(nameof(GameModeSummaryText));
        OnPropertyChanged(nameof(ActiveRoutesBadgeText));
        RejectedSummary = $"Nodos rechazados (fail-closed): {rejectedCount}";
        SampleCount++;
        OnPropertyChanged(nameof(NeutralizeCount));

        if (_lastDiagnosticTick == 0 || (tick - _lastDiagnosticTick) * 1000.0 / Stopwatch.Frequency >= 400.0)
        {
            _lastDiagnosticTick = tick;
            UpdateTelemetryAndDiagnostics();
        }
    }

    private string ResolveConnectionType(DevicePipelineSnapshot snapshot)
    {
        if (ActiveMode == CaptureMode.Simulated)
        {
            return "Simulado";
        }

        var instanceId = snapshot.Identity.InstanceId;
        if (instanceId.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase))
        {
            return "Bluetooth";
        }

        if (instanceId.StartsWith("USB", StringComparison.OrdinalIgnoreCase)
            || instanceId.StartsWith("HID\\VID_", StringComparison.OrdinalIgnoreCase))
        {
            return "USB";
        }

        return "Desconocido";
    }

    private void LoadAssignedProfileIntoEditor()
    {
        var profileId = _selectedController?.AssignedProfileId ?? DefaultProfilesFactory.DefaultProfileId;
        var item = Profiles.FirstOrDefault(p => p.ProfileId == profileId) ?? Profiles.FirstOrDefault();
        if (item is null)
        {
            return;
        }

        EditingProfile = item;
        _editHistory = new MappingEditHistory(item.Profile);
        HasUnsavedEditorChanges = false;
        OnPropertyChanged(nameof(ActiveEditorProfileItem));
        OnPropertyChanged(nameof(ActiveProfileLabel));
        RefreshEditorIndicators();
        SyncSelectedTargetFromProfile();
        RefreshEditorSymbols();
    }

    private void BuildGalleryTemplates()
    {
        GalleryTemplates.Clear();
        foreach (var artwork in ControllerArtworkCatalog.GalleryCards)
        {
            GalleryTemplates.Add(new GalleryTemplateItemViewModel(
                artwork.LayoutId,
                artwork.DisplayName,
                artwork.Nomenclature,
                ControllerArtworkCatalog.LoadBitmap(artwork.PackUri),
                IsGalleryLayoutSelected(artwork.LayoutId)));
        }
    }

    private void RefreshGallerySelection()
    {
        foreach (var item in GalleryTemplates)
        {
            item.IsSelected = IsGalleryLayoutSelected(item.LayoutId);
        }
    }

    private bool IsGalleryLayoutSelected(ControllerLayoutId cardLayoutId)
    {
        var active = EditorLayoutId;
        if (cardLayoutId == ControllerLayoutId.XboxSeries)
        {
            return active is ControllerLayoutId.XboxSeries or ControllerLayoutId.XboxOne;
        }

        return active == cardLayoutId;
    }

    private void RefreshEditorSymbols()
    {
        OnPropertyChanged(nameof(SelectedInputDisplayLabel));
        OnPropertyChanged(nameof(SelectedInputShortSymbol));
        OnPropertyChanged(nameof(SelectedInputClarificationNote));
        OnPropertyChanged(nameof(SelectedTargetShortSymbol));
        OnPropertyChanged(nameof(SelectedTargetDisplayLabel));
        OnPropertyChanged(nameof(SelectedInputEquivalence));
        OnPropertyChanged(nameof(EditorCalloutText));
        foreach (var chip in VisualTargetButtons)
        {
            chip.IsSelected = chip.Input == _selectedTargetInput;
        }
    }

    private void TryCaptureLearningButton(GamepadState state)
    {
        var newlyPressed = state.Buttons & ~_lastLearningButtons;
        _lastLearningButtons = state.Buttons;
        if (newlyPressed != GamepadButtons.None)
        {
            SelectedLogicalInput = FindLogicalInputForFirstButton(newlyPressed);
            IsLearningMode = false;
            StatusMessage = $"Botón detectado: {SelectedInputDisplayLabel}.";
            return;
        }

        if (state.Triggers.Left > 120)
        {
            SelectedLogicalInput = LogicalInput.LeftTrigger;
            IsLearningMode = false;
            StatusMessage = $"Gatillo detectado: {SelectedInputDisplayLabel}.";
        }
        else if (state.Triggers.Right > 120)
        {
            SelectedLogicalInput = LogicalInput.RightTrigger;
            IsLearningMode = false;
            StatusMessage = $"Gatillo detectado: {SelectedInputDisplayLabel}.";
        }
    }

    private static LogicalInput FindLogicalInputForFirstButton(GamepadButtons buttons)
    {
        foreach (LogicalInput input in Enum.GetValues<LogicalInput>())
        {
            var btn = ControllerLayoutCatalog.ToGamepadButton(input);
            if (btn != GamepadButtons.None && (buttons & btn) != 0)
            {
                return input;
            }
        }

        return LogicalInput.A;
    }

    private void OnCardProfileChanged(ControllerCardViewModel card, string newProfileId)
    {
        var profile = Profiles.FirstOrDefault(p => p.ProfileId == newProfileId);
        if (profile is null)
        {
            return;
        }

        card.AssignedProfileName = profile.Name;
        ApplyProfileToCoordinator(card.PersistentKey, newProfileId);
        _ = SavePreferencesAsync();
        if (ReferenceEquals(card, _selectedController))
        {
            LoadAssignedProfileIntoEditor();
        }

        if (ReferenceEquals(card, RealRouteController1))
        {
            RealRouteProfile1 = profile;
        }
        else if (ReferenceEquals(card, RealRouteController2))
        {
            RealRouteProfile2 = profile;
        }

        OnPropertyChanged(nameof(GameModeSummaryText));
        StatusMessage = $"Perfil '{profile.Name}' asignado a '{card.CustomName}'.";
    }

    private void RebuildTargetOptions()
    {
        var layout = EditorLayoutId;
        TargetOptions.Clear();
        VisualTargetButtons.Clear();

        if (ControllerLayoutCatalog.IsTrigger(_selectedLogicalInput))
        {
            var lt = LogicalInput.LeftTrigger;
            var rt = LogicalInput.RightTrigger;
            TargetOptions.Add(new InputTargetOption(lt, ControllerLayoutCatalog.GetDisplayLabel(lt, layout)));
            TargetOptions.Add(new InputTargetOption(rt, ControllerLayoutCatalog.GetDisplayLabel(rt, layout)));
            VisualTargetButtons.Add(new VisualTargetChipViewModel(lt, ControllerLayoutCatalog.GetShortSymbol(lt, ControllerLayoutId.Xbox360), ControllerLayoutCatalog.GetDisplayLabel(lt, ControllerLayoutId.Xbox360), _selectedTargetInput == lt));
            VisualTargetButtons.Add(new VisualTargetChipViewModel(rt, ControllerLayoutCatalog.GetShortSymbol(rt, ControllerLayoutId.Xbox360), ControllerLayoutCatalog.GetDisplayLabel(rt, ControllerLayoutId.Xbox360), _selectedTargetInput == rt));
            return;
        }

        foreach (LogicalInput input in Enum.GetValues<LogicalInput>())
        {
            if (!ControllerLayoutCatalog.IsTrigger(input))
            {
                TargetOptions.Add(new InputTargetOption(input, ControllerLayoutCatalog.GetDisplayLabel(input, layout)));
                VisualTargetButtons.Add(new VisualTargetChipViewModel(
                    input,
                    ControllerLayoutCatalog.GetShortSymbol(input, ControllerLayoutId.Xbox360),
                    ControllerLayoutCatalog.GetDisplayLabel(input, ControllerLayoutId.Xbox360),
                    _selectedTargetInput == input));
            }
        }

        OnPropertyChanged(nameof(SelectedTargetInput));
    }

    private void SyncSelectedTargetFromProfile()
    {
        if (_editHistory is null)
        {
            return;
        }

        _suppressSelectionSync = true;
        try
        {
            var profile = _editHistory.Current;
            if (ControllerLayoutCatalog.IsTrigger(_selectedLogicalInput))
            {
                var src = ControllerLayoutCatalog.ToTriggerSource(_selectedLogicalInput);
                var rule = profile.TriggerRules.FirstOrDefault(r => r.Source == src);
                SelectedTargetInput = rule is null
                    ? _selectedLogicalInput
                    : (rule.Target == TriggerTarget.Left ? LogicalInput.LeftTrigger : LogicalInput.RightTrigger);
                SelectedTriggerThreshold = rule?.ActivationThreshold ?? 0;
            }
            else
            {
                var srcBtn = ControllerLayoutCatalog.ToGamepadButton(_selectedLogicalInput);
                var rule = profile.ButtonRules.FirstOrDefault(r => r.Source == srcBtn);
                SelectedTargetInput = rule is null
                    ? _selectedLogicalInput
                    : FindLogicalInputForButton(rule.Target);
                SelectedTriggerThreshold = 0;
            }
        }
        finally
        {
            _suppressSelectionSync = false;
            OnPropertyChanged(nameof(SelectedTargetInput));
            RefreshEditorSymbols();
        }
    }

    private void ApplySelectedMappingRule(LogicalInput target, byte threshold)
    {
        if (_editHistory is null || EditingProfile is null)
        {
            return;
        }

        var current = _editHistory.Current;
        MappingProfile updated;

        if (ControllerLayoutCatalog.IsTrigger(_selectedLogicalInput))
        {
            var src = ControllerLayoutCatalog.ToTriggerSource(_selectedLogicalInput);
            var tgt = ControllerLayoutCatalog.ToTriggerTarget(target);
            var rules = current.TriggerRules.Where(r => r.Source != src).ToList();
            if (target != _selectedLogicalInput || threshold > 0)
            {
                rules.Add(new TriggerMappingRule(src, tgt, threshold));
            }

            updated = current with { TriggerRules = rules };
        }
        else
        {
            var srcBtn = ControllerLayoutCatalog.ToGamepadButton(_selectedLogicalInput);
            var tgtBtn = ControllerLayoutCatalog.ToGamepadButton(target);
            var rules = current.ButtonRules.Where(r => r.Source != srcBtn).ToList();
            if (tgtBtn != srcBtn && tgtBtn != GamepadButtons.None)
            {
                rules.Add(new ButtonMappingRule(srcBtn, tgtBtn));
            }

            updated = current with { ButtonRules = rules };
        }

        CommitEditorProfile(updated);
    }

    private void CommitEditorProfile(MappingProfile updated)
    {
        if (_editHistory is null)
        {
            return;
        }

        _editHistory.Commit(updated);
        HasUnsavedEditorChanges = true;
        if (_selectedController is not null)
        {
            _session.SetProfile(updated with { TargetDeviceKey = _selectedController.PersistentKey });
        }

        RefreshEditorIndicators();
        StatusMessage = IsRealRoutingActive
            ? "Cambio aplicado en ruta activa (sin guardar)."
            : "Cambio aplicado en vista previa (sin guardar).";
    }

    private void UndoEdit()
    {
        if (_editHistory is null || !_editHistory.CanUndo)
        {
            return;
        }

        var prev = _editHistory.Undo();
        if (_selectedController is not null)
        {
            _session.SetProfile(prev with { TargetDeviceKey = _selectedController.PersistentKey });
        }

        HasUnsavedEditorChanges = true;
        RefreshEditorIndicators();
        SyncSelectedTargetFromProfile();
    }

    private void RedoEdit()
    {
        if (_editHistory is null || !_editHistory.CanRedo)
        {
            return;
        }

        var next = _editHistory.Redo();
        if (_selectedController is not null)
        {
            _session.SetProfile(next with { TargetDeviceKey = _selectedController.PersistentKey });
        }

        HasUnsavedEditorChanges = true;
        RefreshEditorIndicators();
        SyncSelectedTargetFromProfile();
    }

    private void ResetSelectedInput()
    {
        ApplySelectedMappingRule(_selectedLogicalInput, 0);
        SyncSelectedTargetFromProfile();
    }

    private void ResetAllMappings()
    {
        if (_editHistory is null)
        {
            return;
        }

        var cleared = _editHistory.Current with { ButtonRules = [], TriggerRules = [] };
        CommitEditorProfile(cleared);
        SyncSelectedTargetFromProfile();
    }

    private async Task SaveEditorProfileAsync()
    {
        if (_editHistory is null || EditingProfile is null)
        {
            return;
        }

        var profile = _editHistory.Current;
        await _profileStore.SaveAsync(profile, CancellationToken.None);
        EditingProfile.Profile = profile;
        EditingProfile.IsDirty = false;
        HasUnsavedEditorChanges = false;
        RefreshEditorIndicators();
        StatusMessage = $"Perfil '{profile.Name}' guardado localmente.";
    }

    private void RefreshEditorIndicators()
    {
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));

        if (_editHistory is null)
        {
            RemappedInputs = [];
            EditorHasConflicts = false;
            EditorConflictText = string.Empty;
            return;
        }

        var profile = _editHistory.Current;
        var set = new HashSet<LogicalInput>();
        foreach (var r in profile.ButtonRules)
        {
            if (r.Source != r.Target)
            {
                set.Add(FindLogicalInputForButton(r.Source));
            }
        }

        foreach (var r in profile.TriggerRules)
        {
            var src = r.Source == TriggerSource.Left ? LogicalInput.LeftTrigger : LogicalInput.RightTrigger;
            var tgt = r.Target == TriggerTarget.Left ? LogicalInput.LeftTrigger : LogicalInput.RightTrigger;
            if (src != tgt || r.ActivationThreshold > 0)
            {
                set.Add(src);
            }
        }

        RemappedInputs = set;
        var validation = ProfileValidator.Validate(profile);
        EditorHasConflicts = validation.Conflicts.Count > 0;
        EditorConflictText = EditorHasConflicts
            ? string.Join(" ", validation.Conflicts.Select(c => c.Message))
            : "Sin conflictos en las asignaciones actuales.";
    }

    private static LogicalInput FindLogicalInputForButton(GamepadButtons button)
    {
        foreach (LogicalInput input in Enum.GetValues<LogicalInput>())
        {
            if (ControllerLayoutCatalog.ToGamepadButton(input) == button)
            {
                return input;
            }
        }

        return LogicalInput.A;
    }

    private async Task CreateProfileAsync()
    {
        var name = string.IsNullOrWhiteSpace(NewProfileName) ? $"Perfil {Profiles.Count + 1}" : NewProfileName.Trim();
        var id = SanitizeProfileId(name);
        if (Profiles.Any(p => p.ProfileId == id))
        {
            id = $"{id}-{DateTime.UtcNow:HHmmss}";
        }

        var profile = MappingProfile.Identity(id, name, string.Empty);
        await _profileStore.SaveAsync(profile, CancellationToken.None);
        var item = new ProfileItemViewModel(profile);
        Profiles.Add(item);
        SelectedProfile = item;
        NewProfileName = string.Empty;
        StatusMessage = $"Perfil '{name}' creado.";
    }

    private async Task RenameSelectedProfileAsync()
    {
        if (SelectedProfile is null || string.IsNullOrWhiteSpace(EditableProfileName))
        {
            return;
        }

        var updated = SelectedProfile.Profile with { Name = EditableProfileName.Trim() };
        await _profileStore.SaveAsync(updated, CancellationToken.None);
        SelectedProfile.Profile = updated;
        UpdateControllerProfileNames();
        StatusMessage = $"Perfil renombrado a '{updated.Name}'.";
    }

    private async Task DuplicateSelectedProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var copyName = $"{SelectedProfile.Name} (Copia)";
        var copyId = $"{SanitizeProfileId(SelectedProfile.ProfileId)}-copia-{DateTime.UtcNow:HHmmss}";
        var copy = SelectedProfile.Profile with { ProfileId = copyId, Name = copyName };
        await _profileStore.SaveAsync(copy, CancellationToken.None);
        var item = new ProfileItemViewModel(copy);
        Profiles.Add(item);
        SelectedProfile = item;
        StatusMessage = $"Perfil duplicado como '{copyName}'.";
    }

    private async Task DeleteSelectedProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        if (Profiles.Count <= 1)
        {
            StatusMessage = "Debe existir al menos un perfil local.";
            return;
        }

        var confirm = MessageBox.Show(
            $"¿Eliminar definitivamente el perfil '{SelectedProfile.Name}'?",
            "Confirmar eliminación",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var target = SelectedProfile;
        await _profileStore.DeleteAsync(target.ProfileId, CancellationToken.None);
        Profiles.Remove(target);
        SelectedProfile = Profiles.FirstOrDefault();
        StatusMessage = $"Perfil '{target.Name}' eliminado.";
    }

    private async Task ImportProfileAsync()
    {
        if (IsAnyRealRoutingActive)
        {
            StatusMessage = "Bloqueado: detén el enrutamiento o diagnóstico supervisado antes de importar perfiles.";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = "Perfiles JSON (*.json)|*.json",
            Title = "Importar perfil"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        string rawJson;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > ProfileImportService.MaxProfileJsonBytes)
            {
                StatusMessage = $"El archivo excede el tamaño máximo permitido ({ProfileImportService.MaxProfileJsonBytes / 1024} KB).";
                _logger.Log(StructuredLogLevel.Warning, "Profile", "ImportRejected", StatusMessage, result: "TooLarge");
                return;
            }

            rawJson = await File.ReadAllTextAsync(dialog.FileName, CancellationToken.None);
        }
        catch (Exception ex)
        {
            StatusMessage = $"No se pudo leer el archivo JSON: {ex.Message}";
            _logger.Log(StructuredLogLevel.Error, "Profile", "ImportRejected", StatusMessage, result: "ReadError");
            return;
        }

        var validation = ProfileImportService.ValidateJson(rawJson, Profiles.Select(p => p.Profile).ToArray());
        if (!validation.IsValid || validation.Profile is null)
        {
            StatusMessage = $"Perfil rechazado: {validation.ErrorMessage}";
            _logger.Log(StructuredLogLevel.Warning, "Profile", "ImportRejected", validation.ErrorMessage, result: "Invalid");
            return;
        }

        var candidate = validation.Profile;
        if (validation.HasIdConflict)
        {
            var choice = MessageBox.Show(
                $"Ya existe un perfil con ID '{candidate.ProfileId}' ('{validation.ExistingProfileName}').\n\n" +
                $"Perfil a importar: {candidate.Name}\nReglas: {validation.RuleSummary}\n\n" +
                "Sí = Reemplazar (se crea respaldo .bak)\nNo = Importar como copia\nCancelar = Abortar",
                "Conflicto al importar perfil",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (choice == MessageBoxResult.Cancel)
            {
                _logger.Log(StructuredLogLevel.Information, "Profile", "ImportCancelled", $"Importación cancelada por usuario ({candidate.ProfileId}).", profileId: candidate.ProfileId, result: "Cancelled");
                StatusMessage = "Importación de perfil cancelada.";
                return;
            }

            if (choice == MessageBoxResult.No)
            {
                var copyId = ProfileImportService.BuildCopyProfileId(candidate.ProfileId, Profiles.Select(p => p.Profile).ToArray());
                candidate = candidate with { ProfileId = copyId, Name = $"{candidate.Name} (Copia)" };
            }
        }
        else
        {
            var confirm = MessageBox.Show(
                $"Vista previa del perfil:\n\nNombre: {candidate.Name}\nID: {candidate.ProfileId}\nReglas: {validation.RuleSummary}\n\n¿Importar este perfil?",
                "Confirmar importación",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                _logger.Log(StructuredLogLevel.Information, "Profile", "ImportCancelled", $"Importación cancelada por usuario ({candidate.ProfileId}).", profileId: candidate.ProfileId, result: "Cancelled");
                StatusMessage = "Importación de perfil cancelada.";
                return;
            }
        }

        string? backupPath = null;
        try
        {
            backupPath = _profileStore.CreateBackup(candidate.ProfileId);
            await _profileStore.SaveAsync(candidate, CancellationToken.None);
            var reloaded = await _profileStore.LoadAsync(candidate.ProfileId, CancellationToken.None);
            if (reloaded is null)
            {
                throw new InvalidOperationException("No se pudo verificar el perfil guardado tras la escritura.");
            }

            var existing = Profiles.FirstOrDefault(p => string.Equals(p.ProfileId, candidate.ProfileId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.Profile = reloaded;
                SelectedProfile = existing;
                UpdateControllerProfileNames();
                foreach (var card in Controllers.Where(c => string.Equals(c.AssignedProfileId, reloaded.ProfileId, StringComparison.OrdinalIgnoreCase)))
                {
                    ApplyProfileToCoordinator(card.PersistentKey, reloaded.ProfileId);
                }
            }
            else
            {
                var item = new ProfileItemViewModel(reloaded);
                Profiles.Add(item);
                SelectedProfile = item;
            }

            _logger.Log(StructuredLogLevel.Information, "Profile", "Imported", $"Perfil '{reloaded.Name}' importado ({validation.RuleSummary}).", profileId: reloaded.ProfileId, result: "OK");
            StatusMessage = $"Perfil '{reloaded.Name}' importado correctamente.";
        }
        catch (Exception ex)
        {
            if (backupPath is not null)
            {
                _profileStore.RestoreBackup(candidate.ProfileId, backupPath);
            }

            _logger.Log(StructuredLogLevel.Error, "Profile", "ImportRolledBack", ex.Message, profileId: candidate.ProfileId, result: "RolledBack");
            StatusMessage = $"Error importando perfil (respaldo restaurado): {ex.Message}";
        }
    }

    private async Task ExportProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "Perfiles JSON (*.json)|*.json",
            FileName = $"{SelectedProfile.ProfileId}.json",
            Title = "Exportar perfil"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await _profileStore.ExportToFileAsync(SelectedProfile.Profile, dialog.FileName, CancellationToken.None);
        StatusMessage = $"Perfil '{SelectedProfile.Name}' exportado.";
    }

    private async Task AssignSelectedProfileToControllerAsync()
    {
        if (SelectedProfile is null || SelectedController is null)
        {
            StatusMessage = "Selecciona un mando y un perfil primero.";
            return;
        }

        SelectedController.AssignedProfileId = SelectedProfile.ProfileId;
        SelectedController.AssignedProfileName = SelectedProfile.Name;
        ApplyProfileToCoordinator(SelectedController.PersistentKey, SelectedProfile.ProfileId);
        await SavePreferencesAsync();
        LoadAssignedProfileIntoEditor();
        StatusMessage = $"Perfil '{SelectedProfile.Name}' asignado a '{SelectedController.CustomName}'.";
    }

    private void ApplyProfileToCoordinator(string persistentKey, string profileId)
    {
        var profile = Profiles.FirstOrDefault(p => p.ProfileId == profileId)?.Profile;
        if (profile is not null)
        {
            _session.SetProfile(profile with { TargetDeviceKey = persistentKey });
        }
        else
        {
            _session.ClearProfile(persistentKey);
        }
    }

    private void UpdateControllerProfileNames()
    {
        foreach (var card in Controllers)
        {
            var match = Profiles.FirstOrDefault(p => p.ProfileId == card.AssignedProfileId);
            if (match is not null)
            {
                card.AssignedProfileName = match.Name;
            }
        }
    }

    private async Task SavePreferencesAsync()
    {
        foreach (var card in Controllers)
        {
            _preferencesByKey[card.PersistentKey] = new DevicePreferences(
                card.PersistentKey,
                card.CustomName,
                card.VisualLayout,
                card.AssignedProfileId);
        }

        await _preferencesStore.SaveAllAsync(_preferencesByKey.Values.ToArray(), CancellationToken.None);
    }

    private static string SanitizeProfileId(string raw)
    {
        var chars = raw.Trim().ToLowerInvariant()
            .Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')
            .ToArray();
        var collapsed = new string(chars).Trim('-');
        while (collapsed.Contains("--", StringComparison.Ordinal))
        {
            collapsed = collapsed.Replace("--", "-", StringComparison.Ordinal);
        }

        return string.IsNullOrWhiteSpace(collapsed) ? "perfil" : collapsed;
    }

    public bool MatchesEmergencyHotkey(Key key, ModifierKeys modifiers)
    {
        var text = _emergencyHotkeyText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var requiredMods = ModifierKeys.None;
        Key requiredKey = Key.None;

        foreach (var part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                requiredMods |= ModifierKeys.Control;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                requiredMods |= ModifierKeys.Shift;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                requiredMods |= ModifierKeys.Alt;
            }
            else if (Enum.TryParse<Key>(part, ignoreCase: true, out var parsedKey))
            {
                requiredKey = parsedKey;
            }
        }

        var actualKey = key == Key.System ? Key.None : key;
        return requiredKey != Key.None && actualKey == requiredKey && modifiers == requiredMods;
    }

    private void RefreshHidHideStatus()
    {
        var info = _session.Isolation.DetectInstallation();
        HidHideStatusText = info.IsInstalled
            ? $"HidHide disponible · CLI {info.CliVersion} (firma={(info.IsCliSignatureValid ? "válida" : "verificar")}) · Driver {info.DriverVersion} · Servicio {info.ServiceStatus}"
            : info.Reason;
        OnPropertyChanged(nameof(GameModeSummaryText));
    }

    private async Task RecoverPendingIsolationAsync()
    {
        var outcome = await _session.RecoverPendingIsolationAsync();
        HasPendingRecovery = outcome.RequiresRecovery;
        IsolationRecoveryStatus = outcome.Message;
        StatusMessage = outcome.Message;
        NotifyOperationalStatusChanged();
        RefreshHidHideStatus();
    }

    private async Task ActivateGameModeAsync()
    {
        if (ActiveMode == CaptureMode.Simulated)
        {
            StatusMessage = "En modo Simulado no se activa Modo Juego ni HidHide. Cambia a GameInput v4 en la barra superior.";
            return;
        }

        if (IsAnyRealRoutingActive)
        {
            StatusMessage = "Ya hay un enrutamiento o diagnóstico supervisado activo. Detenlo antes de reactivar.";
            return;
        }

        if (HasPendingRecovery)
        {
            StatusMessage = "Recupera primero la sesión interrumpida de HidHide desde Diagnóstico.";
            return;
        }

        if (!_useHidHideIsolation)
        {
            await StartRealRoutingAsync();
            return;
        }

        var routes = BuildSelectedRoutes();
        var (success, message) = await _session.ActivateGameModeAsync(routes, useHidHideIsolation: true);
        RealRoutingStatus = message;
        StatusMessage = message;
        if (success)
        {
            ActiveMode = CaptureMode.GameInputV4;
        }

        NotifyOperationalStatusChanged();
        RefreshLifecycleLog();
    }

    private async Task StartSupervisedDiagnosticAsync()
    {
        if (ActiveMode == CaptureMode.Simulated)
        {
            StatusMessage = "Cambia a GameInput v4 antes de iniciar Diagnóstico supervisado.";
            return;
        }

        if (IsAnyRealRoutingActive)
        {
            StatusMessage = "Ya hay una sesión activa. Detenla primero.";
            return;
        }

        if (HasPendingRecovery)
        {
            StatusMessage = "Recupera primero la sesión pendiente de HidHide desde Diagnóstico.";
            return;
        }

        var routes = BuildSelectedRoutes();
        var (_, message) = await _session.StartSupervisedDiagnosticAsync(routes, useHidHideIsolation: _useHidHideIsolation);
        RealRoutingStatus = message;
        StatusMessage = message;
        NotifyOperationalStatusChanged();
        RefreshLifecycleLog();
    }

    private List<(string PersistentKey, MappingProfile Profile)> BuildSelectedRoutes()
    {
        var routes = new List<(string PersistentKey, MappingProfile Profile)>();
        if (RealRouteController1 is not null && RealRouteProfile1 is not null)
        {
            routes.Add((RealRouteController1.PersistentKey, RealRouteProfile1.Profile));
        }

        if (RealRouteCount == 2 && RealRouteController2 is not null && RealRouteProfile2 is not null)
        {
            routes.Add((RealRouteController2.PersistentKey, RealRouteProfile2.Profile));
        }

        return routes;
    }

    private void NotifyOperationalStatusChanged()
    {
        OnPropertyChanged(nameof(CurrentOperationalMode));
        OnPropertyChanged(nameof(CurrentOperationalStatus));
        OnPropertyChanged(nameof(OperationalTitle));
        OnPropertyChanged(nameof(OperationalDescription));
        OnPropertyChanged(nameof(OperationalTone));
        OnPropertyChanged(nameof(IsGameModeActive));
        OnPropertyChanged(nameof(IsSupervisedDiagnosticActive));
        OnPropertyChanged(nameof(IsAnyRealRoutingActive));
        OnPropertyChanged(nameof(IsNotAnyRealRoutingActive));
        OnPropertyChanged(nameof(CanActivateGameMode));
        OnPropertyChanged(nameof(CanOfferSupervisedRetry));
        OnPropertyChanged(nameof(IsNotGameModeActive));
        OnPropertyChanged(nameof(IsRealRoutingActive));
        OnPropertyChanged(nameof(PrimarySessionButtonText));
        OnPropertyChanged(nameof(TrayToggleActionLabel));
        OperationalStatusChanged?.Invoke();
    }

    private async Task ExportConfigurationAsync()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Copia de configuración PADFORGE (*.json)|*.json",
            FileName = $"padforge-config-v1-{DateTime.UtcNow:yyyyMMdd}.json",
            Title = "Exportar configuración"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var appPrefs = new PortableAppPreferences(
                DefaultLayout,
                UiRefreshIntervalMs,
                MinimizeToTray,
                EmergencyHotkeyText,
                GlobalEmergencyHotkeyText,
                ActiveMode.ToString());
            var version = typeof(MainViewModel).Assembly.GetName().Version?.ToString() ?? "1.0.0.0";
            var json = ConfigurationPortabilityService.SerializeBundle(
                Profiles.Select(p => p.Profile).ToArray(),
                _preferencesByKey.Values.ToArray(),
                appPrefs,
                version,
                IncludePhysicalKeysInExport);
            await File.WriteAllTextAsync(dialog.FileName, json, CancellationToken.None);
            _logger.Log(StructuredLogLevel.Information, "ConfigBackup", "Exported", $"Configuración exportada (includePhysicalKeys={IncludePhysicalKeysInExport}).", result: "OK");
            BackupStatusMessage = $"Configuración exportada: {dialog.FileName}";
            StatusMessage = BackupStatusMessage;
        }
        catch (Exception ex)
        {
            BackupStatusMessage = $"Error exportando configuración: {ex.Message}";
            _logger.Log(StructuredLogLevel.Error, "ConfigBackup", "ExportFailed", ex.Message, result: "Error");
        }
    }

    private async Task ImportConfigurationAsync()
    {
        if (IsAnyRealRoutingActive)
        {
            BackupStatusMessage = "Bloqueado: detén el enrutamiento o diagnóstico supervisado antes de importar configuración.";
            StatusMessage = BackupStatusMessage;
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = "Copia de configuración PADFORGE (*.json)|*.json",
            Title = "Importar configuración"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        string json;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > ConfigurationPortabilityService.MaxBundleBytes)
            {
                BackupStatusMessage = $"Archivo demasiado grande (máx. {ConfigurationPortabilityService.MaxBundleBytes / 1024} KB).";
                return;
            }

            json = await File.ReadAllTextAsync(dialog.FileName, CancellationToken.None);
        }
        catch (Exception ex)
        {
            BackupStatusMessage = $"Error leyendo archivo: {ex.Message}";
            return;
        }

        var validation = ConfigurationPortabilityService.ValidateAndParse(json, Profiles.Select(p => p.Profile).ToArray());
        if (!validation.IsValid || validation.Bundle is null)
        {
            BackupStatusMessage = $"Configuración rechazada: {validation.ErrorMessage}";
            _logger.Log(StructuredLogLevel.Warning, "ConfigBackup", "Rejected", validation.ErrorMessage, result: "Invalid");
            return;
        }

        var confirm = MessageBox.Show(
            $"Resumen de la copia (schemaVersion={validation.Bundle.SchemaVersion}):\n{validation.Summary}\n\n" +
            "Se creará respaldo previo de perfiles. No se activará Modo Juego ni HidHide automáticamente.\n¿Deseas importar esta configuración?",
            "Confirmar restauración de configuración",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var profile in validation.Bundle.Profiles)
            {
                var bak = _profileStore.CreateBackup(profile.ProfileId);
                if (bak is not null)
                {
                    backups[profile.ProfileId] = bak;
                }

                await _profileStore.SaveAsync(profile, CancellationToken.None);
                var existing = Profiles.FirstOrDefault(p => string.Equals(p.ProfileId, profile.ProfileId, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    existing.Profile = profile;
                }
                else
                {
                    Profiles.Add(new ProfileItemViewModel(profile));
                }
            }

            foreach (var a in validation.Bundle.DeviceAssignments)
            {
                if (!string.IsNullOrWhiteSpace(a.OptionalPhysicalKey))
                {
                    _preferencesByKey[a.OptionalPhysicalKey] = new DevicePreferences(a.OptionalPhysicalKey, a.AliasName, a.VisualLayout, a.AssignedProfileId);
                }
            }

            await _preferencesStore.SaveAllAsync(_preferencesByKey.Values.ToArray(), CancellationToken.None);
            DefaultLayout = validation.Bundle.Preferences.DefaultLayout;
            UiRefreshIntervalMs = validation.Bundle.Preferences.UiRefreshIntervalMs;
            MinimizeToTray = validation.Bundle.Preferences.MinimizeToTray;
            EmergencyHotkeyText = validation.Bundle.Preferences.EmergencyHotkey;
            GlobalEmergencyHotkeyText = validation.Bundle.Preferences.GlobalEmergencyHotkey;
            UpdateControllerProfileNames();

            _logger.Log(StructuredLogLevel.Information, "ConfigBackup", "Imported", validation.Summary, result: "OK");
            BackupStatusMessage = $"Configuración importada ({validation.Summary}).";
            StatusMessage = BackupStatusMessage;
        }
        catch (Exception ex)
        {
            foreach (var kv in backups)
            {
                _profileStore.RestoreBackup(kv.Key, kv.Value);
            }

            _logger.Log(StructuredLogLevel.Error, "ConfigBackup", "ImportRolledBack", ex.Message, result: "RolledBack");
            BackupStatusMessage = $"Error importando configuración (respaldos restaurados): {ex.Message}";
        }
    }

    private async Task RestoreFactoryDefaultsAsync()
    {
        if (IsAnyRealRoutingActive)
        {
            BackupStatusMessage = "Bloqueado: detén el enrutamiento antes de restaurar valores de fábrica.";
            return;
        }

        var confirm = MessageBox.Show(
            "Se restaurarán los perfiles de fábrica y las preferencias generales de la aplicación (con respaldo previo de perfiles).\nNo se modificará HidHide ni los drivers.\n¿Continuar?",
            "Restaurar valores de fábrica",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        foreach (var seed in DefaultProfilesFactory.CreateSeedProfiles())
        {
            _profileStore.CreateBackup(seed.ProfileId);
            await _profileStore.SaveAsync(seed, CancellationToken.None);
            var existing = Profiles.FirstOrDefault(p => string.Equals(p.ProfileId, seed.ProfileId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.Profile = seed;
            }
            else
            {
                Profiles.Add(new ProfileItemViewModel(seed));
            }
        }

        DefaultLayout = ControllerLayoutId.Xbox360;
        UiRefreshIntervalMs = 33;
        MinimizeToTray = false;
        EmergencyHotkeyText = "Ctrl+Shift+F12";
        GlobalEmergencyHotkeyText = "Ctrl+Alt+Shift+F10";
        UpdateControllerProfileNames();
        _logger.Log(StructuredLogLevel.Warning, "ConfigBackup", "FactoryReset", "Valores de fábrica restaurados por usuario.", result: "OK");
        BackupStatusMessage = "Valores de fábrica restaurados correctamente.";
        StatusMessage = BackupStatusMessage;
    }

    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(_logger.LogsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _logger.LogsDirectory,
                UseShellExecute = true
            });
            LogStatusMessage = $"Carpeta abierta: {_logger.LogsDirectory}";
        }
        catch (Exception ex)
        {
            LogStatusMessage = $"No se pudo abrir la carpeta de logs: {ex.Message}";
        }
    }

    private async Task ExportDiagnosticsAsync()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Paquete de diagnóstico (*.zip)|*.zip",
            FileName = $"padforge-diagnostico-{_logger.SessionId}.zip",
            Title = "Exportar diagnóstico"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var context = new DiagnosticExportContext(
                typeof(MainViewModel).Assembly.GetName().Version?.ToString() ?? "0.4.3",
                Environment.Version.ToString(),
                Environment.OSVersion.VersionString,
                CurrentOperationalMode.ToString(),
                HidHideStatusText,
                Profiles.Select(p => p.ProfileId).ToArray(),
                EngineMetricsSummary,
                AnonymizeDiagnosticExport);
            var path = await _logger.ExportDiagnosticBundleAsync(dialog.FileName, context, CancellationToken.None);
            LogStatusMessage = AnonymizeDiagnosticExport
                ? $"Diagnóstico anonimizado exportado: {path}"
                : $"Diagnóstico exportado: {path}";
            StatusMessage = LogStatusMessage;
        }
        catch (Exception ex)
        {
            LogStatusMessage = $"Error exportando diagnóstico: {ex.Message}";
        }
    }

    private async Task DiagnoseOrphanStateAsync()
    {
        try
        {
            var diagnosis = await _session.Isolation.DiagnoseOrphanStateAsync(Environment.ProcessPath, CancellationToken.None);
            _lastOrphanDiagnosis = diagnosis;
            HasPendingRecovery = diagnosis.HasPendingRecoveryRecord;
            HasOrphanHidHideState = diagnosis.HasPreexistingOrOrphanCloak;
            IsolationRecoveryStatus = diagnosis.Summary;
        }
        catch (Exception ex)
        {
            IsolationRecoveryStatus = $"Error diagnosticando estado de HidHide: {ex.Message}";
        }
    }

    private async Task RestoreOrphanBaselineAsync()
    {
        var diagnosis = _lastOrphanDiagnosis ?? await _session.Isolation.DiagnoseOrphanStateAsync(Environment.ProcessPath, CancellationToken.None);
        if (!diagnosis.IsCloakingEnabled && diagnosis.HiddenDeviceInstancePaths.Count == 0 && !diagnosis.HasPendingRecoveryRecord)
        {
            IsolationRecoveryStatus = "HidHide ya está en estado base limpio.";
            HasOrphanHidHideState = false;
            return;
        }

        var devicesText = diagnosis.HiddenDeviceInstancePaths.Count == 0
            ? "(ninguno)"
            : string.Join("\n• ", diagnosis.HiddenDeviceInstancePaths);
        var foreignText = diagnosis.ForeignApplications.Count == 0
            ? "Ninguna."
            : string.Join(", ", diagnosis.ForeignApplications);
        var confirm = MessageBox.Show(
            $"Se desactivará el ocultamiento (--cloak-off) y se mostrarán estos dispositivos:\n• {devicesText}\n\nAplicaciones externas detectadas (se preservarán sin cambios):\n{foreignText}\n\n¿Confirmas restaurar el estado base de HidHide?",
            "Confirmar restauración de HidHide",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var outcome = await _session.RestoreOrphanBaselineAsync(
            diagnosis.HiddenDeviceInstancePaths,
            disableCloak: diagnosis.IsCloakingEnabled,
            allowForeignReset: true,
            CancellationToken.None);
        IsolationRecoveryStatus = outcome.Message;
        StatusMessage = outcome.Message;
        HasPendingRecovery = outcome.RequiresRecovery;
        HasOrphanHidHideState = !outcome.Succeeded;
        NotifyOperationalStatusChanged();
        RefreshHidHideStatus();
    }

    private async Task ClearHistoricalLogsAsync()
    {
        try
        {
            var deleted = await _logger.ClearHistoricalLogsAsync(CancellationToken.None);
            LogStatusMessage = $"Registros históricos eliminados: {deleted}. Archivo de sesión actual conservado.";
            OnPropertyChanged(nameof(LogWrittenCount));
            OnPropertyChanged(nameof(LogDroppedCount));
        }
        catch (Exception ex)
        {
            LogStatusMessage = $"Error limpiando registros históricos: {ex.Message}";
        }
    }

    private async Task StartRealRoutingAsync()
    {
        var routes = BuildSelectedRoutes();
        var (success, message) = await _session.StartRealRoutingAsync(routes);
        RealRoutingStatus = message;
        StatusMessage = message;
        if (success)
        {
            ActiveMode = CaptureMode.GameInputV4;
        }

        NotifyOperationalStatusChanged();
        RefreshLifecycleLog();
    }

    private async Task StopRealRoutingAsync()
    {
        var result = await _session.StopRealRoutingAsync();
        RealRoutingStatus = result.SummaryMessage;
        StatusMessage = result.SummaryMessage;
        HasPendingRecovery = result.RequiresRecovery;
        if (result.RequiresRecovery)
        {
            IsolationRecoveryStatus = result.SummaryMessage;
        }

        NotifyOperationalStatusChanged();
        RefreshLifecycleLog();
    }

    private async Task EmergencyStopAsync()
    {
        var result = await _session.EmergencyStopAsync();
        RealRoutingStatus = $"{result.SummaryMessage} ({_globalEmergencyHotkeyText} / {_emergencyHotkeyText})";
        VirtualLabStatus = result.VirtualsRemovedSucceeded
            ? $"ViGEmBus: detenido ({result.RemainingVirtualCount} activos)."
            : $"ViGEmBus: atención — {result.SummaryMessage}";
        StatusMessage = RealRoutingStatus;
        HasPendingRecovery = result.RequiresRecovery;
        if (result.RequiresRecovery)
        {
            IsolationRecoveryStatus = result.SummaryMessage;
        }

        NotifyOperationalStatusChanged();
        RefreshLifecycleLog();
    }

    private void UpdateRouteSummaries()
    {
        RealRoute1Summary = FormatRouteSummary(1, RealRouteController1, RealRouteProfile1);
        RealRoute2Summary = RealRouteCount == 2
            ? FormatRouteSummary(2, RealRouteController2, RealRouteProfile2)
            : "Ruta 2: deshabilitada (modo 1 ruta)";
    }

    private string FormatRouteSummary(int index, ControllerCardViewModel? controller, ProfileItemViewModel? profile)
    {
        if (controller is null)
        {
            return $"Ruta {index}: sin mando asignado";
        }

        var stateLabel = IsRealRoutingActive ? "ACTIVA" : "En espera";
        var avail = controller.IsConnected ? "disponible" : "desconectado";
        var keyHint = controller.PersistentKey.Contains('#')
            ? controller.PersistentKey[(controller.PersistentKey.LastIndexOf('#') + 1)..]
            : controller.PersistentKey;
        return $"Ruta {index} [{stateLabel}] {controller.CustomName} [{keyHint}] ({profile?.Name ?? "Identity"}, {avail}) | IN: {controller.InputButtonsText} | OUT: {controller.OutputButtonsText}";
    }

    private async Task CreateExperimentalVirtualAsync(string virtualId)
    {
        VirtualLabStatus = await _virtualLab.CreateAsync(virtualId);
        RefreshLifecycleLog();
    }

    private async Task EmitSyntheticVirtualTestAsync()
    {
        VirtualLabStatus = await _virtualLab.EmitSyntheticTestAsync();
        RefreshLifecycleLog();
    }

    private async Task NeutralizeExperimentalVirtualsAsync()
    {
        VirtualLabStatus = await _virtualLab.NeutralizeAllAsync();
        RefreshLifecycleLog();
    }

    private async Task RemoveExperimentalVirtualsAsync()
    {
        VirtualLabStatus = await _virtualLab.RemoveLabVirtualsAsync();
        RefreshLifecycleLog();
    }

    private async Task RemoveAllRealVirtualsAsync()
    {
        await _session.StopRealRoutingAsync();
        VirtualLabStatus = await _virtualLab.RemoveAllVirtualsAsync();
        RealRoutingStatus = "Dispositivos virtuales eliminados (0 activos).";
        OnPropertyChanged(nameof(IsRealRoutingActive));
        RefreshLifecycleLog();
    }

    private void RefreshLifecycleLog()
    {
        LifecycleLogText = _virtualLab.FormatLifecycleLog();
    }

    private void UpdateTelemetryAndDiagnostics()
    {
        var ui = _uiRefreshMetrics.GetSnapshot();
        var engine = _session.IsRealRoutingActive
            ? _session.GetRealRoutingMetrics()
            : _session.GetPreviewMetrics();

        EngineMetricsSummary =
            $"Motor [{engine.State}]: {engine.CycleFrequencyHz:F1} Hz | Ciclos: {engine.ProcessedCycles} | Frames: {engine.ProcessedFrames} | Drop: {engine.DroppedEvents} | Err: {engine.ErrorCount} | Retry: {engine.RetryCount} | NeutFail: {engine.NeutralizeFailures}\n" +
            $"Interno (NO E2E): IN p50={engine.InputReceive.P50Ms:F2}/p95={engine.InputReceive.P95Ms:F2} ms | PROF p95={engine.ProfileProcess.P95Ms:F2} ms | SINK p95={engine.SinkSubmit.P95Ms:F2} ms | TOTAL p50={engine.TotalInternal.P50Ms:F2} p95={engine.TotalInternal.P95Ms:F2} p99={engine.TotalInternal.P99Ms:F2} max={engine.TotalInternal.MaxMs:F2} ms";

        switch (ActiveMode)
        {
            case CaptureMode.GameInputV4:
                var gi = _session.GetGameInputChangeMetrics();
                TelemetrySummary =
                    $"UI Refresh: {ui.FrequencyHz:F1} Hz ({_uiRefreshIntervalMs} ms) | GameInput (cb={_session.IsGameInputReadingCallbackActive}, n_cb={_session.GameInputCallbackReadings}): n={gi.TotalSamples} {gi.FrequencyHz:F1} Hz p50={gi.P50IntervalMs:F2} p95={gi.P95IntervalMs:F2} p99={gi.P99IntervalMs:F2} max={gi.MaxIntervalMs:F2} ms | Desc: {_session.GameInputDisconnectCount} Recon: {_session.GameInputReconnectCount}";
                break;

            case CaptureMode.DirectHid:
                var hid = _session.GetDirectHidAggregateMetrics();
                TelemetrySummary =
                    $"UI Refresh: {ui.FrequencyHz:F1} Hz ({_uiRefreshIntervalMs} ms) | HID Read (NO E2E): n={hid.TotalSamples} {hid.FrequencyHz:F1} Hz p50={hid.P50IntervalMs:F2} p95={hid.P95IntervalMs:F2} p99={hid.P99IntervalMs:F2} max={hid.MaxIntervalMs:F2} ms | Desc: {_session.DirectHidDisconnectCount} Recon: {_session.DirectHidReconnectCount}";
                break;

            default:
                TelemetrySummary =
                    $"UI Refresh: {ui.FrequencyHz:F1} Hz ({_uiRefreshIntervalMs} ms) | Motor Simulado independiente: {engine.CycleFrequencyHz:F1} Hz | TOTAL p95={engine.TotalInternal.P95Ms:F2} ms";
                break;
        }

        var slots = _session.ReadXInputSlots();
        var active = slots.Where(s => s.IsConnected).Select(s => $"S{s.SlotIndex}(pkt:{s.PacketNumber})").ToArray();
        XInputDiagnostics = active.Length == 0
            ? "XInput (diagnóstico sin vincular a PnP): 0/4 conectados"
            : $"XInput (diagnóstico sin vincular a PnP): {active.Length}/4 [{string.Join(", ", active)}]";
        OnPropertyChanged(nameof(LogWrittenCount));
        OnPropertyChanged(nameof(LogDroppedCount));
    }

    private void ToggleSimulation()
    {
        IsRunning = !IsRunning;
        if (IsRunning)
        {
            _ = _session.StartPreviewEngineAsync();
            StatusMessage = "Motor de procesamiento en segundo plano activo.";
        }
        else
        {
            _ = _session.StopPreviewEngineAsync();
            StatusMessage = "Motor de procesamiento en pausa.";
        }
    }

    private void RescanPnP()
    {
        _session.RequestPnPRescan();
        StatusMessage = "Reescaneo PnP solicitado.";
        RefreshUiFromSnapshot();
    }

    private void ToggleDisconnect(int slotIndex)
    {
        if (ActiveMode != CaptureMode.Simulated)
        {
            StatusMessage = "La desconexión simulada solo aplica en Modo Simulado.";
            return;
        }

        var nowConnected = _session.ToggleSimulatedDisconnect(slotIndex);
        StatusMessage = nowConnected
            ? $"Mando {slotIndex + 1} reconectado (simulado)."
            : $"Mando {slotIndex + 1} desconectado: salida virtual neutralizada.";
        RefreshUiFromSnapshot();
    }

    private async Task NeutralizeAllAsync()
    {
        await _session.NeutralizePreviewAllAsync();
        OnPropertyChanged(nameof(NeutralizeCount));
        StatusMessage = "Todas las salidas en vista previa fueron neutralizadas.";
    }

    public StopOperationResult ShutdownAndDispose()
    {
        _timer.Stop();
        return _session.ShutdownAndDispose();
    }

    public void Dispose()
    {
        _ = ShutdownAndDispose();
    }
}
