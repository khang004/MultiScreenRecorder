using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using MultiScreenRecorder.Models;
using MultiScreenRecorder.Services;
using MultiScreenRecorder.ViewModels;

namespace MultiScreenRecorder;

public partial class MainWindow : Window
{
    private readonly DisplayService _displayService = new();
    private readonly RecorderService _recorder = new();
    private readonly SettingsService _settingsService = new();
    private readonly UpdateService _updateService = new();
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _displayRefreshTimer;
    private HotKeyWindow? _hotkeys;
    private bool _pendingDisplayRefresh;
    private bool _isShuttingDown;
    private bool _allowClose;
    public ObservableCollection<DisplayViewModel> Displays { get; } = new();

    public MainWindow()
    {
        _settings = _settingsService.Load();
        ThemeService.Apply(_settings.Theme);
        InitializeComponent();
        DataContext = this;

        _displayRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _displayRefreshTimer.Tick += (_, _) =>
        {
            _displayRefreshTimer.Stop();
            RefreshDisplays();
        };

        _recorder.RecordingExitedUnexpectedly += (index, exitCode, error, savedPath) =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(() =>
            {
                var vm = Displays.FirstOrDefault(x => x.Display.Index == index);
                vm?.OnUnexpectedExit(exitCode, error, savedPath);
                UpdateSettingsLock();
            });
        };
        Loaded += (_, _) =>
        {
            RefreshDisplays();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _hotkeys = new HotKeyWindow(this, _settings.StopAllHotkey);
            _hotkeys.DisplayToggleRequested += async index =>
            {
                var vm = Displays.FirstOrDefault(x => x.Display.Index == index);
                if (vm != null && vm.CanToggle) await vm.ToggleCommand.ExecuteAsync(null);
            };
            _hotkeys.StopAllRequested += async () =>
            {
                var tasks = Displays
                    .Where(x => x.IsRecording && x.CanToggle)
                    .ToList()
                    .Select(vm => vm.ToggleCommand.ExecuteAsync(null));
                await Task.WhenAll(tasks);
            };
            UpdateHotkeyStatus();
            _ = CheckUpdatesOnStartupAsync();
        };
        StateChanged += (_, _) =>
        {
            var paused = WindowState == WindowState.Minimized;
            foreach (var display in Displays)
                display.SetPreviewPaused(paused);
        };
    }

    private void UpdateHotkeyStatus()
    {
        var stopLabel = string.IsNullOrWhiteSpace(_settings.StopAllHotkey) ||
                        string.Equals(_settings.StopAllHotkey, "None", StringComparison.OrdinalIgnoreCase)
            ? null
            : _settings.StopAllHotkey.Replace("+", " + ");

        if (_hotkeys != null && _hotkeys.FailedIds.Count > 0)
        {
            var failed = string.Join(", ", _hotkeys.FailedIds.Select(id => $"Ctrl+Alt+{id}"));
            HotkeyStatusText.Text = $"Phím tắt đang bị ứng dụng khác chiếm: {failed}";
        }
        else if (_hotkeys != null && _hotkeys.StopHotkeyFailed && stopLabel != null)
        {
            HotkeyStatusText.Text = $"Ctrl + Alt + 1/2/3 bật/tắt · Phím dừng ({stopLabel}) đang bị ứng dụng khác chiếm";
        }
        else if (stopLabel != null)
        {
            HotkeyStatusText.Text = $"Ctrl + Alt + 1 / 2 / 3 bật/tắt từng màn hình · {stopLabel} dừng tất cả";
        }
        else
        {
            HotkeyStatusText.Text = "Phím tắt: Ctrl + Alt + 1 / 2 / 3 để bật hoặc dừng từng màn hình";
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            _displayRefreshTimer.Stop();
            _displayRefreshTimer.Start();
        });
    }

    private void UpdateDisplaySummary()
    {
        var qualityLabel = _settings.Quality switch
        {
            VideoQuality.Low => "Thấp",
            VideoQuality.High => "Cao",
            _ => "Vừa"
        };
        var fpsLabel = _settings.Fps == 0 ? "Tự động FPS" : $"{_settings.Fps} fps";
        DisplaySummary.Text = $"{Displays.Count} màn hình được phát hiện · {fpsLabel} · {qualityLabel} · Lưu tại {_settings.OutputFolder}";
    }

    private void UpdateSettingsLock()
    {
        var locked = Displays.Any(d => d.IsRecording || d.IsBusy);
        SettingsButton.IsEnabled = !locked;
        SettingsButton.Opacity = locked ? 0.55 : 1.0;

        if (!locked && _pendingDisplayRefresh)
        {
            _pendingDisplayRefresh = false;
            RefreshDisplays();
        }
    }

    private void DisplayVm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DisplayViewModel.IsRecording) or nameof(DisplayViewModel.IsBusy))
            UpdateSettingsLock();
    }

    private void SaveSettingsSafe()
    {
        try
        {
            _settingsService.Save(_settings);
        }
        catch (Exception ex)
        {
            DisplaySummary.Text = $"Không thể lưu cài đặt: {ex.Message}";
        }
    }

    private async Task CheckUpdatesOnStartupAsync()
    {
        try
        {
            var result = await _updateService.CheckForUpdateAsync();
            if (!result.Success || !result.HasUpdate || result.Manifest == null)
                return;

            // Never prompt or update while recording or saving video.
            if (Displays.Any(d => d.IsRecording || d.IsBusy))
                return;

            await PromptAndInstallUpdateAsync(result.Manifest);
        }
        catch
        {
            // Offline or error must not disrupt normal app operation.
        }
    }

    internal async Task PromptAndInstallUpdateAsync(UpdateManifest manifest)
    {
        if (Displays.Any(d => d.IsRecording || d.IsBusy))
        {
            System.Windows.MessageBox.Show(
                this,
                "Không thể cập nhật khi đang quay hoặc đang lưu video. Hãy dừng quay trước.",
                "Cập nhật",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var notes = string.IsNullOrWhiteSpace(manifest.Notes) ? "Không có ghi chú." : manifest.Notes;
        var answer = System.Windows.MessageBox.Show(
            this,
            $"Có phiên bản mới: v{manifest.Version} (build {manifest.Build})\n" +
            $"Phiên bản hiện tại: {AppVersionInfo.DisplayString}\n\n" +
            $"Nội dung:\n{notes}\n\n" +
            "Bạn có muốn tải về và cài đặt ngay không? (Cài đặt và video sẽ được giữ nguyên.)",
            "Có bản cập nhật mới",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        try
        {
            DisplaySummary.Text = $"Đang tải bản cập nhật v{manifest.Version} (build {manifest.Build})...";
            var installerPath = await _updateService.DownloadAndVerifyAsync(manifest);
            if (Displays.Any(d => d.IsRecording || d.IsBusy))
            {
                DisplaySummary.Text = "Đã tải bản cập nhật. Hãy dừng quay để cài đặt.";
                return;
            }
            UpdateService.LaunchInstallerAndExit(installerPath, Close);
        }
        catch (Exception ex)
        {
            UpdateDisplaySummary();
            System.Windows.MessageBox.Show(
                this,
                $"Cập nhật thất bại: {ex.Message}\nỨng dụng vẫn tiếp tục chạy bình thường.",
                "Lỗi cập nhật",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        if (Displays.Any(d => d.IsRecording || d.IsBusy)) return;

        var dialog = new SettingsWindow(_settings, () =>
        {
            SaveSettingsSafe();
            _hotkeys?.UpdateStopHotkey(_settings.StopAllHotkey);
            UpdateDisplaySummary();
            UpdateHotkeyStatus();
        }, _updateService, PromptAndInstallUpdateAsync)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private void RefreshDisplays()
    {
        if (Displays.Any(d => d.IsRecording || d.IsBusy))
        {
            _pendingDisplayRefresh = true;
            DisplaySummary.Text = "Phát hiện thay đổi màn hình — sẽ tự cập nhật sau khi dừng quay.";
            return;
        }

        _pendingDisplayRefresh = false;
        foreach (var existing in Displays)
        {
            existing.PropertyChanged -= DisplayVm_PropertyChanged;
            existing.Dispose();
        }

        Displays.Clear();
        foreach (var display in _displayService.GetDisplays().Take(3))
        {
            var vm = new DisplayViewModel(display, _recorder, _settings);
            vm.PropertyChanged += DisplayVm_PropertyChanged;
            Displays.Add(vm);
        }

        UpdateSettingsLock();
        UpdateDisplaySummary();
    }

    private void RefreshAudio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DisplayViewModel vm } && vm.CanEditAudioSource)
            vm.RefreshAudioSources();
    }
    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_settings.OutputFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", _settings.OutputFolder) { UseShellExecute = true });
    }

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            base.OnClosing(e);
            return;
        }

        if (Displays.Any(d => d.IsRecording || d.IsBusy))
        {
            e.Cancel = true;
            if (_isShuttingDown) return;
            _isShuttingDown = true;
            IsEnabled = false;
            DisplaySummary.Text = "Đang dừng và lưu tất cả video trước khi thoát...";
            _displayRefreshTimer.Stop();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _hotkeys?.Dispose();

            foreach (var display in Displays)
                display.Dispose();

            try
            {
                await Task.WhenAll(Displays.ToList().Select(display => display.StopForExitAsync()));
            }
            finally
            {
                _allowClose = true;
                Close();
            }
            return;
        }

        _displayRefreshTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _hotkeys?.Dispose();
        foreach (var display in Displays)
            display.Dispose();
        base.OnClosing(e);
    }
}
