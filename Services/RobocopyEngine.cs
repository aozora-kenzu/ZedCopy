using System.Diagnostics;
using System.Globalization;
using System.Text;
using ZedCopy.Models;

namespace ZedCopy.Services;

public sealed class RobocopyEngine
{
    private static readonly string[] RobocopyStatuses =
    [
        "New File",
        "Newer",
        "Older",
        "Changed",
        "Same",
        "Tweaked",
        "Extra File",
        "*EXTRA File"
    ];

    public event Action<CopyProgress>? ProgressChanged;
    public event Action<IReadOnlyList<string>>? LogBatchReceived;
    public event Action<RobocopyDone>? Completed;

    public async Task RunAsync(CopyOptions options, CancellationToken ct)
    {
        var recursive = options.Subdirs || options.Mirror;

        (long totalFiles, long totalBytes) scanResult;
        try
        {
            scanResult = await Task.Run(() => ScanSources(options.Sources, recursive, ct), ct);
        }
        catch (OperationCanceledException)
        {
            Completed?.Invoke(new RobocopyDone
            {
                ExitCode = -1,
                Cancelled = true
            });
            return;
        }

        var (totalFiles, totalBytes) = scanResult;

        ProgressChanged?.Invoke(new CopyProgress
        {
            Percent = 0,
            DoneFiles = 0,
            TotalFiles = totalFiles,
            DoneBytes = 0,
            TotalBytes = totalBytes,
            SpeedMbs = 0,
            AvgSpeedMbs = 0,
            CurrentFile = string.Empty
        });

        var sw = Stopwatch.StartNew();
        var lastEmitMs = -1000L;
        var lastLogFlushMs = -1000L;
        var logBatch = new List<string>(128);
        var logLock = new object();
        var progressLock = new object();

        long completedBytes = 0;
        long priorSourcesBytes = 0;
        long maxEmittedBytes = 0;
        long completedFiles = 0;
        long errorCount = 0;
        long ioWrittenThisSource = 0;
        var inFlightSizes = new Queue<long>();
        var speedSamples = new Queue<(double TimeSec, long Bytes)>();
        speedSamples.Enqueue((0, 0));
        double activeFilePct = 0;
        string currentFileName = string.Empty;
        int combinedExitCode = 0;

        void FlushLogs()
        {
            List<string>? toEmit = null;
            lock (logLock)
            {
                if (logBatch.Count > 0)
                {
                    toEmit = new List<string>(logBatch);
                    logBatch.Clear();
                    lastLogFlushMs = sw.ElapsedMilliseconds;
                }
            }
            if (toEmit is not null)
                LogBatchReceived?.Invoke(toEmit);
        }

        void PushLog(string line, bool isStderr = false)
        {
            if (isStderr || IsRobocopyErrorLine(line))
                Interlocked.Increment(ref errorCount);

            List<string>? toEmit = null;
            lock (logLock)
            {
                logBatch.Add(line);
                if (logBatch.Count >= 100 || sw.ElapsedMilliseconds - lastLogFlushMs >= 80)
                {
                    toEmit = new List<string>(logBatch);
                    logBatch.Clear();
                    lastLogFlushMs = sw.ElapsedMilliseconds;
                }
            }
            if (toEmit is not null)
                LogBatchReceived?.Invoke(toEmit);
        }

        void EmitProgress(bool force)
        {
            CopyProgress? snapshot = null;
            lock (progressLock)
            {
                var effectiveCompletedBytes = Math.Max(completedBytes, priorSourcesBytes + ioWrittenThisSource);
                var inFlightFront = inFlightSizes.Count > 0 ? inFlightSizes.Peek() : 0L;
                var partial = (long)(inFlightFront * (activeFilePct / 100.0));
                var rawDone = effectiveCompletedBytes + partial;
                var clamped = totalBytes > 0 ? Math.Min(rawDone, totalBytes) : rawDone;
                var doneBytes = Math.Max(clamped, maxEmittedBytes);
                maxEmittedBytes = doneBytes;

                var rawPercent = totalBytes > 0
                    ? (doneBytes / (double)totalBytes) * 100.0
                    : totalFiles > 0
                        ? (completedFiles / (double)totalFiles) * 100.0
                        : 0.0;
                var percent = Math.Min(rawPercent, 99.0);

                var nowMs = sw.ElapsedMilliseconds;
                if (!force && nowMs - lastEmitMs < 75)
                    return;

                var nowSec = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
                var avgSpeedMbs = (doneBytes / (1024.0 * 1024.0)) / nowSec;

                speedSamples.Enqueue((nowSec, doneBytes));
                while (speedSamples.Count > 1 && nowSec - speedSamples.Peek().TimeSec > 1.2)
                    speedSamples.Dequeue();

                double speedMbs = avgSpeedMbs;
                if (speedSamples.Count > 0)
                {
                    var (oldestSec, oldestBytes) = speedSamples.Peek();
                    var winSec = nowSec - oldestSec;
                    if (winSec >= 0.15)
                        speedMbs = (Math.Max(0, doneBytes - oldestBytes) / (1024.0 * 1024.0)) / winSec;
                }

                lastEmitMs = nowMs;
                snapshot = new CopyProgress
                {
                    Percent = percent,
                    DoneFiles = Math.Min(completedFiles, Math.Max(totalFiles, completedFiles)),
                    TotalFiles = totalFiles,
                    DoneBytes = doneBytes,
                    TotalBytes = totalBytes,
                    SpeedMbs = speedMbs,
                    AvgSpeedMbs = avgSpeedMbs,
                    CurrentFile = currentFileName
                };
            }

            if (snapshot is not null)
                ProgressChanged?.Invoke(snapshot);
        }

        foreach (var src in options.Sources)
        {
            if (ct.IsCancellationRequested)
                break;

            var isFile = File.Exists(src);
            var isDir = Directory.Exists(src);
            if (!isFile && !isDir)
            {
                PushLog($"[SKIP] Path not found: {src}");
                continue;
            }

            var args = new List<string>();
            var singleFileTarget = isFile || totalFiles <= 1;
            var useMt = !singleFileTarget && options.MtThreads is >= 1 and <= 128;

            if (isFile)
            {
                var parent = Path.GetDirectoryName(src) ?? ".";
                var fileName = Path.GetFileName(src);
                args.Add(parent);
                args.Add(options.Destination);
                args.Add(fileName);
            }
            else
            {
                var trimmed = src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var folderName = Path.GetFileName(trimmed);
                var targetDir = string.IsNullOrEmpty(folderName)
                    ? options.Destination
                    : Path.Combine(options.Destination, folderName);

                args.Add(src);
                args.Add(targetDir);

                if (options.Mirror)
                    args.Add("/MIR");
                else if (options.Subdirs)
                    args.Add("/E");
            }

            if (useMt)
                args.Add($"/MT:{options.MtThreads!.Value}");

            if (options.Restartable)
                args.Add("/Z");

            switch (options.ConflictMode)
            {
                case "skip":
                    args.Add("/XC");
                    args.Add("/XN");
                    args.Add("/XO");
                    break;
                case "newer":
                    args.Add("/XO");
                    break;
                case "overwrite":
                    args.Add("/IS");
                    args.Add("/IT");
                    break;
            }

            // Prevent hanging for 1,000,000 retries x 30s on locked files
            args.Add("/R:2");
            args.Add("/W:2");
            args.Add("/BYTES");
            args.Add("/NDL");
            args.Add("/NJH");

            PushLog($"> robocopy {string.Join(" ", args.Select(QuoteArgForDisplay))}");
            FlushLogs();

            var psi = new ProcessStartInfo
            {
                FileName = "robocopy.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            Process? proc = null;
            try
            {
                proc = Process.Start(psi);
                if (proc is null)
                {
                    PushLog("[ERROR] Failed to launch robocopy.exe");
                    combinedExitCode |= 16;
                    continue;
                }

                lock (progressLock)
                {
                    ioWrittenThisSource = 0;
                }

                using var sourceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

                var stderrTask = Task.Run(async () =>
                {
                    try
                    {
                        while (await proc.StandardError.ReadLineAsync(sourceCts.Token) is { } errLine)
                        {
                            var t = errLine.Trim();
                            if (!string.IsNullOrEmpty(t))
                                PushLog($"[STDERR] {t}", isStderr: true);
                        }
                    }
                    catch
                    {
                        // Cancelled or closed
                    }
                }, CancellationToken.None);

                var ioPollTask = Task.Run(async () =>
                {
                    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(150));
                    try
                    {
                        while (await timer.WaitForNextTickAsync(sourceCts.Token))
                        {
                            if (proc.HasExited)
                                break;
                            var written = Win32Interop.QueryProcessWriteBytes(proc.Handle);
                            if (written.HasValue)
                            {
                                lock (progressLock)
                                {
                                    ioWrittenThisSource = Math.Max(ioWrittenThisSource, written.Value);
                                }
                                EmitProgress(false);
                            }
                        }
                    }
                    catch
                    {
                        // Cancelled or process exited
                    }
                }, CancellationToken.None);

                var treatSameAsCopy = options.ConflictMode == "overwrite";
                var stdoutStream = proc.StandardOutput.BaseStream;
                var buf = new byte[4096];
                var pending = new List<byte>(4096);

                while (true)
                {
                    int n;
                    try
                    {
                        n = await stdoutStream.ReadAsync(buf.AsMemory(0, buf.Length), ct);
                    }
                    catch (OperationCanceledException)
                    {
                        TryKill(proc);
                        sourceCts.Cancel();
                        FlushLogs();

                        long snapFiles, snapBytes;
                        lock (progressLock)
                        {
                            snapFiles = completedFiles;
                            snapBytes = Math.Max(maxEmittedBytes, completedBytes);
                        }

                        Completed?.Invoke(new RobocopyDone
                        {
                            ExitCode = -1,
                            DoneFiles = snapFiles,
                            TotalFiles = totalFiles,
                            DoneBytes = snapBytes,
                            ErrorCount = Interlocked.Read(ref errorCount),
                            Cancelled = true
                        });
                        return;
                    }

                    if (n == 0)
                    {
                        if (pending.Count > 0)
                        {
                            var text = Encoding.UTF8.GetString(pending.ToArray()).Trim();
                            if (!string.IsNullOrEmpty(text) && !text.EndsWith('%'))
                                PushLog(text);
                        }
                        FlushLogs();
                        break;
                    }

                    for (int i = 0; i < n; i++)
                        pending.Add(buf[i]);

                    int start = 0;
                    for (int i = 0; i < pending.Count; i++)
                    {
                        if (pending[i] == (byte)'\r' || pending[i] == (byte)'\n')
                        {
                            var segLen = i - start;
                            if (segLen > 0)
                            {
                                var trimmed = Encoding.UTF8.GetString(pending.GetRange(start, segLen).ToArray()).Trim();
                                if (!string.IsNullOrEmpty(trimmed))
                                {
                                    if (trimmed.EndsWith('%') &&
                                        double.TryParse(trimmed[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) &&
                                        pct is >= 0 and <= 100)
                                    {
                                        lock (progressLock)
                                        {
                                            if (pct >= 100.0)
                                            {
                                                if (inFlightSizes.Count > 0)
                                                {
                                                    completedBytes += inFlightSizes.Dequeue();
                                                    completedFiles++;
                                                }
                                                activeFilePct = 0.0;
                                            }
                                            else
                                            {
                                                activeFilePct = pct;
                                            }
                                        }
                                        EmitProgress(false);
                                    }
                                    else
                                    {
                                        PushLog(trimmed);
                                        if (TryParseRobocopyFileLine(trimmed, treatSameAsCopy, out var has100, out var isAlreadyDone, out var isExtra, out var bytes, out var fileName))
                                        {
                                            if (!isExtra)
                                            {
                                                lock (progressLock)
                                                {
                                                    currentFileName = fileName;
                                                    if (useMt || has100 || isAlreadyDone || bytes == 0)
                                                    {
                                                        completedBytes += bytes;
                                                        completedFiles++;
                                                        activeFilePct = 0.0;
                                                    }
                                                    else
                                                    {
                                                        inFlightSizes.Enqueue(bytes);
                                                    }
                                                }
                                                EmitProgress(false);
                                            }
                                        }
                                    }
                                }
                            }
                            start = i + 1;
                        }
                    }

                    if (start > 0)
                        pending.RemoveRange(0, start);

                    if (sw.ElapsedMilliseconds - lastLogFlushMs >= 80)
                        FlushLogs();
                }

                sourceCts.Cancel();
                await Task.WhenAll(stderrTask, ioPollTask);
                await proc.WaitForExitAsync(CancellationToken.None);

                if (proc.ExitCode > 0)
                    combinedExitCode |= proc.ExitCode;

                lock (progressLock)
                {
                    while (inFlightSizes.Count > 0)
                    {
                        completedBytes += inFlightSizes.Dequeue();
                        completedFiles++;
                    }
                    activeFilePct = 0.0;
                    priorSourcesBytes = Math.Max(priorSourcesBytes + ioWrittenThisSource, completedBytes);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                PushLog($"[ERROR] Failed to launch robocopy: {ex.Message}");
                combinedExitCode |= 16;
            }
            finally
            {
                proc?.Dispose();
            }
        }

        FlushLogs();
        var totalErrors = Interlocked.Read(ref errorCount);

        long finalCompletedFiles, finalCompletedBytes, finalMaxEmitted;
        lock (progressLock)
        {
            finalCompletedFiles = completedFiles;
            finalCompletedBytes = completedBytes;
            finalMaxEmitted = maxEmittedBytes;
        }

        if (ct.IsCancellationRequested)
        {
            Completed?.Invoke(new RobocopyDone
            {
                ExitCode = -1,
                DoneFiles = finalCompletedFiles,
                TotalFiles = totalFiles,
                DoneBytes = Math.Max(finalMaxEmitted, finalCompletedBytes),
                ErrorCount = totalErrors,
                Cancelled = true
            });
            return;
        }

        if (combinedExitCode is >= 0 and <= 7)
        {
            var elapsed = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
            // Avoid fake speed spikes when exitCode == 0 (already in sync, 0 bytes copied)
            var transferredBytes = combinedExitCode == 0 ? finalCompletedBytes : Math.Max(totalBytes, finalCompletedBytes);
            var speedMbs = (transferredBytes / (1024.0 * 1024.0)) / elapsed;
            var finalBytes = Math.Max(totalBytes, finalCompletedBytes);

            ProgressChanged?.Invoke(new CopyProgress
            {
                Percent = 100.0,
                DoneFiles = Math.Max(totalFiles, finalCompletedFiles),
                TotalFiles = totalFiles,
                DoneBytes = finalBytes,
                TotalBytes = finalBytes,
                SpeedMbs = speedMbs,
                AvgSpeedMbs = speedMbs,
                CurrentFile = string.Empty
            });
        }

        Completed?.Invoke(new RobocopyDone
        {
            ExitCode = combinedExitCode,
            DoneFiles = combinedExitCode is >= 0 and <= 7 ? Math.Max(totalFiles, finalCompletedFiles) : finalCompletedFiles,
            TotalFiles = totalFiles,
            DoneBytes = finalCompletedBytes,
            ErrorCount = totalErrors,
            Cancelled = false
        });
    }

    private static bool IsRobocopyErrorLine(string line)
    {
        return line.StartsWith("ERROR ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("[ERROR]", StringComparison.OrdinalIgnoreCase)
            || line.Contains(" ERROR ", StringComparison.Ordinal);
    }

    private static string QuoteArgForDisplay(string arg)
    {
        return arg.Contains(' ') ? $"\"{arg}\"" : arg;
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore
        }
    }

    private static (long Files, long Bytes) ScanSources(IReadOnlyList<string> sources, bool recursive, CancellationToken ct)
    {
        long totalFiles = 0;
        long totalBytes = 0;

        foreach (var src in sources)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(src))
            {
                try
                {
                    totalFiles++;
                    totalBytes += new FileInfo(src).Length;
                }
                catch { }
            }
            else if (Directory.Exists(src))
            {
                ScanDirStats(src, recursive, ref totalFiles, ref totalBytes, ct);
            }
        }

        return (totalFiles, totalBytes);
    }

