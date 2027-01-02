using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VRCFaceTracking.Avalonia.ViewModels;

namespace VRCFaceTracking.Avalonia.Views;

public partial class MainWindow : Window
{
    private long _lastTrimTick;

    // constructor with 1 parameter is needed to stop the DI to instantly create the window (when declared as singleton)
    // during the startup phase and crashing the whole android app
    // with "Specified method is not supported window" error
    public MainWindow(MainViewModel vm)
    {
        DataContext = vm;
        InitializeComponent();
        AdjustTitleBarForPlatform();
        AppNameAndVersion.Text = $"VRCFaceTracking v{Assembly.GetExecutingAssembly().GetName().Version}";
        Window.Title = AppNameAndVersion.Text;

        PropertyChanged += OnWindowPropertyChanged;
    }

    public MainWindow() : this(new MainViewModel())
    {
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized)
        {
            TrimBackgroundMemory();
        }
    }

    /// <summary>
    /// Gently compacts managed memory and trims unused OS working set when the window is minimized or hidden
    /// to the tray (throttled to at most once every 30s so rapid toggles never cause GC churn).
    /// </summary>
    public void TrimBackgroundMemory()
    {
        var now = Environment.TickCount64;
        if (now - _lastTrimTick < 30_000)
        {
            return;
        }
        _lastTrimTick = now;

        Task.Run(() =>
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var process = Process.GetCurrentProcess();
                    SetProcessWorkingSetSizeEx(process.Handle, new IntPtr(-1), new IntPtr(-1), 0);
                }
                catch
                {
                    // Best-effort OS working-set trim.
                }
            }
        });
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSizeEx(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize, uint flags);

    private void AdjustTitleBarForPlatform()
    {
        if (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid()) // mobile
        {
            // elements are already disabled.
        }
        else if (OperatingSystem.IsMacOS())
        {
            ApplicationTitleBar.IsVisible = true;
            TitleBarContent.HorizontalAlignment = HorizontalAlignment.Center;
        }
        else if (OperatingSystem.IsWindows())
        {
            ApplicationTitleBar.IsVisible = true;
            TitleBarContent.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else if (OperatingSystem.IsLinux())
        {
            // Linux has so many edge cases, we will just let the OS handle titlebars.
            SystemDecorations = SystemDecorations.Full;
            ExtendClientAreaToDecorationsHint = false;
        }
        else // unknown platform, revert to use platform's decorations
        {
            SystemDecorations = SystemDecorations.Full;
            ExtendClientAreaToDecorationsHint = false;
        }
    }
}
