#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using VRCFaceTracking.Avalonia.Helpers;
using VRCFaceTracking.Avalonia.Models;
using VRCFaceTracking.Avalonia.Services;
using VRCFaceTracking.Avalonia.Views;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Services;

namespace VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;

public partial class ModuleRegistryViewModel : ViewModelBase
{
    private readonly DropOverlayService _dropOverlayService;
    [ObservableProperty] private ModuleEntry? _module;
    [ObservableProperty] private int _moduleRating;

    private readonly SemaphoreSlim _moduleRatingLock = new(1);

    [ObservableProperty] private bool _modulesDetected;
    [ObservableProperty] private bool _noRemoteModulesDetected;
    [ObservableProperty] private bool _isLocalTabSelected;

    private ModuleEntry[] _registryInfos = [];

    private bool _requestReinit;
    private bool _isRenumbering;

    [ObservableProperty] private string _searchText = string.Empty;

    public ModuleRegistryViewModel()
    {
        _moduleRegistryView = Ioc.Default.GetService<ModuleRegistryView>()!;
        _moduleDataService = Ioc.Default.GetService<ModuleDataService>()!;
        _moduleInstaller = Ioc.Default.GetService<ModuleInstaller>()!;
        _libManager = Ioc.Default.GetService<ILibManager>()!;
        _dropOverlayService = Ioc.Default.GetService<DropOverlayService>()!;

        ModuleRegistryView.ModuleSelected += ModuleSelected;
        ModuleRegistryView.LocalModuleInstalled += LocalModuleInstalled;
        ModuleRegistryView.RemoteModuleInstalled += RemoteModuleInstalled;

        var remote = _moduleRegistryView.GetRemoteModules();
        _noRemoteModulesDetected = remote == null;
        _registryInfos = remote ?? [];

        ResetInstalledModulesList(true);

        InstalledModules.CollectionChanged += OnLocalModuleCollectionChanged;

        // Hide UI if the user has no remote modules (IE no internet connection) and no local modules
        _modulesDetected = !_noRemoteModulesDetected || InstalledModules.Count > 0;

        foreach (var module in _registryInfos) FilteredModuleInfos.Add(module);
    }

    public ObservableCollection<ModuleEntry> FilteredModuleInfos { get; } = [];
    public ObservableCollection<ModuleEntry> InstalledModules { get; set; } = [];
    private ModuleRegistryView _moduleRegistryView { get; }
    private ModuleDataService _moduleDataService { get; }
    private ModuleInstaller _moduleInstaller { get; }
    private ILibManager _libManager { get; }

    public bool RequestReinit
    {
        get => _requestReinit;
        set
        {
            if (_requestReinit != value)
            {
                _requestReinit = value;
                OnPropertyChanged();
            }
        }
    }

    public int CorrectedModuleCount => Math.Max(0, InstalledModules.Count - 1);

    private void RequestReinitialize()
    {
        RequestReinit = true;
    }

    public async void ModuleTryReinitialize()
    {
        if (RequestReinit)
        {
            RequestReinit = false;
            var installedModules = InstalledModules.ToList();
            await _moduleDataService.SaveInstalledModulesDataAsync(installedModules);
            // Initialize tears down running modules first, then reloads them in the saved order.
            await _libManager.Initialize();
        }
    }

