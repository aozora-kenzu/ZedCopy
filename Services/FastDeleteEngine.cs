using System.Diagnostics;
using ZedCopy.Models;

namespace ZedCopy.Services;

public sealed class FastDeleteEngine
{
    public event Action<DeleteProgress>? ProgressChanged;
    public event Action<string>? LogReceived;
    public event Action<DeleteSummary>? Completed;

    public Task RunAsync(IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var deletedPaths = new List<string>();
            var skippedPaths = new List<string>();
            var failedPaths = new List<string>();

            long totalItems = 0;
            try
            {
                foreach (var p in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsDriveRoot(p) && PathExists(p))
                        totalItems += CountEntries(p, ct);
                }
            }
            catch (OperationCanceledException)
            {
                LogReceived?.Invoke("[DELETE] Operation cancelled during pre-scan.");
                Completed?.Invoke(new DeleteSummary
                {
                    DeletedPaths = deletedPaths,
                    SkippedPaths = skippedPaths,
                    FailedPaths = failedPaths,
                    Cancelled = true
                });
                return;
            }

            var sw = Stopwatch.StartNew();
            var lastEmitMs = -1000L;
            long deletedItems = 0;
            var speedSamples = new Queue<(double TimeSec, long Count)>();
            speedSamples.Enqueue((0, 0));

