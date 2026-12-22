#ifndef MyAppVersion
  #define MyAppVersion "1.2.0"
#endif
#ifndef MyAppBuild
  #define MyAppBuild "1"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif
#ifndef FfmpegDir
  #define FfmpegDir "ffmpeg"
#endif

[Setup]
AppId={{8F9E5A34-4D1B-49A2-91B8-5A3D17C2E401}
AppName=Multi Screen Recorder
AppVersion={#MyAppVersion}
AppVerName=Multi Screen Recorder v{#MyAppVersion} (build {#MyAppBuild})
DefaultDirName={localappdata}\Programs\MultiScreenRecorder
DefaultGroupName=Multi Screen Recorder
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=output
OutputBaseFilename=MultiScreenRecorder-Setup-v{#MyAppVersion}-b{#MyAppBuild}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=yes
UninstallDisplayIcon={app}\MultiScreenRecorder.exe

[Tasks]
Name: "desktopicon"; Description: "Tạo lối tắt trên Desktop"; GroupDescription: "Tùy chọn thêm:"

[Files]
Source: "{#PublishDir}\MultiScreenRecorder.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#FfmpegDir}\ffmpeg.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#FfmpegDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#FfmpegDir}\README.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Multi Screen Recorder"; Filename: "{app}\MultiScreenRecorder.exe"
Name: "{autodesktop}\Multi Screen Recorder"; Filename: "{app}\MultiScreenRecorder.exe"; Tasks: desktopicon

[Run]
; Auto-launch silently when updated via /SILENT, or optionally after normal install
Filename: "{app}\MultiScreenRecorder.exe"; Description: "Mở Multi Screen Recorder"; Flags: nowait postinstall skipifsilent
Filename: "{app}\MultiScreenRecorder.exe"; Flags: nowait; Check: WizardSilent
