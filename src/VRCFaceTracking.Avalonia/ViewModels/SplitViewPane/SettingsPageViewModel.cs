#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Services;
using VRCFaceTracking.Models;
using VRCFaceTracking.Services;
using Vector = Avalonia.Vector;
using VrcftImage = VRCFaceTracking.Core.Types.Image;

namespace VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;

public partial class SettingsPageViewModel : ViewModelBase, IDisposable
{
    [ObservableProperty]
    [property: SavedSetting("CalibrationEnabled", false)]
    private bool _isCalibrationEnabled;

    [ObservableProperty]
    [property: SavedSetting("ContCalibrationEnabled", false)]
    private bool _isContCalibrationEnabled;

    [ObservableProperty]
    [property: SavedSetting("CalibrationSliderValue", 0.5f)]
    private float _sliderValue;

    [ObservableProperty]
    private List<GithubContributor>? _contributors;

    [ObservableProperty]
    [property: SavedSetting("AutoStartEnabled", false)]
    private bool _isAutoStartEnabled;

    [ObservableProperty]
    private bool _isRiskySettingsEnabled;

    public bool AllRelevantDebug
    {
        get => ParameterSenderService.AllParametersRelevant;
        set => ParameterSenderService.AllParametersRelevant = value;
    }

    public IOscTarget OscTarget { get; private set; }
    public ILibManager LibManager { get; private set; }
    public ILocalSettingsService SettingsService { get; private set; }
    public GithubService GithubService { get; private set; }
    public ParameterSenderService ParameterSenderService { get; private set; }

    public bool HasUpperImage => UpperImageSource is not null;
    public bool HasLowerImage => LowerImageSource is not null;
    public WriteableBitmap? UpperImageSource { get; private set; }
    public WriteableBitmap? LowerImageSource { get; private set; }

    private readonly Action<UnifiedTrackingData> _onUnifiedDataUpdatedHandler;
    private int _uiUpdateQueued;
    private bool _isCleanedUp;
    private bool _isLoadingSettings = true;

    public SettingsPageViewModel()
    {
        OscTarget = Ioc.Default.GetService<IOscTarget>()!;
        GithubService = Ioc.Default.GetService<GithubService>()!;
        LibManager = Ioc.Default.GetService<ILibManager>()!;
        SettingsService = Ioc.Default.GetService<ILocalSettingsService>()!;
        ParameterSenderService = Ioc.Default.GetService<ParameterSenderService>()!;

        _ = LoadSettingsAsync();

        // Initialize hardware debug streams for upper and lower face tracking
        UpperImageSource = InitializeHardwareDebugStream(UnifiedTracking.EyeImageData);
        LowerImageSource = InitializeHardwareDebugStream(UnifiedTracking.LipImageData);

        // Non-blocking, coalesced UI notification so the 100Hz tracking thread is NEVER stalled!
        _onUnifiedDataUpdatedHandler = OnUnifiedDataUpdatedBackground;
        UnifiedTracking.OnUnifiedDataUpdated += _onUnifiedDataUpdatedHandler;

        PropertyChanged += OnSelfPropertyChanged;
    }

    private async Task LoadSettingsAsync()
    {
        try
        {
            await SettingsService.Load(this);
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private void OnSelfPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        if (e.PropertyName is nameof(IsCalibrationEnabled)
            or nameof(IsContCalibrationEnabled)
            or nameof(SliderValue)
            or nameof(IsAutoStartEnabled))
        {
            _ = SettingsService.Save(this);
        }
    }

    private void OnUnifiedDataUpdatedBackground(UnifiedTrackingData _)
    {
        if (_isCleanedUp)
        {
            return;
        }

        // Fast path: skip posting to UI thread completely if no hardware debug camera images exist.
        var hasData = UnifiedTracking.EyeImageData.ImageData != null
                      || UnifiedTracking.LipImageData.ImageData != null
                      || UpperImageSource != null
                      || LowerImageSource != null;
        if (!hasData)
        {
            return;
        }

        if (Interlocked.Exchange(ref _uiUpdateQueued, 1) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(OnTrackingDataUpdated, DispatcherPriority.Background);
    }

    public void Cleanup()
    {
        if (_isCleanedUp)
        {
            return;
        }

        _isCleanedUp = true;
        UnifiedTracking.OnUnifiedDataUpdated -= _onUnifiedDataUpdatedHandler;
        PropertyChanged -= OnSelfPropertyChanged;
    }

    ~SettingsPageViewModel()
    {
        Cleanup();
    }

    private static WriteableBitmap? InitializeHardwareDebugStream(VrcftImage image)
    {
        var imageSize = image.ImageSize;

        if (imageSize is { x: > 0, y: > 0 })
        {
            return new WriteableBitmap(
                new PixelSize(imageSize.x, imageSize.y),
                new Vector(96, 96),
                PixelFormat.Rgba8888,
                AlphaFormat.Opaque);
        }

        return null;
    }

    private void OnTrackingDataUpdated()
    {
        Interlocked.Exchange(ref _uiUpdateQueued, 0);
        if (_isCleanedUp)
        {
            return;
        }

        // Handle eye tracking debug image
        var upperData = UnifiedTracking.EyeImageData.ImageData;
        if (upperData != null)
        {
            UpperImageSource ??= InitializeHardwareDebugStream(UnifiedTracking.EyeImageData);
            if (UpperImageSource != null)
            {
                using var frameBuffer = UpperImageSource.Lock();
                Marshal.Copy(upperData, 0, frameBuffer.Address, upperData.Length);
            }
        }
        else if (UpperImageSource != null)
        {
            UpperImageSource.Dispose();
            UpperImageSource = null;
        }

        // Handle lip tracking debug image
        var lowerData = UnifiedTracking.LipImageData.ImageData;
        if (lowerData != null)
        {
            LowerImageSource ??= InitializeHardwareDebugStream(UnifiedTracking.LipImageData);
            if (LowerImageSource != null)
            {
                using var frameBuffer = LowerImageSource.Lock();
                Marshal.Copy(lowerData, 0, frameBuffer.Address, lowerData.Length);
            }
        }
        else if (LowerImageSource != null)
        {
            LowerImageSource.Dispose();
            LowerImageSource = null;
        }
    }

    private async Task LoadContributors()
    {
        Contributors = await GithubService.GetContributors("benaclejames/VRCFaceTracking");
    }

    public void Dispose()
    {
        Cleanup();
        UpperImageSource?.Dispose();
        UpperImageSource = null;
        LowerImageSource?.Dispose();
        LowerImageSource = null;
        GC.SuppressFinalize(this);
    }
}
