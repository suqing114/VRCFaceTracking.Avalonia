#nullable enable

using System;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using VRCFaceTracking.Avalonia.Models;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.OSC;
using VRCFaceTracking.Core.Services;

namespace VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;

public partial class HomePageViewModel : ViewModelBase
{
    public ILibManager LibManager { get; }
    public IOscTarget OscTarget { get; }
    private IModuleDataService ModuleDataService { get; }
    private OscRecvService OscRecvService { get; }
    private OscSendService OscSendService { get; }

    [ObservableProperty] private OscQueryService _parameterOutputService;

    private int _messagesRecvd;
    [ObservableProperty] private string _messagesInPerSecCount = "0";

    private int _messagesSent;
    [ObservableProperty] private string _messagesOutPerSecCount = "0";

    [ObservableProperty] private bool _isOscReceiving;
    [ObservableProperty] private bool _isOscSending;

    [ObservableProperty] private bool _noModulesInstalled;
    [ObservableProperty] private bool _oscWasDisabled;
    [ObservableProperty] private bool _isReloadingModules;

    [ObservableProperty] private bool _isEyeTrackingActive;
    [ObservableProperty] private bool _isExpressionTrackingActive;
    [ObservableProperty] private int _activeModuleCount;

    [ObservableProperty] private int _currentParametersCount;
    [ObservableProperty] private int _legacyParametersCount;
    [ObservableProperty] private bool _isLegacyAvatar;
    [ObservableProperty] private bool _isTestAvatar;
    [ObservableProperty] private bool _isNativeFaceTracking;
    [ObservableProperty] private string _avatarDisplayName = "—";
    [ObservableProperty] private string _avatarDisplayId = "—";

    private readonly DispatcherTimer _msgCounterTimer;
    private System.Collections.Generic.List<VRCFaceTracking.Core.Params.Parameter>? _cachedAvatarParams;

    public IRelayCommand NavigateToModulesCommand { get; }
    public IRelayCommand DismissWarningCommand { get; }
    public IAsyncRelayCommand ReloadModulesCommand { get; }

    public HomePageViewModel()
    {
        // Commands
        NavigateToModulesCommand = new RelayCommand(ExecuteNavigateToModules);
        DismissWarningCommand = new RelayCommand(ExecuteDismissWarning);
        ReloadModulesCommand = new AsyncRelayCommand(ExecuteReloadModulesAsync);

        // Services
        LibManager = Ioc.Default.GetService<ILibManager>()!;
        ParameterOutputService = Ioc.Default.GetService<OscQueryService>()!;
        ModuleDataService = Ioc.Default.GetService<IModuleDataService>()!;
        OscTarget = Ioc.Default.GetService<IOscTarget>()!;
        OscRecvService = Ioc.Default.GetService<OscRecvService>()!;
        OscSendService = Ioc.Default.GetService<OscSendService>()!;

        // Check installed modules for empty-state banner
        NoModulesInstalled = !ModuleDataService.GetInstalledModules().Any();

        LibManager.LoadedModulesMetadata.CollectionChanged += OnLoadedModulesChanged;
        UpdateTrackingSummary();

        // Message Timer
        OscRecvService.OnMessageReceived += MessageReceived;
        OscSendService.OnMessagesDispatched += MessageDispatched;
        _msgCounterTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _msgCounterTimer.Tick += (_, _) =>
        {
            IsOscReceiving = _messagesRecvd > 0;
            MessagesInPerSecCount = _messagesRecvd.ToString();
            _messagesRecvd = 0;

            IsOscSending = _messagesSent > 0;
            MessagesOutPerSecCount = _messagesSent.ToString();
            _messagesSent = 0;

            UpdateAvatarAndTrackingSummary();
        };
        _msgCounterTimer.Start();
        UpdateAvatarAndTrackingSummary();
    }

    private async Task ExecuteReloadModulesAsync()
    {
        if (IsReloadingModules) return;
        IsReloadingModules = true;
        try
        {
            await LibManager.Initialize();
        }
        finally
        {
            IsReloadingModules = false;
            UpdateTrackingSummary();
        }
    }

    private void OnLoadedModulesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateTrackingSummary();
    }

    private void UpdateAvatarAndTrackingSummary()
    {
        var avatarParams = ParameterOutputService.AvatarParameters;
        if (!ReferenceEquals(avatarParams, _cachedAvatarParams))
        {
            _cachedAvatarParams = avatarParams;
            CurrentParametersCount = avatarParams?.Count ?? 0;
            var legacy = 0;
            if (avatarParams != null)
            {
                for (var i = 0; i < avatarParams.Count; i++)
                {
                    if (avatarParams[i].Deprecated) legacy++;
                }
            }
            LegacyParametersCount = legacy;
            IsLegacyAvatar = legacy > 0;
        }

        var avatarInfo = ParameterOutputService.AvatarInfo;
        IsTestAvatar = avatarInfo?.Id?.StartsWith("local:") ?? false;
        IsNativeFaceTracking = avatarInfo?.FullFaceTracking ?? false;

        var avatarName = avatarInfo?.Name;
        var avatarId = avatarInfo?.Id;
        AvatarDisplayName = string.IsNullOrWhiteSpace(avatarName) ? "—" : avatarName;
        AvatarDisplayId = string.IsNullOrWhiteSpace(avatarId) ? "—" : avatarId;

        UpdateTrackingSummary();
    }

    private void UpdateTrackingSummary()
    {
        var activeCount = 0;
        var anyEye = UnifiedLibManager.EyeStatus == ModuleState.Active;
        var anyExpr = UnifiedLibManager.ExpressionStatus == ModuleState.Active;

        var modules = LibManager.LoadedModulesMetadata;
        for (var i = 0; i < modules.Count; i++)
        {
            var m = modules[i];
            if (m is ModuleRuntimeCard { IsPlaceholder: true } || !m.Active)
                continue;

            activeCount++;
            if (m.UsingEye) anyEye = true;
            if (m.UsingExpression) anyExpr = true;
        }

        ActiveModuleCount = activeCount;
        IsEyeTrackingActive = anyEye;
        IsExpressionTrackingActive = anyExpr;
    }

    private void MessageReceived(OscMessage msg) => _messagesRecvd++;
    private void MessageDispatched(int msgCount) => _messagesSent += msgCount;

    public void Cleanup()
    {
        OscRecvService.OnMessageReceived -= MessageReceived;
        OscSendService.OnMessagesDispatched -= MessageDispatched;
        LibManager.LoadedModulesMetadata.CollectionChanged -= OnLoadedModulesChanged;
        _msgCounterTimer.Stop();
    }

    ~HomePageViewModel()
    {
        OscRecvService.OnMessageReceived -= MessageReceived;
        OscSendService.OnMessagesDispatched -= MessageDispatched;
        _msgCounterTimer.Stop();
    }

    private void ExecuteNavigateToModules()
    {
        var mainViewModel = Ioc.Default.GetRequiredService<MainViewModel>()!;
        mainViewModel.SelectedListItem = mainViewModel.Items[2]; // Module Page
    }

    private void ExecuteDismissWarning()
    {
        NoModulesInstalled = false;
    }
}
