using ZedCopy.Models;

namespace ZedCopy.Services;

public static class ConflictScanner
{
    private const int MaxDiffSamples = 80;
    private const int MaxSameSamples = 40;

    private sealed class Accumulator
    {
        public long TotalConflicts;
        public long SameCount;
        public long NewerSrcCount;
        public long OlderSrcCount;
        public long DiffSizeCount;
        public long ExistingFolders;
        public readonly List<ConflictItem> DiffSamples = new();
        public readonly List<ConflictItem> SameSamples = new();
    }

    public static Task<ConflictReport> ScanAsync(IReadOnlyList<string> sources, string destination, bool recursive, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var acc = new Accumulator();

            foreach (var src in sources)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(src))
                    continue;

                if (File.Exists(src))
                {
                    var parent = Path.GetDirectoryName(src) ?? ".";
                    if (IsSameDirectory(parent, destination))
                        continue;

                    var fileName = Path.GetFileName(src);
                    if (string.IsNullOrEmpty(fileName))
                        continue;

                    var targetFile = Path.Combine(destination, fileName);
                    if (File.Exists(targetFile))
                        RecordFileConflict(acc, src, targetFile, fileName);
                }
                else if (Directory.Exists(src))
                {
                    var trimmed = src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var folderName = Path.GetFileName(trimmed);

                    // Handle drive roots like D:\ cleanly
                    var targetDir = string.IsNullOrEmpty(folderName)
                        ? destination
                        : Path.Combine(destination, folderName);

                    if (RobocopyEngine.IsUnsafeSourceDestOverlap(src, destination, targetDir))
                        continue;

                    if (Directory.Exists(targetDir))
                        ScanDirConflicts(src, targetDir, folderName, recursive, acc, ct);
                }
            }

            var samples = new List<ConflictItem>(acc.DiffSamples);
            var remaining = Math.Max(0, MaxDiffSamples - samples.Count);
            if (remaining > 0)
                samples.AddRange(acc.SameSamples.Take(remaining));

            return new ConflictReport
            {
                TotalConflicts = acc.TotalConflicts,
                SameCount = acc.SameCount,
                NewerSrcCount = acc.NewerSrcCount,
                OlderSrcCount = acc.OlderSrcCount,
                DiffSizeCount = acc.DiffSizeCount,
                ExistingFolders = acc.ExistingFolders,
                Samples = samples
            };
        }, ct);
    }

    private static bool IsSameDirectory(string pathA, string pathB)
    {
        try
        {
            var fullA = Path.GetFullPath(pathA).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullB = Path.GetFullPath(pathB).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(fullA, fullB, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(
                pathA.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                pathB.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void RecordFileConflict(Accumulator acc, string srcFile, string destFile, string relPath)
    {
        FileInfo srcInfo;
        FileInfo destInfo;
        try
        {
            srcInfo = new FileInfo(srcFile);
            destInfo = new FileInfo(destFile);
            if (!srcInfo.Exists || !destInfo.Exists)
                return;
        }
        catch
        {
            return;
        }

        var srcSize = srcInfo.Length;
        var destSize = destInfo.Length;
        var srcMs = new DateTimeOffset(srcInfo.LastWriteTimeUtc).ToUnixTimeMilliseconds();
        var destMs = new DateTimeOffset(destInfo.LastWriteTimeUtc).ToUnixTimeMilliseconds();
        var timeDiff = srcMs - destMs;

        // 2-second tolerance matching Robocopy FAT/NTFS timestamp window
        string status;
        if (timeDiff > 2000)
        {
            acc.NewerSrcCount++;
            status = "newer_source";
        }
        else if (timeDiff < -2000)
        {
            acc.OlderSrcCount++;
            status = "older_source";
        }
        else if (srcSize != destSize)
        {
            acc.DiffSizeCount++;
            status = "different";
        }
        else
        {
            acc.SameCount++;
            status = "same";
        }

        acc.TotalConflicts++;

        var name = Path.GetFileName(srcFile);
        if (string.IsNullOrEmpty(name))
            name = relPath;

        var item = new ConflictItem
        {
            RelPath = relPath,
            Name = name,
            SrcSize = srcSize,
            DestSize = destSize,
            SrcModifiedMs = srcMs,
            DestModifiedMs = destMs,
            Status = status
        };

        if (status == "same")
        {
            if (acc.SameSamples.Count < MaxSameSamples)
                acc.SameSamples.Add(item);
        }
        else if (acc.DiffSamples.Count < MaxDiffSamples)
        {
            acc.DiffSamples.Add(item);
        }
    }

    private static void ScanDirConflicts(string srcDir, string destDir, string relPrefix, bool recursive, Accumulator acc, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(destDir))
            return;

        acc.ExistingFolders++;

        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(srcDir);
        }
        catch
        {
            return;
        }

        foreach (var entryPath in entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(entryPath);
            if (string.IsNullOrEmpty(name))
                continue;

            var rel = string.IsNullOrEmpty(relPrefix) ? name : $"{relPrefix}\\{name}";
            var destChild = Path.Combine(destDir, name);

            FileAttributes attrs;
            try
            {
                attrs = File.GetAttributes(entryPath);
            }
            catch
            {
                continue;
            }

            if ((attrs & FileAttributes.Directory) != 0)
            {
                if (recursive && (attrs & FileAttributes.ReparsePoint) == 0 && Directory.Exists(destChild))
                    ScanDirConflicts(entryPath, destChild, rel, true, acc, ct);
            }
            else if (File.Exists(destChild))
            {
                RecordFileConflict(acc, entryPath, destChild, rel);
            }
        }
    }
}
