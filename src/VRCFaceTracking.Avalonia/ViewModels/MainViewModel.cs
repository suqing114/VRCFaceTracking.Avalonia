using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using VRCFaceTracking.Avalonia.Assets;
using VRCFaceTracking.Avalonia.Models;
using VRCFaceTracking.Avalonia.Services;
using VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;
using VRCFaceTracking.Contracts.Services;

namespace VRCFaceTracking.Avalonia.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly DropOverlayService? _dropOverlayService;
    private readonly ILanguageSelectorService? _languageSelectorService;

    public MainViewModel(IMessenger messenger)
    {
        Items = new ObservableCollection<ListItemTemplate>(BuildTemplates());
        SelectedListItem = Items.First(vm => vm.ModelType == typeof(HomePageViewModel));
        _dropOverlayService = Ioc.Default.GetService<DropOverlayService>();
        _languageSelectorService = Ioc.Default.GetService<ILanguageSelectorService>();

        if (_dropOverlayService != null)
            _dropOverlayService.ShowOverlayChanged += SetOverlay;
        if (_languageSelectorService != null)
            _languageSelectorService.LanguageChanged += OnLanguageChanged;
    }

    private void SetOverlay(bool show)
    {
        IsDropOverlayVisible = show;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var currentType = SelectedListItem?.ModelType ?? typeof(HomePageViewModel);
            var updated = BuildTemplates();
            Items.Clear();
            foreach (var item in updated)
            {
                Items.Add(item);
            }

            SelectedListItem = Items.FirstOrDefault(i => i.ModelType == currentType) ?? Items.FirstOrDefault();
        });
    }

    private static List<ListItemTemplate> BuildTemplates() =>
    [
        new ListItemTemplate(typeof(HomePageViewModel), "HomeRegular", Resources.Shell_Main_Content),
        new ListItemTemplate(typeof(OutputPageViewModel), "TextFirstLineRegular", Resources.Shell_Output_Content),
        new ListItemTemplate(typeof(ModuleRegistryViewModel), "ArrowDownloadRegular", Resources.Shell_ModuleRegistry_Content),
        new ListItemTemplate(typeof(MutatorPageViewModel), "EditRegular", Resources.Shell_TrackingSettings_Content),
        new ListItemTemplate(typeof(SettingsPageViewModel), "SettingsRegular", Resources.Shell_Settings_Content),
    ];

    public MainViewModel() : this(new WeakReferenceMessenger()) { }

    [ObservableProperty]
    private bool _isPaneOpen = true;
    [ObservableProperty]
    private bool _isDropOverlayVisible;

    [ObservableProperty]
    private ViewModelBase _currentPage = new HomePageViewModel();

    [ObservableProperty]
    private ListItemTemplate? _selectedListItem;

    partial void OnSelectedListItemChanged(ListItemTemplate? value)
    {
        if (value is null) return;

        var vm = Design.IsDesignMode
            ? Activator.CreateInstance(value.ModelType)
            : Ioc.Default.GetService(value.ModelType);

        if (vm is not ViewModelBase vmb) return;

        CurrentPage = vmb;
    }

    public ObservableCollection<ListItemTemplate> Items { get; }

    [RelayCommand]
    private void TriggerPane()
    {
        IsPaneOpen = !IsPaneOpen;
    }

    public void DetachedFromVisualTree()
    {
        _dropOverlayService?.Hide();
        if (_dropOverlayService != null)
            _dropOverlayService.ShowOverlayChanged -= SetOverlay;
        if (_languageSelectorService != null)
            _languageSelectorService.LanguageChanged -= OnLanguageChanged;
    }
}
