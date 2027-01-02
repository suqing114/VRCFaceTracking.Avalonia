#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Threading;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;

namespace VRCFaceTracking.Services;

public class OutputPageLogger : ILogger
{
    private const int MaxAllLogs = 1000;
    private const int MaxFilteredLogs = 400;

    private readonly string _categoryName;
    public static readonly ObservableCollection<string> FilteredLogs = new();
    public static readonly ObservableCollection<string> AllLogs = new();

    private static readonly ConcurrentQueue<(LogLevel Level, string Message)> PendingLogs = new();
    private static Dispatcher? _dispatcher;
    private static int _flushScheduled;

    public OutputPageLogger(string categoryName, Dispatcher? queue)
    {
        _categoryName = categoryName;
        _dispatcher = queue;
    }

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => default!;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel) || _dispatcher is null)
            return;

        var line = $"[{_categoryName}] {logLevel}: {formatter(state, exception)}";
        PendingLogs.Enqueue((logLevel, line));

        if (Interlocked.Exchange(ref _flushScheduled, 1) == 0)
        {
            _dispatcher.Post(FlushPendingLogs, DispatcherPriority.Background);
        }
    }

    private static void FlushPendingLogs()
    {
        Interlocked.Exchange(ref _flushScheduled, 0);

        while (PendingLogs.TryDequeue(out var entry))
        {
            AllLogs.Add(entry.Message);
            if (AllLogs.Count > MaxAllLogs)
            {
                AllLogs.RemoveAt(0);
            }

            if (entry.Level >= LogLevel.Information)
            {
                FilteredLogs.Add(entry.Message);
                if (FilteredLogs.Count > MaxFilteredLogs)
                {
                    FilteredLogs.RemoveAt(0);
                }
            }
        }
    }
}
