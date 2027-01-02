#nullable enable

using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using VRCFaceTracking.Avalonia.ViewModels.SplitViewPane;
using VRCFaceTracking.Contracts.Services;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Services;

namespace VRCFaceTracking.Avalonia.Views;

public partial class SettingsPageView : UserControl
{
    private readonly IThemeSelectorService _themeSelectorService;
    private readonly ILanguageSelectorService _languageSelectorService;
    private readonly IMainService _mainService;
    private readonly ComboBox _themeComboBox;
    private readonly ComboBox _langComboBox;
    private bool _isInitializing = true;

    public SettingsPageView()
    {
        InitializeComponent();

        _themeSelectorService = Ioc.Default.GetService<IThemeSelectorService>()!;
        _themeComboBox = this.Find<ComboBox>("ThemeCombo")!;

        _languageSelectorService = Ioc.Default.GetService<ILanguageSelectorService>()!;
        _langComboBox = this.Find<ComboBox>("LangCombo")!;

        _mainService = Ioc.Default.GetService<IMainService>()!;

        UpdateThemes();

        if (_themeSelectorService.Theme is null)
        {
            _ = _themeSelectorService.SetThemeAsync(ThemeVariant.Default);
        }

        if (string.IsNullOrEmpty(_languageSelectorService.Language))
        {
            _ = _languageSelectorService.SetLanguageAsync(LanguageSelectorService.DefaultLanguage);
        }

        var themeIndex = _themeSelectorService.Theme?.ToString() switch
        {
            "Default" or "DefaultTheme" => 0,
            "Light" => 1,
            "Dark" => 2,
            _ => 0
        };
        _themeComboBox.SelectedIndex = themeIndex;

        var langIndex = _languageSelectorService.Language switch
        {
            "DefaultLanguage" => 0,
            "en" => 1,
            "es" => 2,
            "ja" => 3,
            "pl" => 4,
            "zh" => 5,
            _ => 0
        };
        _langComboBox.SelectedIndex = langIndex;

        _isInitializing = false;
        _themeComboBox.SelectionChanged += ThemeComboBox_SelectionChanged;
        _langComboBox.SelectionChanged += LangComboBox_SelectionChanged;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _themeComboBox.SelectionChanged -= ThemeComboBox_SelectionChanged;
        _langComboBox.SelectionChanged -= LangComboBox_SelectionChanged;
        DetachedFromVisualTree -= OnDetachedFromVisualTree;

        if (DataContext is SettingsPageViewModel vm)
        {
            vm.Cleanup();
        }
    }

    private void ThemeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _themeComboBox.SelectedItem is not ComboBoxItem comboBoxItem)
            return;

        var variant = comboBoxItem.Name switch
        {
            "DefaultTheme" => ThemeVariant.Default,
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };

        if (Equals(_themeSelectorService.Theme, variant))
            return;

        Dispatcher.UIThread.InvokeAsync(async () => await _themeSelectorService.SetThemeAsync(variant));
    }

    private void LangComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _langComboBox.SelectedItem is not ComboBoxItem item || string.IsNullOrEmpty(item.Name))
            return;

        if (string.Equals(_languageSelectorService.Language, item.Name, StringComparison.OrdinalIgnoreCase))
            return;

        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            await _languageSelectorService.SetLanguageAsync(item.Name);
            _isInitializing = true;
            try
            {
                UpdateThemes();
            }
            finally
            {
                _isInitializing = false;
            }
            RefreshLocalizedText();
        });
    }

    // 刷新界面所有本地化文本
    private void RefreshLocalizedText()
    {
        var stackPanel = this.Content as StackPanel;
        if (stackPanel == null)
        {
            if (this.Content is ScrollViewer sv && sv.Content is StackPanel sp)
                stackPanel = sp;
        }
        if (stackPanel == null) return;

        if (SettingsHeader != null)
            SettingsHeader.Text = Assets.Resources.Shell_Settings_Content;

        foreach (var child in stackPanel.Children)
        {
            if (child is Controls.SettingsBlock settingsBlock)
            {
                if (settingsBlock.IconPath == "DarkLightTheme")
                {
                    settingsBlock.Title = Assets.Resources.ThemeSettings_Header;
                    settingsBlock.Description = Assets.Resources.ThemeSettings_Description;
                }
                else if (settingsBlock.IconPath == "LanguageRegular")
                {
                    settingsBlock.Title = Assets.Resources.Settings_Language_Header;
                    settingsBlock.Description = Assets.Resources.Settings_Language_Description;
                }
                else if (settingsBlock.IconPath == "WirelessRegular")
                {
                    settingsBlock.Title = Assets.Resources.OscSettings_Header;
                    settingsBlock.Description = Assets.Resources.OscSettings_Description;
                }
            }
            else if (child is Controls.SettingsToggle settingsToggle)
            {
                settingsToggle.Title = Assets.Resources.AutoStartSettings_Header;
                settingsToggle.Description = Assets.Resources.AutoStartSettings_Description;
            }
            else if (child is Controls.SettingsExpanderToggle expanderToggle)
            {
                expanderToggle.Title = Assets.Resources.RiskySettings_Header;
                expanderToggle.Description = Assets.Resources.RiskySettings_Description;
            }
            else if (child is Controls.SettingsExpander expander)
            {
                expander.Title = Assets.Resources.HardwareDebug_Header;
                expander.Description = Assets.Resources.HardwareDebug_Description;
            }
        }
    }

    // Workaround for https://github.com/AvaloniaUI/Avalonia/issues/4460
    private void UpdateThemes()
    {
        var selectedIndex = _themeComboBox.SelectedIndex;
        _themeComboBox.Items.Clear();
        _themeComboBox.Items.Add(new ComboBoxItem { Content = Assets.Resources.Settings_Theme_Default_Content, Name = "DefaultTheme" });
        _themeComboBox.Items.Add(new ComboBoxItem { Content = Assets.Resources.Settings_Theme_Light_Content, Name = "Light" });
        _themeComboBox.Items.Add(new ComboBoxItem { Content = Assets.Resources.Settings_Theme_Dark_Content, Name = "Dark" });
        _themeComboBox.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
    }

    private void Calibration_OnClick(object? sender, RoutedEventArgs e)
    {
    }

    private void ReInit_OnClick(object? sender, RoutedEventArgs e)
    {
        _mainService.Teardown();
        _mainService.InitializeAsync();
    }

    private void Reset_OnClick(object? sender, RoutedEventArgs e)
    {
        using var _ = File.Create(Path.Combine(VRCFaceTracking.Core.Utils.PersistentDataDirectory, "reset"));
    }
}
