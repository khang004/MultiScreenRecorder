# Multi Screen Recorder — Phase 1

WPF/.NET 8 starter for independent recording of up to three Windows displays.

## Current phase
- Detects connected displays and their native resolution/desktop coordinates.
- Independent Start/Stop sessions for each display.
- Records each display to its own MP4 using FFmpeg `gdigrab`.
- Per-display output folders and timestamped filenames.
- Global hotkeys: Ctrl+Alt+1/2/3 toggles the matching display recording.
- Dark WPF interface.

## Important limitations in Phase 1
- Live preview is represented by display cards and metadata; actual live image preview is planned for Phase 2.
- Audio capture (system loopback + microphone and per-track mixing) is planned for Phase 3. This phase records video only. It does not silently claim to record audio.
- FFmpeg `gdigrab` is a practical first capture backend. Mixed-DPI and negative-coordinate desktop layouts need testing on the target machine. Phase 2 will add a Windows Graphics Capture backend.
- Auto-save means FFmpeg writes directly to the destination MP4 and is asked to finalize cleanly when Stop is pressed. If Windows or the process is forcibly terminated, MP4 may not be recoverable; Phase 3 will add MKV recovery mode.

## Requirements
- Windows 10/11
- .NET 8 SDK
- FFmpeg build with `gdigrab` and `h264_nvenc` (or use `libx264`)
- Visual Studio 2022 with .NET desktop development, or CLI

Download FFmpeg from https://ffmpeg.org/download.html and place `ffmpeg.exe` in the app folder, or select it in Settings.

## Build
```powershell
dotnet restore
dotnet build .\MultiScreenRecorder.sln -c Release
dotnet run --project .\src\MultiScreenRecorder\MultiScreenRecorder.csproj
```

The app looks for `ffmpeg.exe` beside the executable first, then in PATH.

## Capture notes
The first version uses desktop coordinates from Windows display enumeration. Test each display individually before long recordings. Select software encoding if NVENC is unavailable by changing `Encoder` in `Services/RecorderService.cs` from `h264_nvenc` to `libx264`.
