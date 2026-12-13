using Xunit;
using ZedCopy.Models;
using ZedCopy.Services;

namespace ZedCopy.Tests;

public sealed class FastDeleteEngineTests
{
    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:")]
    [InlineData(@"D:\")]
    [InlineData(@"D:")]
    [InlineData("")]
    [InlineData("   ")]
    public void IsDriveRoot_BlocksRootsAndEmptyPaths(string path)
    {
        Assert.True(FastDeleteEngine.IsDriveRoot(path));
    }

    [Fact]
    public void IsDriveRoot_FailClosedOnInvalidCharacters()
    {
        Assert.True(FastDeleteEngine.IsDriveRoot("C:\\bad\0path"));
    }

    [Fact]
    public void IsDriveRoot_AllowsRegularFolderPath()
    {
        var tempSub = Path.Combine(Path.GetTempPath(), "zedcopy-root-check");
        Assert.False(FastDeleteEngine.IsDriveRoot(tempSub));
    }

    [Fact]
    public async Task RunAsync_DeletesReadOnlyFilesAndSeparatesSkippedPaths()
    {
        var root = Path.Combine(Path.GetTempPath(), $"zedcopy_del_test_{Guid.NewGuid():N}");
        var sub = Path.Combine(root, "nested");
        Directory.CreateDirectory(sub);

        var filePath = Path.Combine(sub, "readonly.txt");
        await File.WriteAllTextAsync(filePath, "sample");
        File.SetAttributes(filePath, FileAttributes.ReadOnly);

        var missingPath = Path.Combine(Path.GetTempPath(), $"zedcopy_missing_{Guid.NewGuid():N}.tmp");

        try
        {
            var engine = new FastDeleteEngine();
            DeleteSummary? summary = null;
            engine.Completed += s => summary = s;

            await engine.RunAsync([root, missingPath], CancellationToken.None);

            Assert.NotNull(summary);
            Assert.False(summary!.Cancelled);
            Assert.Empty(summary.FailedPaths);
            Assert.Contains(root, summary.DeletedPaths);
            Assert.Contains(missingPath, summary.SkippedPaths);
            Assert.DoesNotContain(missingPath, summary.DeletedPaths);
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                try { File.SetAttributes(filePath, FileAttributes.Normal); } catch { }
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public async Task RunAsync_RespectsPreCancelledToken()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var engine = new FastDeleteEngine();
        DeleteSummary? summary = null;
        engine.Completed += s => summary = s;

        await engine.RunAsync([Path.Combine(Path.GetTempPath(), "never-touched")], cts.Token);

        Assert.NotNull(summary);
        Assert.True(summary!.Cancelled);
    }
}
