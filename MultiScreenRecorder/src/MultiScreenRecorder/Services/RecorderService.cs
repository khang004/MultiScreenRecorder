using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using MultiScreenRecorder.Models;

namespace MultiScreenRecorder.Services;

public sealed record StopResult(bool ForcedKill, string OutputPath, string? WarningMessage);

public sealed class RecorderService
{
    private sealed record RecordingSession(
        Process Process,
        string MkvPath,
        string Mp4Path,
        string FfmpegPath,
        string? WavPath,
        AudioCaptureHandle? AudioCapture,
        long VideoStartTimestamp,
        DateTime StartUtc);

    private readonly ProcessLoopbackService _audioService = new();
    private readonly Dictionary<int, RecordingSession> _sessions = new();
    private readonly HashSet<int> _stoppingIndices = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _encoderProbeLock = new(1, 1);
    private string? _cachedEncoder;
    private string? _cachedFfmpegPath;
    private bool? _cachedSupportsDdagrab;

    public event Action<int, int, string, string?>? RecordingExitedUnexpectedly;

    public string ActiveEncoderName => _cachedEncoder ?? "Chưa phát hiện";
    public string ActiveCaptureBackend { get; private set; } = "ddagrab";

    public bool IsRecording(int index)
    {
        lock (_lock)
            return _sessions.TryGetValue(index, out var s) && !s.Process.HasExited;
    }

