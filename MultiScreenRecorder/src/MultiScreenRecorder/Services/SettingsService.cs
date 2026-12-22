using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MultiScreenRecorder.Models;

namespace MultiScreenRecorder.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string SettingsFilePath { get; }

    public SettingsService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MultiScreenRecorder",
            "settings.json"))
    {
    }

    public SettingsService(string settingsFilePath)
    {
        SettingsFilePath = settingsFilePath;
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Normalize(settings ?? new AppSettings());
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var normalized = Normalize(settings);
        var dir = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = SettingsFilePath + ".tmp";
        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, SettingsFilePath, overwrite: true);
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.OutputFolder))
            settings.OutputFolder = AppSettings.DefaultOutputFolder;

        if (settings.Fps is not (0 or 30 or 60 or 90 or 120))
            settings.Fps = 0; // 0 = Auto detect per display/machine

        if (!Enum.IsDefined(settings.Quality))
            settings.Quality = VideoQuality.Medium;

        if (!IsValidStopHotkey(settings.StopAllHotkey))
            settings.StopAllHotkey = "F9";

        if (!Enum.IsDefined(settings.Theme))
            settings.Theme = AppTheme.Dark;

        return settings;
    }

    private static bool IsValidStopHotkey(string? hotkey)
    {
        if (string.IsNullOrWhiteSpace(hotkey)) return false;
        if (string.Equals(hotkey, "None", StringComparison.OrdinalIgnoreCase)) return true;
        return hotkey.Length is 2 or 3
               && (hotkey[0] is 'F' or 'f')
               && int.TryParse(hotkey[1..], out var fNum)
               && fNum is >= 1 and <= 12;
    }
}
