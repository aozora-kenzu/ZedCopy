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
}
