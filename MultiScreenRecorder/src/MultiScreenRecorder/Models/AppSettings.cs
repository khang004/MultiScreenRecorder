using System.IO;

namespace MultiScreenRecorder.Models;

public enum VideoQuality
{
    Low,
    Medium,
    High
}

public enum AppTheme
{
    Dark,
    Light,
    System
}

public sealed class AppSettings
{
    public string OutputFolder { get; set; } = DefaultOutputFolder;
    public int Fps { get; set; } = 60;
    public VideoQuality Quality { get; set; } = VideoQuality.Medium;
    public bool ShowCursor { get; set; } = true;
    public string StopAllHotkey { get; set; } = "F9";
    public AppTheme Theme { get; set; } = AppTheme.Dark;

    public static string DefaultOutputFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "MultiScreenRecorder");
}