    public async Task<string> StartAsync(DisplayInfo display, AppSettings settings, uint audioProcessId = 0)
    {
        if (IsRecording(display.Index))
            throw new InvalidOperationException("Màn hình này đang được quay.");

        var ffmpeg = ResolveFfmpeg();
        var encoder = await DetectEncoderAsync(ffmpeg);

        var rootFolder = string.IsNullOrWhiteSpace(settings.OutputFolder)
            ? AppSettings.DefaultOutputFolder
            : settings.OutputFolder;
        var fps = settings.Fps switch
        {
            0 => display.RecommendedFps,
            30 or 60 or 90 or 120 => settings.Fps,
            _ => display.RecommendedFps
        };

        Directory.CreateDirectory(rootFolder);
        var folder = Path.Combine(rootFolder, $"Display-{display.Index}");
        Directory.CreateDirectory(folder);

        var baseName = GetUniqueBaseName(folder, $"Screen_{display.Index}_{DateTime.Now:yyyyMMdd_HHmmss}");
        var mkvOutput = Path.Combine(folder, $"{baseName}.mkv");
        var mp4Output = Path.Combine(folder, $"{baseName}.mp4");
        var wavOutput = audioProcessId != 0 ? Path.Combine(folder, $"{baseName}.wav") : null;

        var encoderArgs = BuildEncoderArgs(encoder, settings.Quality);

        // Prefer ddagrab (DXGI Desktop Duplication) to eliminate GDI cursor flicker and hit smooth 60 fps.
        var useDdagrab = await SupportsDdagrabAsync(ffmpeg);
        var ddaOutputIdx = useDdagrab ? DxgiOutputHelper.FindOutputIndex(display.DeviceName) : null;
        string args;

        if (ddaOutputIdx.HasValue)
        {
            ActiveCaptureBackend = "ddagrab";
            var drawMouseBool = settings.ShowCursor ? "1" : "0";
            var ddaFilter = encoder == "h264_nvenc"
                ? $"ddagrab=output_idx={ddaOutputIdx.Value}:framerate={fps}:draw_mouse={drawMouseBool}"
                : $"ddagrab=output_idx={ddaOutputIdx.Value}:framerate={fps}:draw_mouse={drawMouseBool},hwdownload,format=bgra,scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p";

            // For NVENC direct D3D11 input, omit -pix_fmt yuv420p (NVENC outputs yuv420p automatically).
            var ddaEncoderArgs = encoder == "h264_nvenc"
                ? encoderArgs.Replace(" -pix_fmt yuv420p", string.Empty)
                : encoderArgs;

            args = $"-hide_banner -y -filter_complex \"{ddaFilter}\" -an {ddaEncoderArgs} \"{mkvOutput}\"";
        }
        else
        {
            ActiveCaptureBackend = "gdigrab";
            var videoFilter = (display.Width % 2 != 0 || display.Height % 2 != 0)
                ? "-vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" "
                : string.Empty;
            var drawMouse = settings.ShowCursor ? 1 : 0;
            args = $"-hide_banner -y -f gdigrab -framerate {fps} -offset_x {display.X} -offset_y {display.Y} " +
                   $"-video_size {display.Width}x{display.Height} -draw_mouse {drawMouse} -i desktop " +
                   $"-an {videoFilter}{encoderArgs} \"{mkvOutput}\"";
        }

        var psi = new ProcessStartInfo(ffmpeg, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };

        var errorLines = new Queue<string>();
        var errorLock = new object();
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var videoStartUtc = DateTime.UtcNow;
        var session = new RecordingSession(process, mkvOutput, mp4Output, ffmpeg, wavOutput, null, 0, videoStartUtc);

        process.Exited += (_, _) =>
        {
            bool wasStopping;
            RecordingSession? exitedSession = null;
            lock (_lock)
            {
                wasStopping = _stoppingIndices.Remove(display.Index);
                if (_sessions.TryGetValue(display.Index, out var current) && ReferenceEquals(current.Process, process))
                {
                    exitedSession = current;
                    _sessions.Remove(display.Index);
                }
            }

            if (wasStopping) return;

            string err;
            lock (errorLock)
                err = string.Join(" | ", errorLines);
            var exitCode = SafeGetExitCode(process);

            // Even if FFmpeg exited unexpectedly, stop audio and try to remux MKV (+ WAV) into MP4.
            _ = Task.Run(async () =>
            {
                string? savedPath = null;
                string? remuxNote = null;
                try
                {
                    string? audioWarn = null;
                    double audioDelayMs = 0;
                    if (exitedSession?.AudioCapture != null)
                    {
                        audioDelayMs = await GetAudioDelayMsAsync(exitedSession.VideoStartTimestamp, exitedSession.AudioCapture);
                        audioWarn = await exitedSession.AudioCapture.StopAsync();
                    }

                    if (exitedSession != null && File.Exists(exitedSession.MkvPath))
                    {
                        var hasAudio = exitedSession.WavPath != null &&
                                       File.Exists(exitedSession.WavPath) &&
                                       new FileInfo(exitedSession.WavPath).Length > 44;
                        var duration = DateTime.UtcNow - exitedSession.StartUtc;
                        var remuxErr = await RemuxToMp4Async(
                            exitedSession.FfmpegPath,
                            exitedSession.MkvPath,
                            hasAudio ? exitedSession.WavPath : null,
                            exitedSession.Mp4Path,
                            audioDelayMs,
                            duration);

                        if (remuxErr == null)
                        {
                            TryDeleteFile(exitedSession.MkvPath);
                            if (exitedSession.WavPath != null)
                                TryDeleteFile(exitedSession.WavPath);
                            savedPath = exitedSession.Mp4Path;
                            remuxNote = audioWarn != null
                                ? $"Đã cứu video sang .mp4 (cảnh báo tiếng: {audioWarn})"
                                : "Đã tự cứu video sang .mp4";
                        }
                        else
                        {
                            savedPath = exitedSession.MkvPath;
                            remuxNote = $"Đã giữ file gốc .mkv/.wav (remux lỗi: {remuxErr})";
                        }
                    }
                }
                catch (Exception ex)
                {
                    remuxNote = $"Không thể tự ghép sau khi FFmpeg dừng: {ex.Message}";
                }

                var combined = string.IsNullOrWhiteSpace(remuxNote) ? err : $"{remuxNote} | {err}";
                RecordingExitedUnexpectedly?.Invoke(display.Index, exitCode, combined, savedPath);
            });
        };

        long videoStartTimestamp;
        try
        {
            process.Start();
            videoStartTimestamp = Stopwatch.GetTimestamp();
            session = session with { VideoStartTimestamp = videoStartTimestamp };
        }
        catch (Win32Exception ex)
        {
            process.Dispose();
            throw new InvalidOperationException(
                $"Không tìm thấy hoặc không thể chạy FFmpeg ({ffmpeg}). Hãy đặt ffmpeg.exe cạnh ứng dụng hoặc thêm vào PATH. Chi tiết: {ex.Message}", ex);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardError.ReadLineAsync() is { } line)
                {
                    Debug.WriteLine($"FFmpeg[{display.Index}]: {line}");
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    lock (errorLock)
                    {
                        errorLines.Enqueue(line.Trim());
                        if (errorLines.Count > 8) errorLines.Dequeue();
                    }
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        });

