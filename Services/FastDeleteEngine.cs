using System.Diagnostics;
using ZedCopy.Models;

namespace ZedCopy.Services;

public sealed class FastDeleteEngine
{
    public event Action<DeleteProgress>? ProgressChanged;
    public event Action<string>? LogReceived;
    public event Action<DeleteSummary>? Completed;

    public Task RunAsync(IReadOnlyList<string> paths)
    {
        return Task.Run(() =>
        {
            long totalItems = 0;
            foreach (var p in paths)
            {
                if (!IsDriveRoot(p) && PathExists(p))
                    totalItems += CountEntries(p);
            }

            var sw = Stopwatch.StartNew();
            var lastEmitMs = -1000L;
            long deletedItems = 0;
            var speedSamples = new Queue<(double TimeSec, long Count)>();
            speedSamples.Enqueue((0, 0));

            void EmitNow(string currentPath)
            {
                var nowSec = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
                var percent = totalItems > 0 ? Math.Min((deletedItems / (double)totalItems) * 100.0, 100.0) : 100.0;
                var avgItemsSec = deletedItems / nowSec;

                speedSamples.Enqueue((nowSec, deletedItems));
                while (speedSamples.Count > 1 && nowSec - speedSamples.Peek().TimeSec > 1.0)
                    speedSamples.Dequeue();

                double speedItemsSec = avgItemsSec;
                if (speedSamples.Count > 0)
                {
                    var (oldestSec, oldestCount) = speedSamples.Peek();
                    var winSec = nowSec - oldestSec;
                    if (winSec >= 0.12)
                        speedItemsSec = Math.Max(0, deletedItems - oldestCount) / winSec;
                }

                lastEmitMs = sw.ElapsedMilliseconds;
                ProgressChanged?.Invoke(new DeleteProgress
                {
                    Percent = percent,
                    DeletedItems = deletedItems,
                    TotalItems = totalItems,
                    SpeedItemsSec = speedItemsSec,
                    AvgItemsSec = avgItemsSec,
                    CurrentPath = currentPath
                });
            }

            void Tick(string path)
            {
                deletedItems++;
                if (sw.ElapsedMilliseconds - lastEmitMs >= 60 || deletedItems >= totalItems)
                {
                    var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    EmitNow(string.IsNullOrEmpty(name) ? path : name);
                }
            }

            EmitNow(string.Empty);

            var deletedPaths = new List<string>();
            var failedPaths = new List<string>();

            foreach (var p in paths)
            {
                if (IsDriveRoot(p))
                {
                    LogReceived?.Invoke($"[BLOCKED] Deleting a drive root is not allowed: {p}");
                    failedPaths.Add(p);
                    continue;
                }

                if (!PathExists(p))
                {
                    LogReceived?.Invoke($"[SKIP] Path not found: {p}");
                    deletedPaths.Add(p);
                    continue;
                }

                FileAttributes attrs;
                try
                {
                    attrs = File.GetAttributes(p);
                }
                catch (Exception ex)
                {
                    LogReceived?.Invoke($"[ERROR] Failed to inspect {p}: {ex.Message}");
                    failedPaths.Add(p);
                    continue;
                }

                bool isDir = (attrs & FileAttributes.Directory) != 0;
                bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;

                if (isDir && !isReparse)
                {
                    LogReceived?.Invoke($"[DELETE DIR] Deleting folder and all contents: {p}");
                    try
                    {
                        ForceRemoveDirAll(p, Tick);
                        LogReceived?.Invoke($"[OK] Folder deleted: {p}");
                        deletedPaths.Add(p);
                    }
                    catch (Exception ex)
                    {
                        LogReceived?.Invoke($"[ERROR] Failed to delete folder {p}: {ex.Message}");
                        failedPaths.Add(p);
                    }
                }
                else if (isDir && isReparse)
                {
                    // Junction / directory symlink: remove link only, never delete target contents
                    LogReceived?.Invoke($"[DELETE LINK] Removing directory symlink/junction: {p}");
                    try
                    {
                        ClearReadOnly(p);
                        Directory.Delete(p, recursive: false);
                        Tick(p);
                        LogReceived?.Invoke($"[OK] Link removed: {p}");
                        deletedPaths.Add(p);
                    }
                    catch (Exception ex)
                    {
                        LogReceived?.Invoke($"[ERROR] Failed to remove link {p}: {ex.Message}");
                        failedPaths.Add(p);
                    }
                }
                else
                {
                    LogReceived?.Invoke($"[DELETE FILE] Deleting file: {p}");
                    try
                    {
                        ForceRemoveFile(p);
                        Tick(p);
                        LogReceived?.Invoke($"[OK] File deleted: {p}");
                        deletedPaths.Add(p);
                    }
                    catch (Exception ex)
                    {
                        LogReceived?.Invoke($"[ERROR] Failed to delete file {p}: {ex.Message}");
                        failedPaths.Add(p);
                    }
                }
            }

            var elapsedTotal = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
            var finalItems = Math.Max(deletedItems, totalItems);
            var finalAvg = finalItems / elapsedTotal;

            ProgressChanged?.Invoke(new DeleteProgress
            {
                Percent = 100.0,
                DeletedItems = finalItems,
                TotalItems = totalItems,
                SpeedItemsSec = finalAvg,
                AvgItemsSec = finalAvg,
                CurrentPath = string.Empty
            });

            Completed?.Invoke(new DeleteSummary
            {
                DeletedPaths = deletedPaths,
                FailedPaths = failedPaths
            });
        });
    }

    private static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);

    public static bool IsDriveRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = (Path.GetPathRoot(full) ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static long CountEntries(string path)
    {
        if (!PathExists(path))
            return 0;

        FileAttributes attrs;
        try
        {
            attrs = File.GetAttributes(path);
        }
        catch
        {
            return 1;
        }

        // Do not recurse into symlinks / directory junctions
        if ((attrs & FileAttributes.Directory) == 0 || (attrs & FileAttributes.ReparsePoint) != 0)
            return 1;

        long count = 1;
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
                count += CountEntries(entry);
        }
        catch
        {
            // Ignore unreadable subdirs during pre-count
        }
        return count;
    }

    private static void ClearReadOnly(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
        catch
        {
            // Best effort
        }
    }

    private static void ForceRemoveFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            ClearReadOnly(path);
            File.Delete(path);
        }
    }

    private static void ForceRemoveDirAll(string path, Action<string> tick)
    {
        ClearReadOnly(path);
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            var attrs = File.GetAttributes(entry);
            bool isDir = (attrs & FileAttributes.Directory) != 0;
            bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isDir && !isReparse)
            {
                ForceRemoveDirAll(entry, tick);
            }
            else if (isDir && isReparse)
            {
                ClearReadOnly(entry);
                Directory.Delete(entry, recursive: false);
                tick(entry);
            }
            else
            {
                ForceRemoveFile(entry);
                tick(entry);
            }
        }

        ClearReadOnly(path);
        Directory.Delete(path, recursive: false);
        tick(path);
    }
}
