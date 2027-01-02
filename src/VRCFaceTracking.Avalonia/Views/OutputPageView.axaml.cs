#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VRCFaceTracking.Avalonia.Helpers;
using VRCFaceTracking.Services;

namespace VRCFaceTracking.Avalonia.Views;

public partial class OutputPageView : UserControl
{
    private static readonly string[] _fileOptions = ["*.txt"];

    private readonly ScrollViewer _scrollViewer;
    private bool _scrollQueued;

    public OutputPageView()
    {
        InitializeComponent();

        _scrollViewer = this.FindControl<ScrollViewer>("LogScroller")!;

        Loaded += OnLoaded;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    public ObservableCollection<string> FilteredLog => OutputPageLogger.FilteredLogs;
    public ObservableCollection<string> AllLog => OutputPageLogger.AllLogs;

    private void OpenLogDirectory(object? sender, RoutedEventArgs e)
    {
        Dispatcher.UIThread.Invoke(() => { URLHelpers.OpenUrl(Core.Utils.UserAccessibleDataDirectory); });
    }

    private void CopyRequested(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;

        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var logString = AllLog.Aggregate("", (current, log) => current + log + "\n");
            await clipboard.SetTextAsync(logString);
        });
    }

    private void SaveRequested(object? sender, RoutedEventArgs e)
    {
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return;

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save VRCFaceTracking.Avalonia Log File",
                SuggestedFileName = "log.txt",
                DefaultExtension = "txt",
                FileTypeChoices =
                [
                    new FilePickerFileType("Text File")
                    {
                        Patterns = _fileOptions
                    }
                ]
            });

            if (file is not null)
            {
                await using var stream = await file.OpenWriteAsync();
                await using var streamWriter = new StreamWriter(stream);
                var logString = AllLog.Aggregate("", (current, log) => current + log + "\n");
                await streamWriter.WriteLineAsync(logString);
            }
        });
    }

    private void OnFilteredLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_scrollQueued)
            return;

        _scrollQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _scrollQueued = false;
            _scrollViewer.ScrollToEnd();
        }, DispatcherPriority.Background);
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _scrollViewer.ScrollToEnd();
        FilteredLog.CollectionChanged -= OnFilteredLogChanged;
        FilteredLog.CollectionChanged += OnFilteredLogChanged;
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        Loaded -= OnLoaded;
        DetachedFromVisualTree -= OnDetachedFromVisualTree;
        FilteredLog.CollectionChanged -= OnFilteredLogChanged;
    }
}
