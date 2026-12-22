using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MultiScreenRecorder.Models;
using MultiScreenRecorder.Services;
using Forms = System.Windows.Forms;

namespace MultiScreenRecorder;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _onChanged;
    private readonly UpdateService _updateService;
    private readonly Func<UpdateManifest, Task> _onInstallUpdate;
    private bool _isLoading;

    public SettingsWindow(
        AppSettings settings,
        Action onChanged,
        UpdateService updateService,
        Func<UpdateManifest, Task> onInstallUpdate)
    {
        InitializeComponent();
        _settings = settings;
        _onChanged = onChanged;
        _updateService = updateService;
        _onInstallUpdate = onInstallUpdate;
        LoadValues();
    }

    private void LoadValues()
    {
        _isLoading = true;
        try
        {
            ThemeDarkRadio.IsChecked = _settings.Theme == AppTheme.Dark;
            ThemeLightRadio.IsChecked = _settings.Theme == AppTheme.Light;
            ThemeSystemRadio.IsChecked = _settings.Theme == AppTheme.System;

            FpsAutoRadio.IsChecked = _settings.Fps == 0;
            Fps30Radio.IsChecked = _settings.Fps == 30;
            Fps60Radio.IsChecked = _settings.Fps == 60;
            Fps90Radio.IsChecked = _settings.Fps == 90;
            Fps120Radio.IsChecked = _settings.Fps == 120;

            var displays = new DisplayService().GetDisplays().Take(3).ToList();
            if (displays.Count > 0)
            {
                var summary = string.Join(" · ", displays.Select(d => $"{d.FriendlyName}: {d.RefreshRate} Hz (đề xuất {d.RecommendedFps} fps)"));
                DetectedFpsText.Text = $"Phát hiện: {summary}";
            }

            VersionText.Text = $"Phiên bản hiện tại: {AppVersionInfo.DisplayString}";

            QualityLowRadio.IsChecked = _settings.Quality == VideoQuality.Low;
            QualityHighRadio.IsChecked = _settings.Quality == VideoQuality.High;
            QualityMediumRadio.IsChecked = _settings.Quality == VideoQuality.Medium;

            FolderText.Text = _settings.OutputFolder;
            FolderText.ToolTip = _settings.OutputFolder;

            ShowCursorCheckBox.IsChecked = _settings.ShowCursor;

            var selectedIndex = -1;
            for (var i = 0; i < StopHotkeyCombo.Items.Count; i++)
            {
                if (StopHotkeyCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag?.ToString(), _settings.StopAllHotkey, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIndex = i;
                    break;
                }
            }
            StopHotkeyCombo.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 8; // default F9
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void ShowCursor_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _settings.ShowCursor = ShowCursorCheckBox.IsChecked == true;
        _onChanged();
    }

    private void StopHotkey_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        if (StopHotkeyCombo.SelectedItem is ComboBoxItem item && item.Tag?.ToString() is { } tag)
        {
            _settings.StopAllHotkey = tag;
            _onChanged();
        }
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _settings.Theme = ThemeLightRadio.IsChecked == true
            ? AppTheme.Light
            : ThemeSystemRadio.IsChecked == true
                ? AppTheme.System
                : AppTheme.Dark;
        ThemeService.Apply(_settings.Theme);
        _onChanged();
    }

    private void Fps_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _settings.Fps = FpsAutoRadio.IsChecked == true
            ? 0
            : Fps30Radio.IsChecked == true
                ? 30
                : Fps90Radio.IsChecked == true
                    ? 90
                    : Fps120Radio.IsChecked == true
                        ? 120
                        : 60;
        _onChanged();
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        UpdateStatusText.Text = "Đang kiểm tra cập nhật...";
        var btn = sender as System.Windows.Controls.Button;
        if (btn != null) btn.IsEnabled = false;
        try
        {
            var result = await _updateService.CheckForUpdateAsync();
            UpdateStatusText.Text = result.Message;
            if (result.Success && result.HasUpdate && result.Manifest != null)
            {
                await _onInstallUpdate(result.Manifest);
            }
        }
        finally
        {
            if (btn != null) btn.IsEnabled = true;
        }
    }

    private void Quality_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _settings.Quality = QualityLowRadio.IsChecked == true
            ? VideoQuality.Low
            : QualityHighRadio.IsChecked == true
                ? VideoQuality.High
                : VideoQuality.Medium;
        _onChanged();
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Chọn thư mục lưu video quay màn hình",
            SelectedPath = Directory.Exists(_settings.OutputFolder)
                ? _settings.OutputFolder
                : AppSettings.DefaultOutputFolder,
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _settings.OutputFolder = dialog.SelectedPath;
            FolderText.Text = _settings.OutputFolder;
            FolderText.ToolTip = _settings.OutputFolder;
            _onChanged();
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_settings.OutputFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", _settings.OutputFolder) { UseShellExecute = true });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
