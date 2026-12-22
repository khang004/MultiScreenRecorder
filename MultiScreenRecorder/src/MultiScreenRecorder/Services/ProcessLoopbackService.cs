using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using MultiScreenRecorder.Models;

namespace MultiScreenRecorder.Services;

public sealed class AudioCaptureHandle : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts;
    private readonly Task<string?> _task;
    private readonly TaskCompletionSource<long> _startedTcs;
    private bool _stopped;

    public string WavPath { get; }
    public Task<long> StartedTimestampTask => _startedTcs.Task;

    internal AudioCaptureHandle(string wavPath, CancellationTokenSource cts, Task<string?> task, TaskCompletionSource<long> startedTcs)
    {
        WavPath = wavPath;
        _cts = cts;
        _task = task;
        _startedTcs = startedTcs;
    }

    public async Task<string?> StopAsync()
    {
        if (_stopped) return await _task;
        _stopped = true;
        try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        try
        {
            return await _task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            return "Hết thời gian chờ dừng thu âm thanh.";
        }
        finally
        {
            _cts.Dispose();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}

public sealed class ProcessLoopbackService
{
    private const string VirtualAudioDeviceProcessLoopback = "VAD\\Process_Loopback";
    private const int AudioClientActivationTypeProcessLoopback = 1;
    private const int ProcessLoopbackModeIncludeTargetProcessTree = 0;
    private const uint AudioClientStreamFlagsLoopback = 0x00020000;
    private const uint AudioClientStreamFlagsAutoConvertPcm = 0x80000000;
    private const uint AudioClientStreamFlagsSrcDefaultQuality = 0x08000000;
    private const int AudclntBufferFlagsSilent = 0x2;
    private const int AudclntEDeviceInvalidated = unchecked((int)0x88890004);
    private const int AudclntEServiceNotRunning = unchecked((int)0x88890010);

    private const int SampleRate = 48000;
    private const short Channels = 2;
    private const short BitsPerSample = 16;
    private const short BlockAlign = Channels * (BitsPerSample / 8);
    private const int ByteRate = SampleRate * BlockAlign;

    public IReadOnlyList<AudioSourceOption> GetAudioSources()
    {
        var result = new List<AudioSourceOption> { AudioSourceOption.None };
        var seenPids = new HashSet<uint> { 0, (uint)Environment.ProcessId };

        var sessionItems = new List<AudioSourceOption>();
        try
        {
            foreach (var (pid, active) in EnumerateAudioSessions())
            {
                if (!seenPids.Add(pid)) continue;
                var label = BuildProcessLabel((int)pid, active ? "🔊 " : "🔈 ");
                if (label == null) continue;
                sessionItems.Add(new AudioSourceOption
                {
                    ProcessId = pid,
                    DisplayName = label,
                    IsActiveAudioSession = active
                });
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"EnumerateAudioSessions failed: {ex.Message}");
        }

        // Only show actual CoreAudio render sessions so the dropdown stays clean and focused.
        result.AddRange(sessionItems
            .OrderByDescending(x => x.IsActiveAudioSession)
            .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase));

        return result;
    }

    public AudioCaptureHandle StartCapture(uint targetPid, string wavPath)
    {
        var cts = new CancellationTokenSource();
        var startedTcs = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = Task.Run(() => RecordLoop(targetPid, wavPath, cts.Token, startedTcs));
        return new AudioCaptureHandle(wavPath, cts, task, startedTcs);
    }

    private static string? BuildProcessLabel(int pid, string prefix)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var title = p.MainWindowTitle;
            if (!string.IsNullOrWhiteSpace(title))
            {
                if (title.Length > 34) title = title[..31] + "...";
                return $"{prefix}{p.ProcessName} — {title} (PID {pid})";
            }
            return $"{prefix}{p.ProcessName} (PID {pid})";
        }
        catch
        {
            return null;
        }
    }

    private static List<(uint Pid, bool Active)> EnumerateAudioSessions()
    {
        var byPid = new Dictionary<uint, bool>();
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

        // Scan ALL active render endpoints (speakers, headphones, HDMI, Bluetooth), not just default.
        if (enumerator.EnumAudioEndpoints(0 /* eRender */, 1 /* DEVICE_STATE_ACTIVE */, out var collection) != 0)
            return new List<(uint, bool)>();

        collection.GetCount(out uint deviceCount);
        Guid iid = typeof(IAudioSessionManager2).GUID;

        for (uint d = 0; d < deviceCount; d++)
        {
            if (collection.Item(d, out var device) != 0 || device == null)
                continue;

            try
            {
                if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var mgrObj) != 0)
                    continue;

                var mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out var sessEnum) != 0)
                    continue;

                sessEnum.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (sessEnum.GetSession(i, out var ctrlObj) != 0 || ctrlObj == null)
                        continue;
                    var ctrl = (IAudioSessionControl2)ctrlObj;
                    ctrl.GetState(out int state);
                    ctrl.GetProcessId(out uint pid);
                    if (pid == 0 || state == 2 /* Expired */) continue;

                    var isActive = state == 1 /* Active */;
                    if (!byPid.TryGetValue(pid, out var existing) || (isActive && !existing))
                        byPid[pid] = isActive;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Enumerate device[{d}] sessions failed: {ex.Message}");
            }
        }

        return byPid.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    private static string? RecordLoop(uint targetPid, string outputPath, CancellationToken token, TaskCompletionSource<long> startedTcs)
    {
        long totalDataBytes = 0;
        long realAudioBytes = 0;
        bool everActivated = false;
        long lastHeaderFlushMs = 0;
        byte[] buffer = new byte[ByteRate];
        byte[] silence = new byte[SampleRate / 100 * BlockAlign]; // 10ms chunk

        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            WriteWavHeader(fs, 0);

            var startTimestamp = Stopwatch.GetTimestamp();
            startedTcs.TrySetResult(startTimestamp);
            var sw = Stopwatch.StartNew();

            string? lastError = null;
            bool targetExited = false;

            while (!token.IsCancellationRequested)
            {
                if (!targetExited && !IsProcessAlive((int)targetPid))
                    targetExited = true;

                if (targetExited)
                {
                    // Target emulator/app closed mid-recording: pad silence so video & audio stay synced.
                    PadSilenceToWallClock(fs, sw, ref totalDataBytes, silence);
                    FlushWavHeaderIfDue(fs, sw, totalDataBytes, ref lastHeaderFlushMs);
                    Thread.Sleep(20);
                    continue;
                }

                var (audioClient, captureClient, initErr) = ActivateProcessLoopback(targetPid);
                if (audioClient == null || captureClient == null)
                {
                    lastError = initErr;
                    PadSilenceToWallClock(fs, sw, ref totalDataBytes, silence);
                    FlushWavHeaderIfDue(fs, sw, totalDataBytes, ref lastHeaderFlushMs);
                    Thread.Sleep(250);
                    continue;
                }

                try
                {
                    int hr = audioClient.Start();
                    if (hr != 0)
                    {
                        lastError = $"IAudioClient.Start HR=0x{hr:X8}";
                        PadSilenceToWallClock(fs, sw, ref totalDataBytes, silence);
                        FlushWavHeaderIfDue(fs, sw, totalDataBytes, ref lastHeaderFlushMs);
                        Thread.Sleep(250);
                        continue;
                    }

                    everActivated = true;
                    lastError = null;
                    while (!token.IsCancellationRequested)
                    {
                        hr = captureClient.GetNextPacketSize(out uint packetLength);
                        if (hr == AudclntEDeviceInvalidated || hr == AudclntEServiceNotRunning)
                        {
                            // Bluetooth speaker connected/disconnected or default endpoint changed -> reconnect.
                            Debug.WriteLine($"Audio endpoint invalidated (0x{hr:X8}), reconnecting...");
                            break;
                        }
                        if (hr != 0)
                        {
                            lastError = $"GetNextPacketSize HR=0x{hr:X8}";
                            break;
                        }

                        if (packetLength == 0)
                        {
                            if (!IsProcessAlive((int)targetPid))
                            {
                                targetExited = true;
                                break;
                            }
                            PadSilenceToWallClock(fs, sw, ref totalDataBytes, silence);
                            FlushWavHeaderIfDue(fs, sw, totalDataBytes, ref lastHeaderFlushMs);
                            Thread.Sleep(5);
                            continue;
                        }

                        while (packetLength != 0 && !token.IsCancellationRequested)
                        {
                            hr = captureClient.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint bufFlags, out _, out _);
                            if (hr == AudclntEDeviceInvalidated || hr == AudclntEServiceNotRunning)
                            {
                                packetLength = 0;
                                break;
                            }
                            if (hr != 0)
                            {
                                lastError = $"GetBuffer HR=0x{hr:X8}";
                                packetLength = 0;
                                break;
                            }

                            int byteCount = (int)numFrames * BlockAlign;
                            if (byteCount > buffer.Length)
                                buffer = new byte[byteCount];

                            if ((bufFlags & AudclntBufferFlagsSilent) != 0)
                                Array.Clear(buffer, 0, byteCount);
                            else
                                Marshal.Copy(dataPtr, buffer, 0, byteCount);

                            fs.Write(buffer, 0, byteCount);
                            totalDataBytes += byteCount;
                            realAudioBytes += byteCount;

                            captureClient.ReleaseBuffer(numFrames);
                            hr = captureClient.GetNextPacketSize(out packetLength);
                            if (hr != 0)
                            {
                                if (hr != AudclntEDeviceInvalidated && hr != AudclntEServiceNotRunning)
                                    lastError = $"GetNextPacketSize HR=0x{hr:X8}";
                                break;
                            }
                        }

                        FlushWavHeaderIfDue(fs, sw, totalDataBytes, ref lastHeaderFlushMs);

                        if (hr == AudclntEDeviceInvalidated || hr == AudclntEServiceNotRunning || hr != 0)
                            break;
                    }

                    try { audioClient.Stop(); } catch { }
                }
                finally
                {
                    Marshal.ReleaseComObject(captureClient);
                    Marshal.ReleaseComObject(audioClient);
                }

                // Brief wait before attempting Bluetooth/device reconnect
                if (!token.IsCancellationRequested && !targetExited)
                {
                    PadSilenceToWallClock(fs, sw, ref totalDataBytes, silence);
                    FlushWavHeaderIfDue(fs, sw, totalDataBytes, ref lastHeaderFlushMs);
                    Thread.Sleep(150);
                }
            }

            // Final silence alignment up to exact stop wall clock
            PadSilenceToWallClock(fs, sw, ref totalDataBytes, silence, thresholdBytes: BlockAlign);

            fs.Position = 0;
            WriteWavHeader(fs, (uint)Math.Min(totalDataBytes, uint.MaxValue));
            fs.Flush();

            // Report real failure even though silence was padded to keep the timeline intact.
            if (!everActivated)
                return lastError ?? "Không khởi tạo được thu âm theo tiến trình.";
            if (realAudioBytes == 0 && lastError != null)
                return lastError;

            return null;
        }
        catch (Exception ex)
        {
            startedTcs.TrySetResult(Stopwatch.GetTimestamp());
            return ex.Message;
        }
    }

    private static void FlushWavHeaderIfDue(Stream fs, Stopwatch sw, long totalDataBytes, ref long lastFlushMs)
    {
        var now = sw.ElapsedMilliseconds;
        if (now - lastFlushMs < 5000) return;
        lastFlushMs = now;

        var savedPos = fs.Position;
        fs.Position = 0;
        WriteWavHeader(fs, (uint)Math.Min(totalDataBytes, uint.MaxValue));
        fs.Position = savedPos;
        fs.Flush();
    }

    private static (IAudioClient?, IAudioCaptureClient?, string?) ActivateProcessLoopback(uint targetPid)
    {
        IntPtr paramsPtr = IntPtr.Zero;
        IntPtr variantPtr = IntPtr.Zero;
        IntPtr waveFmtPtr = IntPtr.Zero;
        IAudioClient? audioClient = null;
        try
        {
            var activationParams = new AUDIOCLIENT_ACTIVATION_PARAMS
            {
                ActivationType = AudioClientActivationTypeProcessLoopback,
                ProcessLoopbackParams = new AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
                {
                    TargetProcessId = targetPid,
                    ProcessLoopbackMode = ProcessLoopbackModeIncludeTargetProcessTree
                }
            };

            int paramsSize = Marshal.SizeOf<AUDIOCLIENT_ACTIVATION_PARAMS>();
            paramsPtr = Marshal.AllocCoTaskMem(paramsSize);
            Marshal.StructureToPtr(activationParams, paramsPtr, false);

            var propVariant = new PROPVARIANT_BLOB
            {
                vt = 65 /* VT_BLOB */,
                cbSize = (uint)paramsSize,
                pBlobData = paramsPtr
            };
            variantPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<PROPVARIANT_BLOB>());
            Marshal.StructureToPtr(propVariant, variantPtr, false);

            var handler = new ActivateAudioInterfaceCompletionHandler();
            Guid iidAudioClient = typeof(IAudioClient).GUID;

            int hr = NativeMethods.ActivateAudioInterfaceAsync(
                VirtualAudioDeviceProcessLoopback,
                ref iidAudioClient,
                variantPtr,
                handler,
                out _);

            if (hr != 0)
                return (null, null, $"ActivateAudioInterfaceAsync HR=0x{hr:X8}");

            if (!handler.Wait(TimeSpan.FromSeconds(5)))
                return (null, null, "Hết thời gian kích hoạt thu âm theo tiến trình.");

            if (handler.ResultHr != 0 || handler.AudioInterface == null)
                return (null, null, $"Kích hoạt thu âm lỗi HR=0x{handler.ResultHr:X8}");

            audioClient = (IAudioClient)handler.AudioInterface;

            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1 /* WAVE_FORMAT_PCM */,
                nChannels = Channels,
                nSamplesPerSec = SampleRate,
                nAvgBytesPerSec = ByteRate,
                nBlockAlign = BlockAlign,
                wBitsPerSample = BitsPerSample,
                cbSize = 0
            };
            waveFmtPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WAVEFORMATEX>());
            Marshal.StructureToPtr(fmt, waveFmtPtr, false);

            uint flags = AudioClientStreamFlagsLoopback | AudioClientStreamFlagsAutoConvertPcm | AudioClientStreamFlagsSrcDefaultQuality;
            hr = audioClient.Initialize(0 /* AUDCLNT_SHAREMODE_SHARED */, flags, 10_000_000 /* 1s */, 0, waveFmtPtr, IntPtr.Zero);
            if (hr != 0)
            {
                Marshal.ReleaseComObject(audioClient);
                return (null, null, $"IAudioClient.Initialize HR=0x{hr:X8}");
            }

            Guid iidCapture = typeof(IAudioCaptureClient).GUID;
            hr = audioClient.GetService(ref iidCapture, out var capObj);
            if (hr != 0)
            {
                Marshal.ReleaseComObject(audioClient);
                return (null, null, $"IAudioClient.GetService HR=0x{hr:X8}");
            }

            return (audioClient, (IAudioCaptureClient)capObj, null);
        }
        catch (Exception ex)
        {
            if (audioClient != null) Marshal.ReleaseComObject(audioClient);
            return (null, null, ex.Message);
        }
        finally
        {
            if (waveFmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(waveFmtPtr);
            if (variantPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(variantPtr);
            if (paramsPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(paramsPtr);
        }
    }

    private static void PadSilenceToWallClock(Stream fs, Stopwatch sw, ref long totalDataBytes, byte[] silenceChunk, long thresholdBytes = ByteRate / 20)
    {
        long expectedBytes = (long)(sw.Elapsed.TotalSeconds * ByteRate);
        expectedBytes -= expectedBytes % BlockAlign;
        long behind = expectedBytes - totalDataBytes;
        if (behind < thresholdBytes) return;

        while (behind > 0)
        {
            int toWrite = (int)Math.Min(silenceChunk.Length, behind);
            toWrite -= toWrite % BlockAlign;
            if (toWrite <= 0) break;
            fs.Write(silenceChunk, 0, toWrite);
            totalDataBytes += toWrite;
            behind -= toWrite;
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteWavHeader(Stream s, uint dataBytes)
    {
        using var bw = new BinaryWriter(s, Encoding.ASCII, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write(Channels);
        bw.Write(SampleRate);
        bw.Write(ByteRate);
        bw.Write(BlockAlign);
        bw.Write(BitsPerSample);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
    {
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIOCLIENT_ACTIVATION_PARAMS
    {
        public int ActivationType;
        public AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS ProcessLoopbackParams;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT_BLOB
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public uint cbSize;
        public IntPtr pBlobData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public short wFormatTag;
        public short nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public short nBlockAlign;
        public short wBitsPerSample;
        public short cbSize;
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object? activatedInterface);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
    private interface IAgileObject { }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class ActivateAudioInterfaceCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly ManualResetEventSlim _done = new(false);
        public int ResultHr { get; private set; }
        public object? AudioInterface { get; private set; }

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            ResultHr = activateOperation.GetActivateResult(out int hr, out var iface);
            if (ResultHr == 0)
            {
                ResultHr = hr;
                AudioInterface = iface;
            }
            _done.Set();
            return 0;
        }

        public bool Wait(TimeSpan timeout) => _done.Wait(timeout);
    }

    private static class NativeMethods
    {
        [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
        public static extern int ActivateAudioInterfaceAsync(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
            ref Guid riid,
            IntPtr activationParams,
            IActivateAudioInterfaceCompletionHandler completionHandler,
            out IActivateAudioInterfaceAsyncOperation activationOperation);
    }

    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), ComImport]
    private class MMDeviceEnumeratorComObject { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr SessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr AudioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
    }

    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int SessionCount);
        [PreserveSig] int GetSession(int SessionCount, [MarshalAs(UnmanagedType.IUnknown)] out object Session);
    }

    [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // Flattened IAudioSessionControl slots so .NET COM vtable offsets match
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName(string Value, Guid EventContext);
        [PreserveSig] int SetIconPath(string Value, Guid EventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(Guid Override, Guid EventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        // IAudioSessionControl2 slots
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetProcessId(out uint pRetVal);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }

    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }
}
