using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Desktop.Controls;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Persistence;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const string ExperimentalVirtual1 = "virtual:exp-pad-1";
    private const string ExperimentalVirtual2 = "virtual:exp-pad-2";

    private readonly SimulatedInputCaptureSource _simulatedSource;
    private readonly GameInputV4PhysicalCaptureSource _gameInputSource;
    private readonly DirectHidPhysicalCaptureSource _directHidSource;
    private readonly PnPDeviceIdentityResolver _identityResolver;
    private readonly IMappingEngine _mappingEngine;
    private readonly SimulatedVirtualGamepadSink _virtualSink;
    private readonly ViGEmVirtualGamepadSink _experimentalViGEmSink;
    private readonly XInputDiagnosticProbe _xinputProbe;
    private readonly JsonProfileStore _profileStore;
    private readonly IDevicePreferencesStore _preferencesStore;
    private readonly DispatcherTimer _timer;
    private readonly CaptureMetricsTracker _loopMetrics = new();
    private readonly Dictionary<string, DevicePreferences> _preferencesByKey = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource _modeCts = new();
    private RemappingCoordinator _coordinator;
    private MappingEditHistory? _editHistory;
    private AppSection _currentSection = AppSection.Home;
    private CaptureMode _activeMode = CaptureMode.Simulated;
    private ControllerLayoutId _defaultLayout = ControllerLayoutId.Xbox360;
    private int _uiRefreshIntervalMs = 33;
    private bool _isRunning = true;
    private bool _isTickInFlight;
    private bool _hasUnsavedEditorChanges;
    private bool _suppressSelectionSync;
    private bool _isLearningMode;
    private GamepadButtons _lastLearningButtons;
    private long _sampleCount;
    private long _lastDiagnosticTick;
    private ControllerCardViewModel? _selectedController;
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
        IDevicePreferencesStore preferencesStore)
    {
        _simulatedSource = simulatedSource;
        _gameInputSource = gameInputSource;
        _directHidSource = directHidSource;
        _identityResolver = identityResolver;
        _mappingEngine = mappingEngine;
        _virtualSink = virtualSink;
        _experimentalViGEmSink = experimentalViGEmSink;
        _xinputProbe = xinputProbe;
        _profileStore = profileStore;
        _preferencesStore = preferencesStore;

        _coordinator = new RemappingCoordinator(_simulatedSource, _identityResolver, _mappingEngine, _virtualSink);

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
        CreateVirtual1Command = new RelayCommand(() => _ = CreateExperimentalVirtualAsync(ExperimentalVirtual1));
        CreateVirtual2Command = new RelayCommand(() => _ = CreateExperimentalVirtualAsync(ExperimentalVirtual2));
        EmitSyntheticVirtualTestCommand = new RelayCommand(() => _ = EmitSyntheticVirtualTestAsync());
        NeutralizeVirtualsCommand = new RelayCommand(() => _ = NeutralizeExperimentalVirtualsAsync());
        RemoveVirtualsCommand = new RelayCommand(() => _ = RemoveExperimentalVirtualsAsync());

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
        _timer.Tick += async (_, _) => await StepAsync();

        _ = InitializeAsync();
    }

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

    public string ConnectedControllersSummary => SpanishText.FormatConnectedControllers(ConnectedControllersCount);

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
            ? "Salida: vista previa simulada"
            : VirtualOutputTarget.Preview(_selectedController.PersistentKey).DisplayName;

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
        ControllerLayoutCatalog.GetDisplayLabel(_selectedLogicalInput, EditorLayoutId);

    public string SelectedInputShortSymbol =>
        ControllerLayoutCatalog.GetShortSymbol(_selectedLogicalInput, EditorLayoutId);

    public string SelectedTargetShortSymbol =>
        ControllerLayoutCatalog.GetShortSymbol(_selectedTargetInput, ControllerLayoutId.Xbox360);

    public string SelectedTargetDisplayLabel =>
        ControllerLayoutCatalog.GetDisplayLabel(_selectedTargetInput, ControllerLayoutId.Xbox360);

    public string EditorCalloutText =>
        $"{SelectedInputShortSymbol} → {SelectedTargetShortSymbol}";

    public string SelectedInputEquivalence =>
        ControllerLayoutCatalog.GetEquivalenceLabel(_selectedLogicalInput);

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

    public int NeutralizeCount => _virtualSink.NeutralizeCount;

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

        _timer.Start();
        await StepAsync();
    }

    public async Task SwitchModeAsync(CaptureMode mode)
    {
        if (ActiveMode == mode)
        {
            return;
        }

        _timer.Stop();
        _modeCts.Cancel();
        await _virtualSink.NeutralizeAllAsync(CancellationToken.None);
        _modeCts.Dispose();
        _modeCts = new CancellationTokenSource();

        ActiveMode = mode;
        _loopMetrics.Reset();
        Controllers.Clear();
        SelectedController = null;
        OnPropertyChanged(nameof(HasControllers));
        OnPropertyChanged(nameof(HasNoControllers));
        OnPropertyChanged(nameof(ConnectedControllersCount));
        OnPropertyChanged(nameof(ConnectedControllersSummary));
        OnPropertyChanged(nameof(FooterConnectionLabel));

        switch (mode)
        {
            case CaptureMode.GameInputV4:
                _gameInputSource.EnsureInitialized();
                _coordinator = new RemappingCoordinator(_gameInputSource, _identityResolver, _mappingEngine, _virtualSink);
                StatusMessage = _gameInputSource.IsRuntimeAvailable
                    ? "Captura física GameInput v4 activa (vista previa simulada)."
                    : $"GameInput v4 no disponible (0x{_gameInputSource.LastInitializeHResult:X8}).";
                break;

            case CaptureMode.DirectHid:
                _directHidSource.RequestRescan();
                _coordinator = new RemappingCoordinator(_directHidSource, _identityResolver, _mappingEngine, _virtualSink);
                StatusMessage = "Direct HID activo (alternativa limitada: LT/RT combinados en eje Z).";
                break;

            default:
                _coordinator = new RemappingCoordinator(_simulatedSource, _identityResolver, _mappingEngine, _virtualSink);
                StatusMessage = "Modo Simulado activo (salida en vista previa).";
                break;
        }

        OnPropertyChanged(nameof(NeutralizeCount));
        if (IsRunning)
        {
            _timer.Start();
            await StepAsync();
        }
    }

    public async Task StepAsync()
    {
        if (_isTickInFlight || _modeCts.IsCancellationRequested)
        {
            return;
        }

        _isTickInFlight = true;
        try
        {
            var snapshots = await _coordinator.ProcessOnceAsync(_modeCts.Token);
            var tick = Stopwatch.GetTimestamp();
            _loopMetrics.RecordSample(tick);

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

            RejectedSummary = $"Nodos rechazados (fail-closed): {rejectedCount}";
            SampleCount++;
            OnPropertyChanged(nameof(NeutralizeCount));

            if (_lastDiagnosticTick == 0 || (tick - _lastDiagnosticTick) * 1000.0 / Stopwatch.Frequency >= 500.0)
            {
                _lastDiagnosticTick = tick;
                UpdateTelemetryAndDiagnostics();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _isTickInFlight = false;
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
        OnPropertyChanged(nameof(SelectedInputShortSymbol));
        OnPropertyChanged(nameof(SelectedTargetShortSymbol));
        OnPropertyChanged(nameof(SelectedTargetDisplayLabel));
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
            _coordinator.SetProfile(updated with { TargetDeviceKey = _selectedController.PersistentKey });
        }

        RefreshEditorIndicators();
        StatusMessage = "Cambio aplicado en vista previa (sin guardar).";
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
            _coordinator.SetProfile(prev with { TargetDeviceKey = _selectedController.PersistentKey });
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
            _coordinator.SetProfile(next with { TargetDeviceKey = _selectedController.PersistentKey });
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
        StatusMessage = $"Perfil '{profile.Name}' guardado localmente (vista previa simulada).";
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
        var dialog = new OpenFileDialog
        {
            Filter = "Perfiles JSON (*.json)|*.json",
            Title = "Importar perfil"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var imported = await _profileStore.ImportFromFileAsync(dialog.FileName, CancellationToken.None);
        if (imported is null || string.IsNullOrWhiteSpace(imported.Name))
        {
            StatusMessage = "No se pudo importar el perfil JSON seleccionado.";
            return;
        }

        var safeId = SanitizeProfileId(string.IsNullOrWhiteSpace(imported.ProfileId) ? imported.Name : imported.ProfileId);
        var normalized = imported with { ProfileId = safeId };
        await _profileStore.SaveAsync(normalized, CancellationToken.None);
        var existing = Profiles.FirstOrDefault(p => p.ProfileId == safeId);
        if (existing is not null)
        {
            existing.Profile = normalized;
            SelectedProfile = existing;
        }
        else
        {
            var item = new ProfileItemViewModel(normalized);
            Profiles.Add(item);
            SelectedProfile = item;
        }

        StatusMessage = $"Perfil '{normalized.Name}' importado correctamente.";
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
            _coordinator.SetProfile(profile with { TargetDeviceKey = persistentKey });
        }
        else
        {
            _coordinator.ClearProfile(persistentKey);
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

    private async Task CreateExperimentalVirtualAsync(string virtualId)
    {
        try
        {
            await _experimentalViGEmSink.EnsureCreatedAsync(virtualId, CancellationToken.None);
            VirtualLabStatus = $"ViGEmBus experimental activos: {_experimentalViGEmSink.ActiveDeviceIds.Count} [{string.Join(", ", _experimentalViGEmSink.ActiveDeviceIds)}]";
        }
        catch (Exception ex)
        {
            VirtualLabStatus = $"Error creando virtual '{virtualId}': {ex.Message}";
        }

        RefreshLifecycleLog();
    }

    private async Task EmitSyntheticVirtualTestAsync()
    {
        try
        {
            var ids = _experimentalViGEmSink.ActiveDeviceIds;
            if (ids.Contains(ExperimentalVirtual1))
            {
                await _experimentalViGEmSink.SubmitAsync(
                    ExperimentalVirtual1,
                    new GamepadState(GamepadButtons.A | GamepadButtons.LeftShoulder, new TriggerState(255, 0), new ThumbstickState(20000, 0, 0, 0)),
                    CancellationToken.None);
            }

            if (ids.Contains(ExperimentalVirtual2))
            {
                await _experimentalViGEmSink.SubmitAsync(
                    ExperimentalVirtual2,
                    new GamepadState(GamepadButtons.Y | GamepadButtons.RightShoulder, new TriggerState(0, 255), new ThumbstickState(0, 0, -20000, 12000)),
                    CancellationToken.None);
            }

            VirtualLabStatus = ids.Count == 0
                ? "ViGEmBus experimental: no hay mandos virtuales creados."
                : $"Test sintético emitido a {ids.Count} mando(s) virtual(es).";
        }
        catch (Exception ex)
        {
            VirtualLabStatus = $"Error emitiendo test sintético: {ex.Message}";
        }

        RefreshLifecycleLog();
    }

    private async Task NeutralizeExperimentalVirtualsAsync()
    {
        await _experimentalViGEmSink.NeutralizeAllAsync(CancellationToken.None);
        VirtualLabStatus = $"ViGEmBus experimental neutralizados ({_experimentalViGEmSink.ActiveDeviceIds.Count} activos).";
        RefreshLifecycleLog();
    }

    private async Task RemoveExperimentalVirtualsAsync()
    {
        await _experimentalViGEmSink.RemoveAsync(ExperimentalVirtual1, CancellationToken.None);
        await _experimentalViGEmSink.RemoveAsync(ExperimentalVirtual2, CancellationToken.None);
        VirtualLabStatus = "ViGEmBus experimental: dispositivos eliminados (0 activos).";
        RefreshLifecycleLog();
    }

    private void RefreshLifecycleLog()
    {
        var events = _experimentalViGEmSink.RecentEvents.TakeLast(8)
            .Select(e => $"[{e.Action}] {e.LogicalDeviceId}: {e.Details}")
            .ToArray();
        LifecycleLogText = events.Length == 0 ? "Sin eventos experimentales aún." : string.Join(Environment.NewLine, events);
    }

    private void UpdateTelemetryAndDiagnostics()
    {
        var loop = _loopMetrics.GetSnapshot();
        switch (ActiveMode)
        {
            case CaptureMode.GameInputV4:
                var gi = _gameInputSource.GetChangeMetrics();
                TelemetrySummary =
                    $"UI Poll: {loop.FrequencyHz:F1} Hz (p95 {loop.P95IntervalMs:F2} ms) | GameInput Cambios (NO E2E): n={gi.TotalSamples} {gi.FrequencyHz:F1} Hz avg {gi.AverageIntervalMs:F2} p50 {gi.P50IntervalMs:F2} p95 {gi.P95IntervalMs:F2} p99 {gi.P99IntervalMs:F2} max {gi.MaxIntervalMs:F2} ms | Desc: {_gameInputSource.DisconnectCount} Recon: {_gameInputSource.ReconnectCount}";
                break;

            case CaptureMode.DirectHid:
                var hid = _directHidSource.GetAggregateMetrics();
                TelemetrySummary =
                    $"UI Poll: {loop.FrequencyHz:F1} Hz (p95 {loop.P95IntervalMs:F2} ms) | HID Read (NO E2E): n={hid.TotalSamples} {hid.FrequencyHz:F1} Hz avg {hid.AverageIntervalMs:F2} p50 {hid.P50IntervalMs:F2} p95 {hid.P95IntervalMs:F2} p99 {hid.P99IntervalMs:F2} max {hid.MaxIntervalMs:F2} ms | Desc: {_directHidSource.DisconnectCount} Recon: {_directHidSource.ReconnectCount}";
                break;

            default:
                TelemetrySummary =
                    $"Ciclo Simulado (NO E2E): {loop.FrequencyHz:F1} Hz avg {loop.AverageIntervalMs:F2} ms p95 {loop.P95IntervalMs:F2} ms p99 {loop.P99IntervalMs:F2} ms max {loop.MaxIntervalMs:F2} ms";
                break;
        }

        var slots = _xinputProbe.ReadAllSlots();
        var active = slots.Where(s => s.IsConnected).Select(s => $"S{s.SlotIndex}(pkt:{s.PacketNumber})").ToArray();
        XInputDiagnostics = active.Length == 0
            ? "XInput (diagnóstico sin vincular a PnP): 0/4 conectados"
            : $"XInput (diagnóstico sin vincular a PnP): {active.Length}/4 [{string.Join(", ", active)}]";
    }

    private void ToggleSimulation()
    {
        IsRunning = !IsRunning;
        if (IsRunning)
        {
            _timer.Start();
            StatusMessage = "Captura/vista previa activa.";
        }
        else
        {
            _timer.Stop();
            StatusMessage = "Captura/vista previa en pausa.";
        }
    }

    private void RescanPnP()
    {
        _directHidSource.RequestRescan();
        StatusMessage = "Reescaneo PnP solicitado.";
        _ = StepAsync();
    }

    private void ToggleDisconnect(int slotIndex)
    {
        if (ActiveMode != CaptureMode.Simulated)
        {
            StatusMessage = "La desconexión simulada solo aplica en Modo Simulado.";
            return;
        }

        var currentlyConnected = _simulatedSource.IsConnected(slotIndex);
        _simulatedSource.SetConnected(slotIndex, !currentlyConnected);
        StatusMessage = !currentlyConnected
            ? $"Mando {slotIndex + 1} reconectado (simulado)."
            : $"Mando {slotIndex + 1} desconectado: salida virtual neutralizada.";
        _ = StepAsync();
    }

    private async Task NeutralizeAllAsync()
    {
        await _coordinator.NeutralizeAllAsync(_modeCts.Token);
        OnPropertyChanged(nameof(NeutralizeCount));
        StatusMessage = "Todas las salidas en vista previa fueron neutralizadas.";
    }

    public void Dispose()
    {
        _timer.Stop();
        _modeCts.Cancel();
        _virtualSink.NeutralizeAllAsync(CancellationToken.None).GetAwaiter().GetResult();
        _experimentalViGEmSink.Dispose();
        _gameInputSource.Dispose();
        _directHidSource.Dispose();
        _modeCts.Dispose();
    }
}
