using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MultiScreenRecorder.Models;
using MultiScreenRecorder.Services;

namespace MultiScreenRecorder.ViewModels;

public partial class DisplayViewModel : ObservableObject, IDisposable
{
    private readonly RecorderService _recorder;
    private readonly AppSettings _settings;
    private readonly ProcessLoopbackService _audioService = new();
    private readonly ScreenPreviewService _previewService;
    private readonly System.Windows.Threading.Dispatcher _dispatcher;
    private BitmapSource? _pendingFrame;
    private int _framePushQueued;
    public DisplayInfo Display { get; }
    public ObservableCollection<AudioSourceOption> AudioSources { get; } = new();
    [ObservableProperty] private AudioSourceOption? selectedAudioSource;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private BitmapSource? previewImage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditAudioSource))]
    private bool isRecording;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    [NotifyPropertyChangedFor(nameof(CanEditAudioSource))]
    private bool isBusy;
    [ObservableProperty] private string status = "Sẵn sàng";
    [ObservableProperty] private string outputPath = "Chưa quay";

    public bool HasPreview => PreviewImage != null;
    public bool CanToggle => !IsBusy;
    public bool CanEditAudioSource => !IsBusy && !IsRecording;

    public DisplayViewModel(DisplayInfo display, RecorderService recorder, AppSettings settings)
    {
        Display = display;
        _recorder = recorder;
        _settings = settings;
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _previewService = new ScreenPreviewService(display, OnPreviewFrame);
        RefreshAudioSources();
        _previewService.Start();
    }

    private void OnPreviewFrame(BitmapSource? frame)
    {
        // Drop intermediate frames so the UI dispatcher never backs up.
        Interlocked.Exchange(ref _pendingFrame, frame);
        if (Interlocked.Exchange(ref _framePushQueued, 1) != 0)
            return;

        if (_dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() =>
        {
            var latest = Interlocked.Exchange(ref _pendingFrame, null);
            Interlocked.Exchange(ref _framePushQueued, 0);
            PreviewImage = latest;
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    public void SetPreviewPaused(bool paused) => _previewService.SetPaused(paused);

    public void Dispose() => _previewService.Dispose();

    public void RefreshAudioSources()
    {
        var previousPid = SelectedAudioSource?.ProcessId ?? 0;
        AudioSources.Clear();
        foreach (var item in _audioService.GetAudioSources())
            AudioSources.Add(item);

        SelectedAudioSource = AudioSources.FirstOrDefault(x => x.ProcessId == previousPid)
                              ?? AudioSources.FirstOrDefault()
                              ?? AudioSourceOption.None;
    }

    [RelayCommand]
    public async Task ToggleAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (IsRecording)
            {
                Status = "Đang lưu video...";
                var result = await _recorder.StopAsync(Display.Index);
                IsRecording = false;
                if (!string.IsNullOrEmpty(result.OutputPath))
                    OutputPath = result.OutputPath;
                Status = result.WarningMessage != null
                    ? $"Cảnh báo: {result.WarningMessage}"
                    : "Đã lưu video (.mp4)";
            }
            else
            {
                var audioPid = SelectedAudioSource?.ProcessId ?? 0;
                Status = "Đang khởi động...";
                OutputPath = await _recorder.StartAsync(Display, _settings, audioPid);
                IsRecording = true;
                var audioTag = audioPid != 0 ? " · Có tiếng" : " · Không tiếng";
                var cursorTag = _settings.ShowCursor ? "" : " · Ẩn chuột";
                var effectiveFps = _settings.Fps == 0 ? Display.RecommendedFps : _settings.Fps;
                Status = $"Đang quay ({_recorder.ActiveCaptureBackend}/{_recorder.ActiveEncoderName} · {effectiveFps} fps{audioTag}{cursorTag})";
            }
        }
        catch (Exception ex)
        {
            Status = "Lỗi: " + ex.Message;
            IsRecording = _recorder.IsRecording(Display.Index);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void OnUnexpectedExit(int exitCode, string errorDetail, string? savedPath = null)
    {
        if (!IsRecording) return;
        IsRecording = false;
        if (!string.IsNullOrEmpty(savedPath))
            OutputPath = savedPath;
        Status = string.IsNullOrWhiteSpace(errorDetail)
            ? $"FFmpeg dừng đột ngột (mã {exitCode})"
            : $"FFmpeg dừng đột ngột (mã {exitCode}): {errorDetail}";
    }

    public async Task StopForExitAsync()
    {
        if (!IsRecording) return;
        IsBusy = true;
        Status = "Đang lưu video...";
        try
        {
            var result = await _recorder.StopAsync(Display.Index);
            if (!string.IsNullOrEmpty(result.OutputPath))
                OutputPath = result.OutputPath;
            Status = result.WarningMessage != null
                ? $"Cảnh báo: {result.WarningMessage}"
                : "Đã lưu video (.mp4)";
        }
        finally
        {
            IsRecording = false;
            IsBusy = false;
        }
    }
}
