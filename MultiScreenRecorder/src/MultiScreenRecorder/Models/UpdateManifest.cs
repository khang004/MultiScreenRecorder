using System.Reflection;
using System.Text.Json.Serialization;

namespace MultiScreenRecorder.Models;

public sealed class UpdateManifest
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("build")]
    public int Build { get; set; }

    [JsonPropertyName("downloadUrl")]
    public string DownloadUrl { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";
}

public static class AppVersionInfo
{
    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 2, 0);
        }
    }

    public static int CurrentBuild
    {
        get
        {
            var raw = GetMetadata("BuildNumber");
            return int.TryParse(raw, out var b) && b > 0 ? b : 1;
        }
    }

    public static string UpdateRepo => GetMetadata("UpdateRepo") ?? "khang004/MultiScreenRecorder";

    public static bool IsRepoConfigured =>
        !string.IsNullOrWhiteSpace(UpdateRepo) &&
        UpdateRepo.Contains('/') &&
        !UpdateRepo.Contains("YOUR_GITHUB_USER", StringComparison.OrdinalIgnoreCase);

    public static string DisplayString => $"v{CurrentVersion} (build {CurrentBuild})";

    public static bool IsNewer(UpdateManifest manifest, Version currentVersion, int currentBuild)
    {
        if (!System.Version.TryParse(manifest.Version?.Trim().TrimStart('v', 'V'), out var rawRemote))
            return false;

        var remoteVersion = new Version(rawRemote.Major, rawRemote.Minor, Math.Max(0, rawRemote.Build));
        var normalizedCurrent = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));

        var cmp = remoteVersion.CompareTo(normalizedCurrent);
        if (cmp > 0) return true;
        if (cmp == 0 && manifest.Build > currentBuild) return true;
        return false; // Never downgrade
    }

    private static string? GetMetadata(string key) =>
        Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase))
            ?.Value;
}
