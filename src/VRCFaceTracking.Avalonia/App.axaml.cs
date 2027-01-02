using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Activation;
using VRCFaceTracking.Avalonia.Services;
using VRCFaceTracking.Avalonia.Services.Modules;
using VRCFaceTracking.Avalonia.ViewModels;
using VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;
using VRCFaceTracking.Avalonia.Views;
using VRCFaceTracking.Contracts.Services;
using VRCFaceTracking.Core;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Services;
using VRCFaceTracking.Models;
using VRCFaceTracking.Services;

namespace VRCFaceTracking.Avalonia;

public partial class App : Application
{
    public static event Action<NotificationModel> SendNotification;

    private IHost? _host;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // https://github.com/benaclejames/VRCFaceTracking/blob/51405d57cbbd46c92ff176d5211d043ed875ad42/VRCFaceTracking/App.xaml.cs#L61C9-L71C10
        // Check for a "reset" file in the root of the app directory.
        // If one is found, wipe all files from inside it and delete the file.
        var resetFile = Path.Combine(VRCFaceTracking.Core.Utils.PersistentDataDirectory, "reset");
        if (File.Exists(resetFile))
        {
            // Delete everything including files and folders in Utils.PersistentDataDirectory
            foreach (var file in Directory.EnumerateFiles(VRCFaceTracking.Core.Utils.PersistentDataDirectory, "*", SearchOption.AllDirectories))
            {
                File.Delete(file);
            }
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var locator = new ViewLocator();
        DataTemplates.Add(locator);

        var settingsPath = LocalSettingsService.DefaultLocalSettingsFile;
        if (!File.Exists(settingsPath) || new FileInfo(settingsPath).Length == 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath, "{}");
        }

        var hostBuilder = new HostBuilder().
            ConfigureServices((context, services) =>
            {
                services.AddLogging(logging =>
                {
                    logging.ClearProviders();
#if DEBUG
                    logging.AddDebug();
                    logging.AddConsole();
#else
                    logging.SetMinimumLevel(LogLevel.Information);
#endif
                    logging.AddProvider(new OutputLogProvider(Dispatcher.UIThread));
                    logging.AddProvider(new LogFileProvider());
                });

                // Default Activation Handler
                services.AddTransient<ActivationHandler, DefaultActivationHandler>();
                services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);

                services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
                services.AddSingleton<IThemeSelectorService, ThemeSelectorService>();
                services.AddSingleton<ILanguageSelectorService, LanguageSelectorService>();

                services.AddSingleton<IActivationService, ActivationService>();
                services.AddSingleton<IDispatcherService, DispatcherService>();

                // Core Services
                services.AddCommonServices();
                services.AddTransient<IIdentityService, IdentityService>();
                services.AddSingleton<ModuleDataService>();
                services.AddSingleton<IModuleDataService>(provider => provider.GetRequiredService<ModuleDataService>());
                services.AddTransient<GithubService>();

                // Replaces upstream's UnifiedLibManager (registered by AddCommonServices) to honour the user's module load order.
                // Mobile platforms can't spawn upstream's sandbox process, so they host modules in-process.
                if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
                {
                    services.AddSingleton<ILibManager, InProcessLibManager>();
                }
                else
                {
                    services.AddSingleton<ILibManager, SandboxedLibManager>();
                }

                services.AddSingleton<DropOverlayService>();

                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();

                services.AddTransient<OutputPageViewModel>();
                services.AddTransient<ModuleRegistryViewModel>();
                services.AddTransient<SettingsPageViewModel>();
                services.AddTransient<HomePageViewModel>();
                services.AddTransient<MutatorPageViewModel>();
                services.AddTransient<OutputPageView>();
                services.AddTransient<ModuleRegistryView>();
                services.AddTransient<SettingsPageView>();
                services.AddTransient<HomePageView>();
                services.AddTransient<MutatorPageView>();

                // Configuration (guard against empty/corrupted LocalSettings.json)
                IConfiguration config;
                try
                {
                    config = new ConfigurationBuilder()
                        .AddJsonFile(LocalSettingsService.DefaultLocalSettingsFile, optional: true)
                        .Build();
                }
                catch
                {
                    File.WriteAllText(LocalSettingsService.DefaultLocalSettingsFile, "{}");
                    config = new ConfigurationBuilder()
                        .AddJsonFile(LocalSettingsService.DefaultLocalSettingsFile, optional: true)
                        .Build();
                }
                services.Configure<LocalSettingsOptions>(config);
            });

        _host = hostBuilder.Build();
        Ioc.Default.ConfigureServices(_host.Services);

        // Apply saved theme and language synchronously before constructing the UI so every page
        // renders with the user's configured locale and theme on the very first frame.
        var themeSelector = Ioc.Default.GetRequiredService<IThemeSelectorService>();
        var languageSelector = Ioc.Default.GetRequiredService<ILanguageSelectorService>();
        Task.Run(async () =>
        {
            await themeSelector.InitializeAsync().ConfigureAwait(false);
            await languageSelector.InitializeAsync().ConfigureAwait(false);
        }).GetAwaiter().GetResult();

        Task.Run(async () => await _host.StartAsync());

        var activation = Ioc.Default.GetRequiredService<IActivationService>();
        Task.Run(async () =>
        {
            await activation.ActivateAsync(null);
            // Reclaim temporary startup allocations (HTTP registry check, JSON parsing, initial XAML JIT).
            await Task.Delay(TimeSpan.FromSeconds(5));
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
        });

        var vm = Ioc.Default.GetRequiredService<MainViewModel>();
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new MainWindow(vm);
                desktop.ShutdownRequested += OnShutdown;
                break;
            case ISingleViewApplicationLifetime singleViewPlatform:
                singleViewPlatform.MainView = new MainView { DataContext = vm };
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnShutdown(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;

        var vrcft = Ioc.Default.GetRequiredService<IMainService>();
        Task.Run(vrcft.Teardown);
    }

    private void OnTrayToggleWindowClicked(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow window })
            return;

        if (window.IsVisible && window.WindowState != global::Avalonia.Controls.WindowState.Minimized)
        {
            window.Hide();
            window.TrimBackgroundMemory();
        }
        else
        {
            window.Show();
            if (window.WindowState == global::Avalonia.Controls.WindowState.Minimized)
            {
                window.WindowState = global::Avalonia.Controls.WindowState.Normal;
            }
            window.Activate();
        }
    }

    private void OnTrayShutdownClicked(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }
}