        lock (_lock)
        {
            _stoppingIndices.Remove(display.Index);
            _sessions[display.Index] = session;
        }

        await Task.Delay(700);
        if (process.HasExited)
        {
            lock (_lock)
                _sessions.Remove(display.Index);

            string detail;
            lock (errorLock)
                detail = errorLines.Count > 0 ? string.Join(" | ", errorLines.TakeLast(3)) : "Không rõ nguyên nhân.";

            process.Dispose();
            throw new InvalidOperationException($"FFmpeg không khởi động được ({encoder}). {detail}");
        }

        if (audioProcessId != 0 && wavOutput != null)
        {
            var audioHandle = _audioService.StartCapture(audioProcessId, wavOutput);
            lock (_lock)
            {
                if (_sessions.TryGetValue(display.Index, out var current) && ReferenceEquals(current.Process, process))
                    _sessions[display.Index] = current with { AudioCapture = audioHandle };
                else
                    _ = audioHandle.StopAsync();
            }
        }

        return mkvOutput;
    }

    public async Task<StopResult> StopAsync(int index)
    {
        RecordingSession? session;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(index, out session))
                return new StopResult(false, string.Empty, null);
            _stoppingIndices.Add(index);
            _sessions.Remove(index);
        }

        var forcedKill = false;
        string? audioWarning = null;
        double audioDelayMs = 0;
        var recordedDuration = DateTime.UtcNow - session.StartUtc;
        try
        {
            if (session.AudioCapture != null)
                audioDelayMs = await GetAudioDelayMsAsync(session.VideoStartTimestamp, session.AudioCapture);

            // Stop audio capture and FFmpeg in parallel so audio/video end at the same timestamp.
            var audioStopTask = session.AudioCapture != null
                ? session.AudioCapture.StopAsync()
                : Task.FromResult<string?>(null);

            if (!session.Process.HasExited)
            {
                try
                {
                    await session.Process.StandardInput.WriteLineAsync("q");
                    await session.Process.StandardInput.FlushAsync();
                }
                catch (IOException) { }
                catch (InvalidOperationException) { }

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                try
                {
                    await session.Process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    forcedKill = true;
                    try { session.Process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    using var killWait = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try { await session.Process.WaitForExitAsync(killWait.Token); } catch (OperationCanceledException) { }
                }
            }

            audioWarning = await audioStopTask;
        }
        finally
        {
            lock (_lock)
                _stoppingIndices.Remove(index);
            session.Process.Dispose();
        }

        if (forcedKill)
        {
            var keptFiles = session.WavPath != null && File.Exists(session.WavPath)
                ? "giữ lại .mkv và .wav"
                : "giữ lại bản .mkv";
            return new StopResult(
                true,
                session.MkvPath,
                $"FFmpeg bị treo và đã buộc dừng. File có thể bị hỏng hoặc thiếu đoạn cuối ({keptFiles}).");
        }

        if (!File.Exists(session.MkvPath))
        {
            return new StopResult(false, session.MkvPath, "Không tìm thấy file tạm .mkv sau khi dừng quay.");
        }

        var hasAudio = session.WavPath != null &&
                       File.Exists(session.WavPath) &&
                       new FileInfo(session.WavPath).Length > 44;

        var remuxError = await RemuxToMp4Async(
            session.FfmpegPath,
            session.MkvPath,
            hasAudio ? session.WavPath : null,
            session.Mp4Path,
            audioDelayMs,
            recordedDuration);

        if (remuxError != null)
        {
            var kept = hasAudio ? "giữ file gốc .mkv và .wav" : "giữ file gốc .mkv";
            return new StopResult(
                false,
                session.MkvPath,
                $"Không thể remux sang MP4, đã {kept}. {remuxError}");
        }

        TryDeleteFile(session.MkvPath);
        if (session.WavPath != null)
            TryDeleteFile(session.WavPath);

        if (!string.IsNullOrWhiteSpace(audioWarning))
        {
            return new StopResult(false, session.Mp4Path, $"Video đã lưu nhưng có lỗi thu tiếng: {audioWarning}");
        }

        return new StopResult(false, session.Mp4Path, null);
    }

    private async Task<string> DetectEncoderAsync(string ffmpeg)
    {
        if (_cachedEncoder != null && string.Equals(_cachedFfmpegPath, ffmpeg, StringComparison.OrdinalIgnoreCase))
            return _cachedEncoder;

        await _encoderProbeLock.WaitAsync();
        try
        {
            if (_cachedEncoder != null && string.Equals(_cachedFfmpegPath, ffmpeg, StringComparison.OrdinalIgnoreCase))
                return _cachedEncoder;

            var nvencResult = await ProbeEncoderAsync(ffmpeg, "h264_nvenc", "-preset p5 -pix_fmt yuv420p");
            if (nvencResult.Success)
            {
                _cachedFfmpegPath = ffmpeg;
                _cachedEncoder = "h264_nvenc";
                return _cachedEncoder;
            }

            Debug.WriteLine($"NVENC probe failed, falling back to libx264: {nvencResult.Error}");

            var x264Result = await ProbeEncoderAsync(ffmpeg, "libx264", "-preset veryfast -pix_fmt yuv420p");
            if (x264Result.Success)
            {
                _cachedFfmpegPath = ffmpeg;
                _cachedEncoder = "libx264";
                return _cachedEncoder;
            }

            throw new InvalidOperationException(
                $"Không có encoder H.264 khả dụng (NVENC lỗi: {nvencResult.Error}; libx264 lỗi: {x264Result.Error}).");
        }
        finally
        {
            _encoderProbeLock.Release();
        }
    }

    private static async Task<(bool Success, string Error)> ProbeEncoderAsync(string ffmpeg, string encoder, string extraArgs)
    {
        try
        {
            var args = $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=256x256:r=30:d=0.2 -frames:v 5 -c:v {encoder} {extraArgs} -f null -";
            var psi = new ProcessStartInfo(ffmpeg, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                return (false, "Không khởi chạy được tiến trình FFmpeg.");

            var stderrTask = proc.StandardError.ReadToEndAsync();
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await proc.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return (false, $"Hết thời gian thử {encoder}.");
            }

            var stderr = (await stderrTask).Trim();
            _ = await stdoutTask;

            return proc.ExitCode == 0
                ? (true, string.Empty)
                : (false, string.IsNullOrWhiteSpace(stderr) ? $"Mã thoát {proc.ExitCode}" : stderr.Replace('\r', ' ').Replace('\n', ' '));
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"Không tìm thấy FFmpeg ({ffmpeg}). Hãy đặt ffmpeg.exe cạnh ứng dụng hoặc thêm vào PATH.", ex);
        }
    }

    private static async Task<double> GetAudioDelayMsAsync(long videoStartTimestamp, AudioCaptureHandle audioHandle)
    {
        if (videoStartTimestamp <= 0) return 0;
        try
        {
            var audioStart = await audioHandle.StartedTimestampTask.WaitAsync(TimeSpan.FromSeconds(1));
            var delayMs = (audioStart - videoStartTimestamp) * 1000.0 / Stopwatch.Frequency;
            Debug.WriteLine($"AV sync offset measured: {delayMs:F1} ms");
            return delayMs;
        }
        catch
        {
            return 0;
        }
    }

    private static async Task<string?> RemuxToMp4Async(
        string ffmpeg,
        string mkvPath,
        string? wavPath,
        string mp4Path,
        double audioDelayMs,
        TimeSpan recordedDuration)
    {
        try
        {
            string args;
            if (wavPath != null)
            {
                var delayMsInt = (int)Math.Round(audioDelayMs);
                var audioFilter = delayMsInt > 0
                    ? $"-af \"adelay={delayMsInt}:all=1\" "
                    : string.Empty;
                var inputOffset = delayMsInt < 0
                    ? $"-itsoffset {delayMsInt / 1000.0:F3} "
                    : string.Empty;

                args = $"-hide_banner -loglevel error -y -i \"{mkvPath}\" {inputOffset}-i \"{wavPath}\" " +
                       $"-map 0:v:0 -map 1:a:0 -c:v copy {audioFilter}-c:a aac -b:a 192k -movflags +faststart \"{mp4Path}\"";
            }
            else
            {
                args = $"-hide_banner -loglevel error -y -i \"{mkvPath}\" -c copy -movflags +faststart \"{mp4Path}\"";
            }

            var psi = new ProcessStartInfo(ffmpeg, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                return "Không khởi chạy được tiến trình remux.";

            // Scale timeout with recorded video duration (min 60s; ~30 min video gets ~8 min timeout).
            var timeoutSeconds = Math.Max(60, (int)Math.Ceiling(recordedDuration.TotalSeconds * 0.25) + 45);
            var stderrTask = proc.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await proc.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                TryDeleteFile(mp4Path);
                return $"Quá thời gian remux sang MP4 ({timeoutSeconds}s).";
            }

            var stderr = (await stderrTask).Trim();
            if (proc.ExitCode != 0 || !File.Exists(mp4Path) || new FileInfo(mp4Path).Length == 0)
            {
                TryDeleteFile(mp4Path);
                return string.IsNullOrWhiteSpace(stderr) ? $"Mã thoát {proc.ExitCode}" : stderr.Replace('\r', ' ').Replace('\n', ' ');
            }

            return null;
        }
        catch (Exception ex)
        {
            TryDeleteFile(mp4Path);
            return ex.Message;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string BuildEncoderArgs(string encoder, VideoQuality quality)
    {
        if (encoder == "h264_nvenc")
        {
            return quality switch
            {
                VideoQuality.Low => "-c:v h264_nvenc -preset p4 -rc vbr -cq 28 -pix_fmt yuv420p",
                VideoQuality.High => "-c:v h264_nvenc -preset p6 -rc vbr -cq 17 -pix_fmt yuv420p",
                _ => "-c:v h264_nvenc -preset p5 -rc vbr -cq 21 -pix_fmt yuv420p"
            };
        }

        return quality switch
        {
            VideoQuality.Low => "-c:v libx264 -preset veryfast -crf 28 -pix_fmt yuv420p",
            VideoQuality.High => "-c:v libx264 -preset faster -crf 17 -pix_fmt yuv420p",
            _ => "-c:v libx264 -preset veryfast -crf 21 -pix_fmt yuv420p"
        };
    }

    private static string GetUniqueBaseName(string folder, string baseName)
    {
        var candidate = baseName;
        var suffix = 1;
        while (File.Exists(Path.Combine(folder, $"{candidate}.mkv")) ||
               File.Exists(Path.Combine(folder, $"{candidate}.mp4")))
        {
            candidate = $"{baseName}_{suffix++}";
        }
        return candidate;
    }

    private async Task<bool> SupportsDdagrabAsync(string ffmpeg)
    {
        if (_cachedSupportsDdagrab.HasValue && string.Equals(_cachedFfmpegPath, ffmpeg, StringComparison.OrdinalIgnoreCase))
            return _cachedSupportsDdagrab.Value;

        try
        {
            var psi = new ProcessStartInfo(ffmpeg, "-hide_banner -h filter=ddagrab")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            var stdout = await proc.StandardOutput.ReadToEndAsync();
            await proc.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await proc.WaitForExitAsync(timeout.Token);

            var supported = proc.ExitCode == 0 && stdout.Contains("ddagrab AVOptions", StringComparison.OrdinalIgnoreCase);
            _cachedSupportsDdagrab = supported;
            return supported;
        }
        catch
        {
            _cachedSupportsDdagrab = false;
            return false;
        }
    }

    private static string ResolveFfmpeg()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(local)) return local;
        return "ffmpeg"; // resolved through PATH
    }

    private static int SafeGetExitCode(Process process)
    {
        try { return process.ExitCode; }
        catch { return -1; }
    }
}
