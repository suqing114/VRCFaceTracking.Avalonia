using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.DependencyInjection;
using VRCFaceTracking.Avalonia.Helpers;
using VRCFaceTracking.Avalonia.Models;
using VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Services;

namespace VRCFaceTracking.Avalonia.Views;

public partial class ModuleRegistryView : UserControl
{
    public ModuleRegistryView()
    {
        InitializeComponent();

        ModuleDataService = Ioc.Default.GetService<ModuleDataService>()!;
        ModuleInstaller = Ioc.Default.GetService<ModuleInstaller>()!;
        LibManager = Ioc.Default.GetService<ILibManager>()!;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
        Loaded += (_, _) =>
        {
            var activeList = TabControl.SelectedIndex == 1 ? LocalModuleList : ModuleList;
            if (activeList.ItemCount > 0)
            {
                if (activeList.SelectedIndex < 0)
                    activeList.SelectedIndex = 0;
                OnModuleSelected(activeList, null);
            }
        };

        this.Get<Button>("BrowseLocal")!.Click += async delegate
        {
            var topLevel = TopLevel.GetTopLevel(this)!;

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select a .zip.",
                AllowMultiple = false,
                FileTypeFilter = [ZIP]
            });

            if (files.Count == 0) return;

            string? path = null;
            try
            {
                path = await ModuleInstaller.InstallLocalModule(files.First().Path.AbsolutePath);
            }
            finally
            {
                if (path != null)
                {
                    LocalModuleInstalled?.Invoke();
                    _ = LibManager.Initialize();
                }
            }
        };

        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private ModuleInstaller ModuleInstaller { get; }
    private ModuleDataService ModuleDataService { get; }
    private ILibManager LibManager { get; }

    private static FilePickerFileType ZIP { get; } = new("Zip Files")
    {
        Patterns = ["*.zip"]
    };

    public static event Action<ModuleEntry>? ModuleSelected;
    public static event Action? LocalModuleInstalled;
    public static event Func<ModuleEntry, Task>? RemoteModuleInstalled;

    private void ReinitButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ModuleRegistryViewModel viewModel)
        {
            viewModel.ModuleTryReinitialize();
        }
    }

    private void DecrementOrder(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ModuleEntry module } && module.Order > 0)
        {
            module.Order--;
        }
    }

    private void IncrementOrder(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ModuleEntry module })
        {
            module.Order++;
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is ModuleRegistryViewModel viewModel)
        {
            viewModel.DetachedFromVisualTree();
        }
    }

    private async void InstallButton_Click(object? sender, RoutedEventArgs e)
    {
        var activeListBox = TabControl.SelectedIndex == 1 ? LocalModuleList : ModuleList;
        var module = (DataContext as ModuleRegistryViewModel)?.Module
                     ?? activeListBox.SelectedItem as ModuleEntry;
        if (module == null) return;

        InstallButton.Content = module.IsInstalled ? "Uninstalling..." : "Installing...";
        InstallButton.IsEnabled = false;
        if (RemoteModuleInstalled != null) await RemoteModuleInstalled(module);
        OnModuleSelected(activeListBox, null);
    }

    private void ModuleSelectionTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabControl tabControl) return;

        if (DataContext is ModuleRegistryViewModel vm)
        {
            vm.IsLocalTabSelected = tabControl.SelectedIndex == 1;
        }

        var currentlySelectedItem = tabControl.SelectedContent;
        if (currentlySelectedItem is not Visual visual) return;

        var listBox = FindChild<ListBox>(visual);
        if (listBox == null) return;

        if (listBox.SelectedIndex == -1 && listBox.ItemCount > 0)
            listBox.SelectedIndex = 0;

        OnModuleSelected(listBox, null);
    }

    private static T? FindChild<T>(Visual parent) where T : Visual
    {
        if (parent is T direct) return direct;
        foreach (var child in parent.GetVisualChildren())
        {
            if (child is T result) return result;
            var foundChild = FindChild<T>(child);
            if (foundChild != null) return foundChild;
        }

        return null;
    }

    private void UpdateInstallButtonStyle(ModuleEntry module)
    {
        InstallButton.Classes.Remove("Primary");
        InstallButton.Classes.Remove("Danger");

        switch (module.InstallationState)
        {
            case InstallState.NotInstalled or InstallState.Outdated:
                InstallButton.Content = module.InstallationState == InstallState.Outdated ? "Update" : "Install";
                InstallButton.Classes.Add("Primary");
                InstallButton.IsEnabled = true;
                break;
            case InstallState.Installed:
                InstallButton.Content = "Uninstall";
                InstallButton.Classes.Add("Danger");
                InstallButton.IsEnabled = true;
                break;
        }
    }

    private void OnModuleSelected(object? sender, SelectionChangedEventArgs? e)
    {
        if (sender is not ListBox moduleListBox) return;
        if (moduleListBox.ItemCount == 0) return;

        var index = moduleListBox.SelectedIndex;
        if (index == -1) index = 0;
        if (index >= moduleListBox.ItemCount) return;
        if (moduleListBox.Items[index] is not ModuleEntry module) return;

        UpdateInstallButtonStyle(module);
        ModuleSelected?.Invoke(module);
    }

    public ModuleEntry[]? GetRemoteModules()
    {
        IEnumerable<ModuleEntry> remoteModules = [];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            Task.Run(async () =>
            {
                remoteModules = await ModuleDataService.GetRemoteModuleEntries()
                    .ConfigureAwait(false);
            }, cts.Token).Wait(cts.Token);
        }
        catch (AggregateException ex) when (ex.InnerException is TaskCanceledException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        var installedModules = ModuleDataService.GetInstalledModuleEntries();

        foreach (var installedModule in installedModules)
        {
            installedModule.InstallationState = InstallState.Installed;
            var remoteModule = remoteModules.FirstOrDefault(x => x.ModuleId == installedModule.ModuleId);
            if (remoteModule != null)
            {
                remoteModule.InstallationState = remoteModule.Version != installedModule.Version
                    ? InstallState.Outdated
                    : InstallState.Installed;
            }
        }

        remoteModules = remoteModules.OrderByDescending(x => x.AuthorName == "dfgHiatus")
            .ThenBy(x => x.ModuleName);

        var modules = remoteModules.ToArray();
        if (modules.Length > 0)
        {
            ModuleList.SelectedIndex = 0;
            ModuleSelected?.Invoke(modules[0]);
        }

        return modules;
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (DataContext is ModuleRegistryViewModel viewModel)
            viewModel.SetDropOverlay(true);
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (DataContext is ModuleRegistryViewModel viewModel)
            viewModel.SetDropOverlay(false);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is ModuleRegistryViewModel viewModel)
            viewModel.SetDropOverlay(false);

        var items = e.Data.GetFiles();
        if (items == null) return;

        foreach (var file in items)
        {
            if (!file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                continue;

            await InstallModule(file);
        }
    }

    private async Task InstallModule(IStorageItem file)
    {
        var path = string.Empty;
        try
        {
            path = await ModuleInstaller.InstallLocalModule(file.Path.AbsolutePath);
        }
        finally
        {
            if (!string.IsNullOrEmpty(path))
            {
                BrowseLocalText.Text = "Successfully installed module(s).";
                LocalModuleInstalled?.Invoke();
                _ = LibManager.Initialize();
            }
            else
            {
                BrowseLocalText.Text = "Failed to install module(s). Check logs for more information.";
            }
        }
    }

    private void ClearSearchBox_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ModuleRegistryViewModel vm)
            vm.SearchText = string.Empty;
    }

    private void OpenLogDirectory(object sender, RoutedEventArgs e)
    {
        Dispatcher.UIThread.Invoke(() => { URLHelpers.OpenUrl(Core.Utils.CustomLibsDirectory); });
    }
}