            void EmitNow(string currentPath)
            {
                var nowSec = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
                var percent = totalItems > 0 ? Math.Min((deletedItems / (double)totalItems) * 100.0, 99.0) : 0.0;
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

            bool cancelled = false;
            foreach (var p in paths)
            {
                if (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                if (IsDriveRoot(p))
                {
                    LogReceived?.Invoke($"[BLOCKED] Deleting a drive root is not allowed: {p}");
                    failedPaths.Add(p);
                    continue;
                }

                if (!PathExists(p))
                {
                    LogReceived?.Invoke($"[SKIP] Path not found: {p}");
                    skippedPaths.Add(p);
                    continue;
                }

                var longPath = ToLongPath(p);
                FileAttributes attrs;
                try
                {
                    attrs = File.GetAttributes(longPath);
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
                        var entryErrors = new List<string>();
                        var ok = ForceRemoveDirAll(longPath, Tick, entryErrors, ct);
                        if (ok)
                        {
                            LogReceived?.Invoke($"[OK] Folder deleted: {p}");
                            deletedPaths.Add(p);
                        }
                        else
                        {
                            LogReceived?.Invoke($"[ERROR] Folder partially deleted ({entryErrors.Count} item error(s)): {p}");
                            failedPaths.Add(p);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                        LogReceived?.Invoke($"[DELETE] Cancelled while deleting folder: {p}");
                        break;
                    }
                    catch (Exception ex)
                    {
                        LogReceived?.Invoke($"[ERROR] Failed to delete folder {p}: {ex.Message}");
                        failedPaths.Add(p);
                    }
                }
                else if (isDir && isReparse)
                {
                    // Junction / directory symlink: hapus tautannya saja, jangan hapus isi target
                    LogReceived?.Invoke($"[DELETE LINK] Removing directory symlink/junction: {p}");
                    try
                    {
                        ClearRestrictiveAttributes(longPath);
                        Directory.Delete(longPath, recursive: false);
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
                        ForceRemoveFile(longPath);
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
            var allSucceeded = !cancelled && failedPaths.Count == 0;
            var finalPercent = allSucceeded
                ? 100.0
                : totalItems > 0
                    ? Math.Min((deletedItems / (double)totalItems) * 100.0, 99.0)
                    : 0.0;
            var finalAvg = deletedItems / elapsedTotal;

            ProgressChanged?.Invoke(new DeleteProgress
            {
                Percent = finalPercent,
                DeletedItems = deletedItems,
                TotalItems = totalItems,
                SpeedItemsSec = finalAvg,
                AvgItemsSec = finalAvg,
                CurrentPath = string.Empty
            });

            Completed?.Invoke(new DeleteSummary
            {
                DeletedPaths = deletedPaths,
                SkippedPaths = skippedPaths,
                FailedPaths = failedPaths,
                Cancelled = cancelled
            });
        }, CancellationToken.None);
    }

    internal static string ToLongPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;

        try
        {
            var full = Path.GetFullPath(path);
            if (full.Length < 240)
                return full;

            if (full.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + full[2..];

            return @"\\?\" + full;
        }
        catch
        {
            return path;
        }
    }

    private static bool PathExists(string path)
    {
        var lp = ToLongPath(path);
        return File.Exists(lp) || Directory.Exists(lp);
    }

    public static bool IsDriveRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        var trimmed = path.Trim().Trim('"').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return true;

        // Blokir bare drive specifier ("C:", "D:") sebelum Path.GetFullPath(), karena pada Windows
        // "D:" adalah drive-relative path yang akan di-resolve ke current directory jika CWD berada di drive D:.
        if (trimmed.Length == 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':')
            return true;

        try
        {
            var full = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = (Path.GetPathRoot(full) ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            // Fail-closed: blokir jika path tidak valid dan gagal dinormalisasi
            return true;
        }
    }

    private static long CountEntries(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var lp = ToLongPath(path);
        if (!File.Exists(lp) && !Directory.Exists(lp))
            return 0;

        FileAttributes attrs;
        try
        {
            attrs = File.GetAttributes(lp);
        }
        catch
        {
            return 1;
        }

        // Jangan masuk ke dalam symlink / directory junction
        if ((attrs & FileAttributes.Directory) == 0 || (attrs & FileAttributes.ReparsePoint) != 0)
            return 1;

        long count = 1;
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(lp))
            {
                ct.ThrowIfCancellationRequested();
                count += CountEntries(entry, ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Abaikan subfolder yang tidak bisa dibaca saat pre-count
        }
        return count;
    }

    private static void ClearRestrictiveAttributes(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            const FileAttributes mask = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;
            if ((attrs & mask) != 0)
                File.SetAttributes(path, attrs & ~mask);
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
            ClearRestrictiveAttributes(path);
            File.Delete(path);
        }
    }

    private bool ForceRemoveDirAll(string path, Action<string> tick, List<string> errors, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        path = ToLongPath(path);
        ClearRestrictiveAttributes(path);

        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(path);
        }
        catch (Exception ex)
        {
            errors.Add(path);
            LogReceived?.Invoke($"[ERROR] Cannot enumerate {path}: {ex.Message}");
            return false;
        }

        bool allOk = true;
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var entryPath = ToLongPath(entry);
            try
            {
                var attrs = File.GetAttributes(entryPath);
                bool isDir = (attrs & FileAttributes.Directory) != 0;
                bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;

                if (isDir && !isReparse)
                {
                    if (!ForceRemoveDirAll(entryPath, tick, errors, ct))
                        allOk = false;
                }
                else if (isDir && isReparse)
                {
                    ClearRestrictiveAttributes(entryPath);
                    Directory.Delete(entryPath, recursive: false);
                    tick(entryPath);
                }
                else
                {
                    ForceRemoveFile(entryPath);
                    tick(entryPath);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Lanjutkan menghapus item lain yang tidak terkunci daripada membatalkan seluruh folder
                allOk = false;
                errors.Add(entryPath);
                LogReceived?.Invoke($"[ERROR] Failed to delete {entryPath}: {ex.Message}");
            }
        }

        if (!allOk)
            return false;

        try
        {
            ClearRestrictiveAttributes(path);
            Directory.Delete(path, recursive: false);
            tick(path);
            return true;
        }
        catch (Exception ex)
        {
            errors.Add(path);
            LogReceived?.Invoke($"[ERROR] Failed to remove directory {path}: {ex.Message}");
            return false;
        }
    }
}
