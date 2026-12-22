using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZedCopy.Models;

namespace ZedCopy.Services;

public static class UpdaterService
{
    public const string GitHubRepo = "aozora-kenzu/ZedCopy";
    public static string GitHubUrl => $"https://github.com/{GitHubRepo}";

    private static readonly Regex Sha256HexRegex = new(@"\b[0-9a-fA-F]{64}\b", RegexOptions.Compiled);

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

    internal static bool IsTrustedReleaseUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        var host = uri.Host;
        return string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "api.github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "github-releases.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseSemver(string version, out (long Major, long Minor, long Patch) result)
    {
        result = default;
        var cleaned = version.Trim().TrimStart('v', 'V');
        var core = cleaned.Split(['-', '+'], 2)[0];
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 3)
            return false;

        var nums = new long[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!long.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out nums[i]))
                return false;
        }

        result = (nums[0], nums[1], nums[2]);
        return true;
    }

    private static bool IsNewerVersion(string latest, string current)
        => TryParseSemver(latest, out var l) && TryParseSemver(current, out var c) && l.CompareTo(c) > 0;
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
        if (!TryParseSemver(tagName, out _))
            throw new InvalidOperationException($"Latest GitHub release has an invalid version tag: {tagName}");

        var releaseUrl = root.TryGetProperty("html_url", out var urlEl) && !string.IsNullOrEmpty(urlEl.GetString())
            ? urlEl.GetString()!
            : fallbackReleaseUrl;

        var releaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;

        string? preferredExe = null;
        string? preferredName = null;
        string? fallbackExe = null;
        string? fallbackName = null;
        var checksumAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var rawName = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                var name = rawName.ToLowerInvariant();
                var dlUrl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? "" : "";
                if (string.IsNullOrEmpty(dlUrl))
                    continue;

                if (name.EndsWith(".sha256", StringComparison.Ordinal) || name == "sha256sums.txt")
                {
                    checksumAssets[rawName] = dlUrl;
                    continue;
                }

                if (name.EndsWith(".exe", StringComparison.Ordinal))
                {
                    if (preferredExe is null && name.Contains("zedcopy") && !name.Contains("setup"))
                    {
                        preferredExe = dlUrl;
                        preferredName = rawName;
                    }
                    else if (fallbackExe is null)
                    {
                        fallbackExe = dlUrl;
                        fallbackName = rawName;
                    }
                }
            }
        }

        var downloadUrl = preferredExe ?? fallbackExe;
        var assetName = preferredName ?? fallbackName;

        // Cari file checksum pendamping (.exe.sha256 atau SHA256SUMS.txt)
        string? sha256Url = null;
        if (!string.IsNullOrEmpty(assetName) && checksumAssets.TryGetValue(assetName + ".sha256", out var exactSha))
            sha256Url = exactSha;
        else if (checksumAssets.TryGetValue("SHA256SUMS.txt", out var sumsUrl))
            sha256Url = sumsUrl;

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
            AssetName = assetName,
            Sha256Url = sha256Url,
            ReleaseUrl = releaseUrl,
            ReleaseNotes = releaseNotes,
            Message = message
        };
    }

    public static async Task ApplyPortableUpdateAsync(
        string downloadUrl,
        string? sha256Url,
        string? expectedAssetName,
        Action<string> onStatus)
    {
        if (!IsTrustedReleaseUrl(downloadUrl))
            throw new InvalidOperationException("Update download URL is not from a trusted GitHub Releases host.");

        if (string.IsNullOrWhiteSpace(sha256Url))
            throw new InvalidOperationException("Release is missing a SHA-256 checksum asset — update aborted.");

        if (!IsTrustedReleaseUrl(sha256Url))
            throw new InvalidOperationException("Checksum URL is not from a trusted GitHub Releases host.");

        var currentExe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Failed to locate current executable.");
        var tmpExe = Path.ChangeExtension(currentExe, ".update.tmp.exe");

        onStatus("Downloading new version...");

        using (var client = CreateClient())
        {
            client.Timeout = TimeSpan.FromMinutes(5);
            using var resp = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            try
            {
                await using var fs = new FileStream(tmpExe, FileMode.Create, FileAccess.Write, FileShare.None);
                await resp.Content.CopyToAsync(fs);
            }
            catch
            {
                try { File.Delete(tmpExe); } catch { }
                throw;
            }
        }

        var info = new FileInfo(tmpExe);
        if (!info.Exists || info.Length < 100_000)
        {
            try { File.Delete(tmpExe); } catch { }
            throw new InvalidOperationException("Downloaded file is invalid or incomplete.");
        }

        // Verifikasi integritas SHA-256 aset release
        onStatus("Verifying SHA-256 checksum...");
        try
        {
            using var client = CreateClient();
            var shaText = await client.GetStringAsync(sha256Url);
            var expectedHash = ExtractExpectedSha256(shaText, expectedAssetName);
            if (string.IsNullOrEmpty(expectedHash))
                throw new InvalidOperationException("Could not parse expected SHA-256 hash from release checksum file.");

            await using var verifyStream = new FileStream(tmpExe, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actualBytes = await SHA256.HashDataAsync(verifyStream);
            var actualHash = Convert.ToHexString(actualBytes);

            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("SHA-256 checksum mismatch — downloaded binary rejected.");
        }
        catch
        {
            try { File.Delete(tmpExe); } catch { }
            throw;
        }

        onStatus("Installing update & restarting...");

        var scriptPath = Path.Combine(Path.GetTempPath(), $"zedcopy_update_{Environment.ProcessId}.cmd");
        var scriptContent = BuildUpdateBatchScript(tmpExe, currentExe);

        await File.WriteAllTextAsync(scriptPath, scriptContent, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("/C");
        psi.ArgumentList.Add(scriptPath);
        Process.Start(psi);
    }

    internal static string BuildUpdateBatchScript(string tmpExe, string currentExe)
    {
        // Escape % menjadi %% untuk keamanan variabel batch cmd.exe
        var srcEscaped = tmpExe.Replace("\"", "").Replace("%", "%%");
        var dstEscaped = currentExe.Replace("\"", "").Replace("%", "%%");

        return
            "@echo off\r\n" +
            "chcp 65001 >nul\r\n" +
            "setlocal\r\n" +
            $"set \"SRC={srcEscaped}\"\r\n" +
            $"set \"DST={dstEscaped}\"\r\n" +
            "for /L %%i in (1,1,30) do (\r\n" +
            "    move /Y \"%SRC%\" \"%DST%\" >nul 2>&1\r\n" +
            "    if not errorlevel 1 goto launch\r\n" +
            "    timeout /t 1 /nobreak >nul\r\n" +
            ")\r\n" +
            "del /F /Q \"%SRC%\" >nul 2>&1\r\n" +
            "del /F /Q \"%~f0\" >nul 2>&1\r\n" +
            "exit /b 1\r\n" +
            ":launch\r\n" +
            "start \"\" \"%DST%\"\r\n" +
            "del /F /Q \"%~f0\" >nul 2>&1\r\n";
    }

    internal static string? ExtractExpectedSha256(string content, string? assetName)
    {
        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (!string.IsNullOrWhiteSpace(assetName))
        {
            foreach (var line in lines)
            {
                if (line.Contains(assetName, StringComparison.OrdinalIgnoreCase))
                {
                    var match = Sha256HexRegex.Match(line);
                    if (match.Success)
                        return match.Value;
                }
            }
        }

        // Fallback untuk file .sha256 tunggal yang hanya berisi satu baris hash
        if (lines.Length == 1)
        {
            var match = Sha256HexRegex.Match(lines[0]);
            if (match.Success)
                return match.Value;
        }

        return null;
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
