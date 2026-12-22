using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using MultiScreenRecorder.Models;

namespace MultiScreenRecorder.Services;

public sealed record UpdateCheckResult(bool Success, bool HasUpdate, UpdateManifest? Manifest, string Message);

public sealed class UpdateService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MultiScreenRecorder-Updater/1.0");
        return client;
    }

    public string GetManifestUrl()
    {
        var envOverride = Environment.GetEnvironmentVariable("MSR_UPDATE_MANIFEST_URL");
        if (!string.IsNullOrWhiteSpace(envOverride))
            return envOverride;

        return $"https://github.com/{AppVersionInfo.UpdateRepo}/releases/latest/download/update.json";
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var envOverride = Environment.GetEnvironmentVariable("MSR_UPDATE_MANIFEST_URL");
        if (string.IsNullOrWhiteSpace(envOverride) && !AppVersionInfo.IsRepoConfigured)
        {
            return new UpdateCheckResult(
                false,
                false,
                null,
                $"Đang ở bản {AppVersionInfo.DisplayString} (chưa cấu hình repo GitHub Releases).");
        }

        return await CheckFromUrlAsync(GetManifestUrl(), AppVersionInfo.CurrentVersion, AppVersionInfo.CurrentBuild, ct);
    }

    public async Task<UpdateCheckResult> CheckFromUrlAsync(
        string manifestUrl,
        Version currentVersion,
        int currentBuild,
        CancellationToken ct = default)
    {
        try
        {
            string json;
            if (Uri.TryCreate(manifestUrl, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                json = await File.ReadAllTextAsync(uri.LocalPath, ct);
            }
            else
            {
                json = await Http.GetStringAsync(manifestUrl, ct);
            }

            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.DownloadUrl))
                return new UpdateCheckResult(false, false, null, "File update.json không hợp lệ.");

            var hasUpdate = AppVersionInfo.IsNewer(manifest, currentVersion, currentBuild);
            if (!hasUpdate)
            {
                return new UpdateCheckResult(
                    true,
                    false,
                    manifest,
                    $"Bạn đang dùng bản mới nhất ({currentVersion} · build {currentBuild}).");
            }

            return new UpdateCheckResult(
                true,
                true,
                manifest,
                $"Có bản mới: v{manifest.Version} (build {manifest.Build}).");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, null, $"Không kiểm tra được cập nhật: {ex.Message}");
        }
    }

    public async Task<string> DownloadAndVerifyAsync(UpdateManifest manifest, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(manifest.Sha256))
            throw new InvalidOperationException("Thiếu mã SHA-256 trong update.json.");

        var tempDir = Path.Combine(Path.GetTempPath(), "MultiScreenRecorder-Update");
        Directory.CreateDirectory(tempDir);

        var fileName = Path.GetFileName(new Uri(manifest.DownloadUrl).LocalPath);
        if (string.IsNullOrWhiteSpace(fileName) || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            fileName = $"MultiScreenRecorder-Setup-v{manifest.Version}-b{manifest.Build}.exe";

        var targetPath = Path.Combine(tempDir, fileName);
        var partPath = targetPath + ".part";
        try
        {
            if (Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                File.Copy(uri.LocalPath, partPath, overwrite: true);
            }
            else
            {
                using var response = await Http.GetAsync(manifest.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await stream.CopyToAsync(fs, ct);
            }

            var actualHash = await ComputeSha256Async(partPath, ct);
            if (!string.Equals(actualHash, manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(partPath);
                throw new InvalidOperationException(
                    $"SHA-256 không khớp! Mong đợi: {manifest.Sha256}, thực tế: {actualHash}");
            }

            File.Move(partPath, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static void LaunchInstallerAndExit(string installerPath, Action requestAppClose)
    {
        // Wait ~2s so the current app exits cleanly and releases file locks before Inno Setup installs.
        var script = $"ping 127.0.0.1 -n 3 > nul & start \"\" \"{installerPath}\" /SILENT /NORESTART /SP- /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS";
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c {script}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        requestAppClose();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
