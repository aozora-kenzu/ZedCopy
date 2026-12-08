using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using ZedCopy.Models;

namespace ZedCopy.Services;

public static class UpdaterService
{
    public const string GitHubRepo = "aozora-kenzu/ZedCopy-Portable";
    public static string GitHubUrl => $"https://github.com/{GitHubRepo}";

    public static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is not null ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
        }
    }

    public static string AppFolder
    {
        get
        {
            var exe = Environment.ProcessPath;
            return !string.IsNullOrEmpty(exe) ? (Path.GetDirectoryName(exe) ?? ".") : ".";
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ZedCopy", CurrentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static (long Major, long Minor, long Patch) ParseSemver(string version)
    {
        var cleaned = version.Trim().TrimStart('v', 'V');
        var core = cleaned.Split(['-', '+'], 2)[0];
        var parts = core.Split('.');
        long major = parts.Length > 0 && long.TryParse(parts[0], out var m) ? m : 0;
        long minor = parts.Length > 1 && long.TryParse(parts[1], out var n) ? n : 0;
        long patch = parts.Length > 2 && long.TryParse(parts[2], out var p) ? p : 0;
        return (major, minor, patch);
    }

    private static bool IsNewerVersion(string latest, string current)
        => ParseSemver(latest).CompareTo(ParseSemver(current)) > 0;

    public static async Task<UpdateCheckResult> CheckForUpdateAsync()
    {
        var apiUrl = $"https://api.github.com/repos/{GitHubRepo}/releases/latest";
        var fallbackReleaseUrl = $"https://github.com/{GitHubRepo}/releases";

        using var client = CreateClient();
        using var resp = await client.GetAsync(apiUrl);

        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return new UpdateCheckResult
            {
                CurrentVersion = $"v{CurrentVersion}",
                LatestVersion = $"v{CurrentVersion}",
                UpdateAvailable = false,
                ReleaseUrl = fallbackReleaseUrl,
                Message = $"ZedCopy v{CurrentVersion} is up to date"
            };
        }

        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"GitHub API returned HTTP {(int)resp.StatusCode}");

        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var tagName = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "").Trim() : "";
        if (string.IsNullOrEmpty(tagName))
            throw new InvalidOperationException("Latest GitHub release is missing tag_name.");

        var releaseUrl = root.TryGetProperty("html_url", out var urlEl) && !string.IsNullOrEmpty(urlEl.GetString())
            ? urlEl.GetString()!
            : fallbackReleaseUrl;

        var releaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;

        string? preferredExe = null;
        string? fallbackExe = null;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = (asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : "")?.ToLowerInvariant() ?? "";
                var dlUrl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? "" : "";

                if (name.EndsWith(".exe", StringComparison.Ordinal) && !string.IsNullOrEmpty(dlUrl))
                {
                    if (name.Contains("zedcopy") && !name.Contains("setup"))
                    {
                        preferredExe = dlUrl;
                        break;
                    }
                    fallbackExe ??= dlUrl;
                }
            }
        }

        var downloadUrl = preferredExe ?? fallbackExe;
        var updateAvailable = IsNewerVersion(tagName, CurrentVersion);
        var normalizedLatest = tagName.StartsWith('v') || tagName.StartsWith('V') ? tagName : $"v{tagName}";
        var message = updateAvailable
            ? $"Update available: {normalizedLatest}"
            : $"ZedCopy v{CurrentVersion} is up to date";

        return new UpdateCheckResult
        {
            CurrentVersion = $"v{CurrentVersion}",
            LatestVersion = normalizedLatest,
            UpdateAvailable = updateAvailable,
            DownloadUrl = downloadUrl,
            ReleaseUrl = releaseUrl,
            ReleaseNotes = releaseNotes,
            Message = message
        };
    }

    public static async Task ApplyPortableUpdateAsync(string downloadUrl, Action<string> onStatus)
    {
        if (!downloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid update download URL.");

        var currentExe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Failed to locate current executable.");
        var tmpExe = Path.ChangeExtension(currentExe, ".update.tmp.exe");

        onStatus("Downloading new version...");

        using (var client = CreateClient())
        {
            client.Timeout = TimeSpan.FromMinutes(5);
            using var resp = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            await using var fs = new FileStream(tmpExe, FileMode.Create, FileAccess.Write, FileShare.None);
            await resp.Content.CopyToAsync(fs);
        }

        var info = new FileInfo(tmpExe);
        if (!info.Exists || info.Length < 100_000)
        {
            try { File.Delete(tmpExe); } catch { }
            throw new InvalidOperationException("Downloaded file is invalid or incomplete.");
        }

        onStatus("Installing update & restarting...");

        var scriptPath = Path.Combine(Path.GetTempPath(), $"zedcopy_update_{Environment.ProcessId}.cmd");
        // Escape % as %% for cmd.exe batch safety
        var srcEscaped = tmpExe.Replace("\"", "").Replace("%", "%%");
        var dstEscaped = currentExe.Replace("\"", "").Replace("%", "%%");

        var scriptContent =
            "@echo off\r\n" +
            "setlocal\r\n" +
            $"set \"SRC={srcEscaped}\"\r\n" +
            $"set \"DST={dstEscaped}\"\r\n" +
            "for /L %%i in (1,1,30) do (\r\n" +
            "    move /Y \"%SRC%\" \"%DST%\" >nul 2>&1\r\n" +
            "    if not errorlevel 1 goto launch\r\n" +
            "    timeout /t 1 /nobreak >nul\r\n" +
            ")\r\n" +
            "exit /b 1\r\n" +
            ":launch\r\n" +
            "start \"\" \"%DST%\"\r\n" +
            "del \"%~f0\"\r\n";

        await File.WriteAllTextAsync(scriptPath, scriptContent);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    public static void OpenExternalUrl(string url)
    {
        if (!(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
              || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
              || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Unsupported URL scheme.");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }
}