    private static void ScanDirStats(string dir, bool recursive, ref long files, ref long bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(dir);
        }
        catch
        {
            return;
        }

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var attrs = File.GetAttributes(entry);
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if (recursive && (attrs & FileAttributes.ReparsePoint) == 0)
                        ScanDirStats(entry, true, ref files, ref bytes, ct);
                }
                else
                {
                    files++;
                    bytes += new FileInfo(entry).Length;
                }
            }
            catch { }
        }
    }

    private static bool TryParseRobocopyFileLine(
        string line,
        bool treatSameAsCopy,
        out bool has100,
        out bool isAlreadyDone,
        out bool isExtra,
        out long bytes,
        out string fileName)
    {
        has100 = false;
        isAlreadyDone = false;
        isExtra = false;
        bytes = 0;
        fileName = string.Empty;

        var rest = line.AsSpan().Trim();
        if (rest.StartsWith("100%".AsSpan(), StringComparison.Ordinal))
        {
            has100 = true;
            rest = rest[4..].TrimStart();
        }

        string? matchedStatus = null;
        foreach (var status in RobocopyStatuses)
        {
            if (rest.StartsWith(status.AsSpan(), StringComparison.Ordinal))
            {
                var after = rest[status.Length..];
                if (after.IsEmpty || char.IsWhiteSpace(after[0]))
                {
                    rest = after.TrimStart();
                    matchedStatus = status;
                    break;
                }
            }
        }

        if (matchedStatus is null)
            return false;

        if (matchedStatus is "Extra File" or "*EXTRA File")
            isExtra = true;
        else if (matchedStatus == "Same")
            isAlreadyDone = !treatSameAsCopy;

        int digitEnd = 0;
        while (digitEnd < rest.Length && char.IsAsciiDigit(rest[digitEnd]))
            digitEnd++;

        if (digitEnd == 0)
            return false;

        if (!long.TryParse(rest[..digitEnd], NumberStyles.Integer, CultureInfo.InvariantCulture, out bytes))
            return false;

        var filePart = rest[digitEnd..].Trim().ToString();
        if (string.IsNullOrEmpty(filePart))
            return false;

        var fn = Path.GetFileName(filePart);
        fileName = string.IsNullOrEmpty(fn) ? filePart : fn;
        return true;
    }
}
