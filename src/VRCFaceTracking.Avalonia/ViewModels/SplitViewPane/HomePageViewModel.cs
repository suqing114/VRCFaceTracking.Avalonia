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
    [ObservableProperty] private string _avatarDisplayName = "—";
    [ObservableProperty] private string _avatarDisplayId = "—";

    private readonly DispatcherTimer _msgCounterTimer;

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
        CurrentParametersCount = ParameterOutputService.AvatarParameters?.Count ?? 0;
        LegacyParametersCount = ParameterOutputService.AvatarParameters?.Count(p => p.Deprecated) ?? 0;
        IsLegacyAvatar = LegacyParametersCount > 0;
        IsTestAvatar = ParameterOutputService.AvatarInfo?.Id?.StartsWith("local:") ?? false;

        var avatarName = ParameterOutputService.AvatarInfo?.Name;
        var avatarId = ParameterOutputService.AvatarInfo?.Id;
        AvatarDisplayName = string.IsNullOrWhiteSpace(avatarName) ? "—" : avatarName;
        AvatarDisplayId = string.IsNullOrWhiteSpace(avatarId) ? "—" : avatarId;

        UpdateTrackingSummary();
    }

    private void UpdateTrackingSummary()
    {
        var realModules = LibManager.LoadedModulesMetadata
            .Where(m => m is not ModuleRuntimeCard { IsPlaceholder: true })
            .ToList();

        ActiveModuleCount = realModules.Count(m => m.Active);
        IsEyeTrackingActive = UnifiedLibManager.EyeStatus == ModuleState.Active
                              || realModules.Any(m => m.Active && m.UsingEye);
        IsExpressionTrackingActive = UnifiedLibManager.ExpressionStatus == ModuleState.Active
                                     || realModules.Any(m => m.Active && m.UsingExpression);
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