    private void ModuleRatingChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ModuleRating))
            return;

        if (Module is null || Module.IsLocal)
            return;

        _ = _moduleDataService.SetMyRatingAsync(Module, ModuleRating);
    }

    partial void OnSearchTextChanged(string value)
    {
        UpdateFilteredModules();
    }

    private void UpdateFilteredModules()
    {
        var filtered = string.IsNullOrWhiteSpace(SearchText)
            ? _registryInfos
            : _registryInfos.Where(m =>
                (m.ModuleName?.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (m.DllFileName?.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (m.AuthorName?.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (m.ModuleDescription?.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ?? false));

        FilteredModuleInfos.Clear();
        foreach (var module in filtered) FilteredModuleInfos.Add(module);
    }

    private void ModuleSelected(ModuleEntry module)
    {
        // Dispatcher.Post takes an Action, so this lambda is effectively async void: anything
        // that escapes it is rethrown on the dispatcher and terminates the whole process.
        // Ratings come from a remote registry, so every failure path has to be contained here.
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                Module = module;

                // Local modules don't have ratings
                if (Module.IsLocal)
                {
                    ModuleRating = 0;
                    return;
                }

                var myRating = await _moduleDataService.GetMyRatingAsync(module);

                await _moduleRatingLock.WaitAsync();
                try
                {
                    if (Module?.ModuleId != module.ModuleId)
                        return;

                    PropertyChanged -= ModuleRatingChanged;
                    ModuleRating = myRating ?? 0;
                    PropertyChanged += ModuleRatingChanged;
                }
                finally
                {
                    _moduleRatingLock.Release();
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Failed to load rating for module '{module.ModuleId}': {e}");
                ModuleRating = 0;
            }
        });
    }

    private void LocalModuleInstalled()
    {
        _registryInfos = _moduleRegistryView.GetRemoteModules() ?? [];

        ResetInstalledModulesList();

        FilteredModuleInfos.Clear();
        foreach (var module in _registryInfos) FilteredModuleInfos.Add(module);

        ModulesDetected = true;
    }

    public async void OnLocalModuleCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isRenumbering) return;

        InstalledModules.CollectionChanged -= OnLocalModuleCollectionChanged;
        try
        {
            RenumberModules();
            var installedModules = InstalledModules.ToList();
            await _moduleDataService.SaveInstalledModulesDataAsync(installedModules);
            RequestReinitialize();
        }
        finally
        {
            InstalledModules.CollectionChanged += OnLocalModuleCollectionChanged;
        }
    }

    public async Task RemoteModuleInstalled(ModuleEntry module)
    {
        switch (module.InstallationState)
        {
            case InstallState.NotInstalled or InstallState.Outdated:
                {
                    var path = await _moduleInstaller.InstallRemoteModule(module);
                    if (!string.IsNullOrEmpty(path))
                    {
                        module.InstallationState = InstallState.Installed;
                        await _moduleDataService.IncrementDownloadsAsync(module);
                        module.Downloads++;
                    }

                    break;
                }
            case InstallState.Installed:
                {
                    await _moduleInstaller.UninstallModule(module);
                    module.InstallationState = InstallState.NotInstalled;
                    break;
                }
        }

        ResetInstalledModulesList(suppressReinit: true);
    }

    private void ResetInstalledModulesList(bool suppressReinit = false)
    {
        var installedModules = _moduleDataService.GetInstalledModuleEntries();

        _isRenumbering = true;
        try
        {
            foreach (var existing in InstalledModules)
            {
                existing.PropertyChanged -= OnLocalModulePropertyChanged;
            }

            InstalledModules.Clear();
            foreach (var installedModule in installedModules)
            {
                installedModule.PropertyChanged += OnLocalModulePropertyChanged;
                InstalledModules.Add(installedModule);
            }

            RenumberModules();
            OnPropertyChanged(nameof(CorrectedModuleCount));
        }
        finally
        {
            _isRenumbering = false;
        }

        if (!suppressReinit)
            RequestReinitialize();
    }

    private async void OnLocalModulePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isRenumbering || sender is not ModuleEntry module)
            return;

        if (e.PropertyName == nameof(ModuleEntry.Order))
        {
            var desiredIndex = Math.Clamp(module.Order, 0, Math.Max(0, InstalledModules.Count - 1));
            var currentIndex = InstalledModules.IndexOf(module);
            if (currentIndex >= 0 && desiredIndex != currentIndex)
            {
                _isRenumbering = true;
                try
                {
                    InstalledModules.Move(currentIndex, desiredIndex);
                    RenumberModules();
                }
                finally
                {
                    _isRenumbering = false;
                }

                RequestReinitialize();
                await _moduleDataService.SaveInstalledModulesDataAsync(InstalledModules.ToList());
            }

            return;
        }

        if (e.PropertyName is nameof(ModuleEntry.Instantiatable)
            or nameof(ModuleEntry.EnableEye)
            or nameof(ModuleEntry.EnableExpression)
            or nameof(ModuleEntry.EnableHead))
        {
            RequestReinitialize();
            await _moduleDataService.SaveInstalledModulesDataAsync(InstalledModules.ToList());
        }
    }

    private void RenumberModules()
    {
        var previous = _isRenumbering;
        _isRenumbering = true;
        try
        {
            for (var i = 0; i < InstalledModules.Count; i++)
            {
                InstalledModules[i].Order = i;
            }
        }
        finally
        {
            _isRenumbering = previous;
        }
    }

    public void OpenModuleUrl()
    {
        if (!string.IsNullOrWhiteSpace(_module?.ModulePageUrl))
        {
            URLHelpers.OpenUrl(_module.ModulePageUrl);
        }
    }

    public void SetDropOverlay(bool show)
    {
        if (show) _dropOverlayService.Show();
        else _dropOverlayService.Hide();
    }

    public void DetachedFromVisualTree()
    {
        ModuleRegistryView.ModuleSelected -= ModuleSelected;
        ModuleRegistryView.LocalModuleInstalled -= LocalModuleInstalled;
        ModuleRegistryView.RemoteModuleInstalled -= RemoteModuleInstalled;
        foreach (var m in InstalledModules)
        {
            m.PropertyChanged -= OnLocalModulePropertyChanged;
        }

        _ = _moduleDataService.SaveInstalledModulesDataAsync(InstalledModules.ToList());
        ModuleTryReinitialize();
    }
}
