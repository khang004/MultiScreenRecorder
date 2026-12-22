using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MultiScreenRecorder.Models;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace MultiScreenRecorder.Services;

public sealed class ScreenPreviewService : IDisposable
{
    private const int TargetWidth = 480;
    private const int TargetIntervalMs = 200; // 5 FPS preview
    private const int Srccopy = 0x00CC0020;
    private const int StretchHalftone = 4;

    private readonly DisplayInfo _display;
    private readonly Action<BitmapSource?> _onFrame;
    private readonly ManualResetEventSlim _resumeEvent = new(true);
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private bool _disposed;

    public ScreenPreviewService(DisplayInfo display, Action<BitmapSource?> onFrame)
    {
        _display = display;
        _onFrame = onFrame;
    }

    public void Start()
    {
        if (_disposed || _loopTask != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loopTask = Task.Run(() => CaptureLoop(token), token);
    }

    public void SetPaused(bool paused)
    {
        if (_disposed) return;
        if (paused) _resumeEvent.Reset();
        else _resumeEvent.Set();
    }

    public void Stop()
    {
        if (_cts == null) return;
        _resumeEvent.Set();
        try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        try { _loopTask?.Wait(TimeSpan.FromSeconds(1)); } catch { }
        _cts.Dispose();
        _cts = null;
        _loopTask = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _resumeEvent.Dispose();
    }

    private void CaptureLoop(CancellationToken token)
    {
        if (_display.Width <= 0 || _display.Height <= 0)
        {
            _onFrame(null);
            return;
        }

        var scaledWidth = Math.Min(TargetWidth, _display.Width);
        var scaledHeight = Math.Max(1, (int)Math.Round(_display.Height * (scaledWidth / (double)_display.Width)));

        Bitmap? scaledBmp = null;
        Graphics? scaledG = null;
        bool lastHadError = false;

        try
        {
            // Capture directly into the small preview bitmap via StretchBlt (no full-screen intermediate bitmap).
            scaledBmp = new Bitmap(scaledWidth, scaledHeight, DrawingPixelFormat.Format32bppPArgb);
            scaledG = Graphics.FromImage(scaledBmp);
            var dstRect = new Rectangle(0, 0, scaledWidth, scaledHeight);
            var sw = new System.Diagnostics.Stopwatch();

            while (!token.IsCancellationRequested)
            {
                try
                {
                    _resumeEvent.Wait(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                sw.Restart();
                try
                {
                    var desktopDc = GetDC(IntPtr.Zero);
                    if (desktopDc == IntPtr.Zero)
                        throw new InvalidOperationException("Không lấy được desktop DC.");

                    try
                    {
                        var dstDc = scaledG.GetHdc();
                        try
                        {
                            SetStretchBltMode(dstDc, StretchHalftone);
                            if (!StretchBlt(
                                dstDc, 0, 0, scaledWidth, scaledHeight,
                                desktopDc, _display.X, _display.Y, _display.Width, _display.Height,
                                Srccopy))
                            {
                                throw new InvalidOperationException("StretchBlt thất bại.");
                            }
                        }
                        finally
                        {
                            scaledG.ReleaseHdc(dstDc);
                        }
                    }
                    finally
                    {
                        ReleaseDC(IntPtr.Zero, desktopDc);
                    }

                    var data = scaledBmp.LockBits(dstRect, ImageLockMode.ReadOnly, DrawingPixelFormat.Format32bppPArgb);
                    BitmapSource frame;
                    try
                    {
                        frame = BitmapSource.Create(
                            scaledWidth,
                            scaledHeight,
                            96,
                            96,
                            PixelFormats.Pbgra32,
                            null,
                            data.Scan0,
                            data.Stride * scaledHeight,
                            data.Stride);
                        frame.Freeze();
                    }
                    finally
                    {
                        scaledBmp.UnlockBits(data);
                    }

                    lastHadError = false;
                    _onFrame(frame);
                }
                catch
                {
                    if (!lastHadError)
                    {
                        lastHadError = true;
                        _onFrame(null);
                    }
                }

                var elapsed = (int)sw.ElapsedMilliseconds;
                var delay = Math.Max(8, TargetIntervalMs - elapsed);
                if (token.WaitHandle.WaitOne(delay))
                    break;
            }
        }
        finally
        {
            scaledG?.Dispose();
            scaledBmp?.Dispose();
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);
}
