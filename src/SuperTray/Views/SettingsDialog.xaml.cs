using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SuperTray.Core.Models;
using SuperTray.ViewModels;

namespace SuperTray.Views;

/// <summary>
/// Settings dialog configuring Background Guard, Auto-Rules, startup registration, appearance, and backups.
/// </summary>
public sealed partial class SettingsDialog : ContentDialog
{
    private bool _isLoaded;
    private bool _suppressStartupToggle;

    public SettingsDialog(MainViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;

        _suppressStartupToggle = true;
        try
        {
            RunAtStartupSwitch.IsOn = ViewModel.RunAtStartup;
        }
        finally
        {
            _suppressStartupToggle = false;
        }

        SelectComboItemByTag(NewIconPolicyComboBox, ViewModel.NewIconDefaultPolicy.ToString());
        SelectComboItemByTag(ThemeComboBox, ViewModel.ThemePreference.ToString());

        _isLoaded = true;
    }

    private void SettingToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isLoaded)
        {
            return;
        }

        if (DispatcherQueue is not null)
        {
            DispatcherQueue.TryEnqueue(ViewModel.SaveSettings);
        }
        else
        {
            ViewModel.SaveSettings();
        }
    }

    private async void RunAtStartupSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isLoaded || _suppressStartupToggle)
        {
            return;
        }

        RunAtStartupSwitch.IsEnabled = false;
        try
        {
            await ViewModel.SetRunAtStartupAsync(RunAtStartupSwitch.IsOn);

            _suppressStartupToggle = true;
            try
            {
                RunAtStartupSwitch.IsOn = ViewModel.RunAtStartup;
            }
            finally
            {
                _suppressStartupToggle = false;
            }
        }
        finally
        {
            RunAtStartupSwitch.IsEnabled = true;
        }
    }

    private void NewIconPolicyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded)
        {
            return;
        }

        if (NewIconPolicyComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            Enum.TryParse(tag, out NewIconPolicy policy))
        {
            ViewModel.NewIconDefaultPolicy = policy;
            ViewModel.SaveSettings();
        }
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded)
        {
            return;
        }

        if (ThemeComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            Enum.TryParse(tag, out AppThemePreference theme))
        {
            ViewModel.ThemePreference = theme;
            ViewModel.SaveSettings();

            RequestedTheme = theme switch
            {
                AppThemePreference.Light => ElementTheme.Light,
                AppThemePreference.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    private void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.OpenBackupsFolder();
    }

    private static void SelectComboItemByTag(ComboBox comboBox, string tag)
    {
        foreach (object itemObj in comboBox.Items)
        {
            if (itemObj is ComboBoxItem item &&
                string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }
}
