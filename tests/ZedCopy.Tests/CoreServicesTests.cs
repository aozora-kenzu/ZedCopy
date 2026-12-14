using System.Diagnostics;
using Xunit;
using ZedCopy.Services;

namespace ZedCopy.Tests;

public sealed class CoreServicesTests
{
    [Fact]
    public void UpdaterService_PointsToZedCopyRepository()
    {
        Assert.Equal("aozora-kenzu/ZedCopy", UpdaterService.GitHubRepo);
        Assert.EndsWith("/aozora-kenzu/ZedCopy", UpdaterService.GitHubUrl, StringComparison.Ordinal);
        Assert.StartsWith("https://", UpdaterService.GitHubUrl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https", "github.com", "/owner/repo/releases/download/v1.0.0/ZedCopy.exe", true)]
    [InlineData("https", "objects.githubusercontent.com", "/github-production-release-asset/ZedCopy.exe", true)]
    [InlineData("https", "release-assets.githubusercontent.com", "/github-production-release-asset/ZedCopy.exe", true)]
    [InlineData("https", "github-releases.githubusercontent.com", "/owner/repo/releases/download/v1.0.0/ZedCopy.exe", true)]
    [InlineData("https", "raw.githubusercontent.com", "/owner/repo/main/ZedCopy.exe", false)]
    [InlineData("https", "gist.githubusercontent.com", "/owner/id/raw/ZedCopy.exe", false)]
    [InlineData("http", "github.com", "/owner/repo/releases/download/v1.0.0/ZedCopy.exe", false)]
    [InlineData("https", "evil.example.com", "/ZedCopy.exe", false)]
    public void UpdaterService_ValidatesTrustedReleaseHosts(string scheme, string host, string path, bool expected)
    {
        var url = $"{scheme}://{host}{path}";
        Assert.Equal(expected, UpdaterService.IsTrustedReleaseUrl(url));
    }

    [Fact]
    public void UpdaterService_ExtractsExpectedSha256ByAssetName()
    {
        const string hashA = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string hashB = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        var content = $"{hashA}  ZedCopy.exe\r\n{hashB}  ZedCopy-v1.0.0-win-x64-portable.zip\r\n";

        Assert.Equal(hashA, UpdaterService.ExtractExpectedSha256(content, "ZedCopy.exe"));
        Assert.Equal(hashB, UpdaterService.ExtractExpectedSha256(content, "ZedCopy-v1.0.0-win-x64-portable.zip"));
        Assert.Null(UpdaterService.ExtractExpectedSha256(content, "OtherFile.exe"));
    }

    [Theory]
    [InlineData("2026/12/13 10:00:00 ERROR 5 (0x00000005) Accessing Source Directory", true)]
    [InlineData("ERROR : Invalid Parameter #3", true)]
    [InlineData("[ERROR] Failed to launch robocopy.exe", true)]
    [InlineData("New File  1024  MY ERROR LOG.txt", false)]
    [InlineData("Same  512  report_error_summary.txt", false)]
    public void RobocopyEngine_DetectsOnlyRealErrorLines(string line, bool expected)
    {
        Assert.Equal(expected, RobocopyEngine.IsRobocopyErrorLine(line));
    }

    [Fact]
    public void RobocopyEngine_BlocksNestedAndSelfOverlap()
    {
        Assert.True(RobocopyEngine.IsUnsafeSourceDestOverlap(@"C:\Work", @"C:\Work\Backup", @"C:\Work\Backup\Work"));
        Assert.True(RobocopyEngine.IsUnsafeSourceDestOverlap(@"C:\Work", @"C:\Work", @"C:\Work\Work"));
        Assert.False(RobocopyEngine.IsUnsafeSourceDestOverlap(@"C:\Work", @"D:\Backup", @"D:\Backup\Work"));
    }

    [Theory]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"D:", @"D:\")]
    [InlineData(@"C:\My Folder\", @"C:\My Folder")]
    [InlineData("\"C:\\My Folder\\\"", @"C:\My Folder")]
    public void RobocopyEngine_NormalizesArgPathsSafely(string input, string expected)
    {
        Assert.Equal(expected, RobocopyEngine.NormalizeRobocopyArgPath(input));
    }

    [Fact]
    public void PrefsService_UsesPortableDataDirectoryBesideExe()
    {
        var expected = Path.Combine(UpdaterService.AppFolder, "data", "prefs.json");
        Assert.Equal(expected, PrefsService.GetPrefsPath());
    }

    [Fact]
    public void UpdaterService_BuildUpdateBatchScript_SetsUtf8CodePageAndEscapesPercent()
    {
        var tmp = @"C:\Tools\日本語 100%\ZedCopy.update.tmp.exe";
        var dst = @"C:\Tools\日本語 100%\ZedCopy.exe";

        var script = UpdaterService.BuildUpdateBatchScript(tmp, dst);

        Assert.Contains("chcp 65001 >nul\r\n", script, StringComparison.Ordinal);
        Assert.Contains("C:\\Tools\\日本語 100%%\\ZedCopy.update.tmp.exe", script, StringComparison.Ordinal);
        Assert.Contains("C:\\Tools\\日本語 100%%\\ZedCopy.exe", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdaterService_ApplyPortableUpdateAsync_RejectsMissingChecksumUrl()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UpdaterService.ApplyPortableUpdateAsync(
                "https://github.com/aozora-kenzu/ZedCopy/releases/download/v1.0.1/ZedCopy.exe",
                null,
                "ZedCopy.exe",
                _ => { }));
    }

    [Fact]
    public async Task ConflictScanner_SkipsUnsafeSourceDestOverlap()
    {
        var src = Path.Combine(Path.GetTempPath(), $"zedcopy_overlap_test_{Guid.NewGuid():N}");
        var dest = Path.Combine(src, "backup");
        Directory.CreateDirectory(dest);
        await File.WriteAllTextAsync(Path.Combine(src, "sample.txt"), "data");

        try
        {
            var report = await ConflictScanner.ScanAsync([src], dest, recursive: true);
            Assert.Equal(0, report.TotalConflicts);
            Assert.Equal(0, report.ExistingFolders);
        }
        finally
        {
            if (Directory.Exists(src))
                Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task ConflictScanner_DoesNotRecurseIntoDirectoryJunction()
    {
        var root = Path.Combine(Path.GetTempPath(), $"zedcopy_junction_test_{Guid.NewGuid():N}");
        var src = Path.Combine(root, "src");
        var dest = Path.Combine(root, "dest");
        var destSrc = Path.Combine(dest, "src");
        var linkInSrc = Path.Combine(src, "loop");
        var matchingInDest = Path.Combine(destSrc, "loop");

        Directory.CreateDirectory(src);
        Directory.CreateDirectory(matchingInDest);
        await File.WriteAllTextAsync(Path.Combine(src, "item.txt"), "src");
        await File.WriteAllTextAsync(Path.Combine(destSrc, "item.txt"), "dst");
        await File.WriteAllTextAsync(Path.Combine(matchingInDest, "item.txt"), "dst-nested");

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(linkInSrc);
        psi.ArgumentList.Add(src);

        using var proc = Process.Start(psi);
        Assert.NotNull(proc);
        await proc!.WaitForExitAsync();
        Assert.Equal(0, proc.ExitCode);

        try
        {
            var report = await ConflictScanner.ScanAsync([src], dest, recursive: true);

            Assert.Equal(1, report.TotalConflicts);
            Assert.Equal(1, report.ExistingFolders);
        }
        finally
        {
            if (Directory.Exists(linkInSrc))
            {
                try { Directory.Delete(linkInSrc, recursive: false); } catch { }
            }
            if (Directory.Exists(root))
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }
    }
}
