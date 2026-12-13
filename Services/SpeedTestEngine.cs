using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ZedCopy.Models;

namespace ZedCopy.Services;

public sealed class SpeedTestEngine
{
    private const string BaseUrl = "https://speed.cloudflare.com";
    private static readonly TimeSpan MetaRequestTimeout = TimeSpan.FromSeconds(4);

    public event Action<SpeedTestMeta>? MetaLoaded;
    public event Action<SpeedTestProgress>? ProgressChanged;
    public event Action<string>? LogReceived;
    public event Action<SpeedTestResult>? Completed;

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 12,
            AutomaticDecompression = DecompressionMethods.None
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ZedCopy", UpdaterService.CurrentVersion));
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return client;
    }

    public async Task RunAsync(bool standardProfile, CancellationToken ct)
    {
        var result = new SpeedTestResult();

        using var client = CreateClient();

        try
        {
            // Phase 0: Metadata (0% -> 5%)
            Emit(new SpeedTestProgress
            {
                Phase = "meta",
                Percent = 2,
                StatusText = "Connecting to Cloudflare Speed Test edge..."
            });
            LogReceived?.Invoke("[SPEEDTEST] Connecting to speed.cloudflare.com...");

            var meta = await FetchMetaAsync(client, ct);
            result.Meta = meta;
            MetaLoaded?.Invoke(meta);
            LogReceived?.Invoke($"[SPEEDTEST] Edge: {meta.ServerColo} | ISP: {meta.Isp} | IP: {meta.ClientIp} | Location: {meta.Location}");

            // Phase 1: Ping & Jitter (5% -> 20%)
            var pingSamples = standardProfile ? 10 : 6;
            var (pingMs, jitterMs) = await MeasurePingAsync(client, pingSamples, ct);
            result.PingMs = pingMs;
            result.JitterMs = jitterMs;
            LogReceived?.Invoke($"[SPEEDTEST] Ping: {pingMs:0.0} ms | Jitter: {jitterMs:0.0} ms");

            // Phase 2: Download (20% -> 65%)
            var dlStreams = standardProfile ? 6 : 4;
            var dlDurationSec = standardProfile ? 9.0 : 5.5;
            var (dlMbps, peakDlMbps, dlBytes) = await MeasureDownloadAsync(
                client, dlStreams, dlDurationSec, pingMs, jitterMs, ct);
            result.DownloadMbps = dlMbps;
            result.PeakDownloadMbps = peakDlMbps;
            result.DownloadedBytes = dlBytes;
            LogReceived?.Invoke($"[SPEEDTEST] Download: {dlMbps:0.00} Mbps (Peak: {peakDlMbps:0.00} Mbps, {dlBytes / (1024.0 * 1024.0):0.0} MB)");

            // Phase 3: Upload (65% -> 100%)
            var ulStreams = standardProfile ? 4 : 3;
            var ulDurationSec = standardProfile ? 7.5 : 4.5;
            var (ulMbps, peakUlMbps, ulBytes) = await MeasureUploadAsync(
                client, ulStreams, ulDurationSec, pingMs, jitterMs, dlMbps, ct);
            result.UploadMbps = ulMbps;
            result.PeakUploadMbps = peakUlMbps;
            result.UploadedBytes = ulBytes;
            LogReceived?.Invoke($"[SPEEDTEST] Upload: {ulMbps:0.00} Mbps (Peak: {peakUlMbps:0.00} Mbps, {ulBytes / (1024.0 * 1024.0):0.0} MB)");

            Emit(new SpeedTestProgress
            {
                Phase = "upload",
                Percent = 100,
                PingMs = pingMs,
                JitterMs = jitterMs,
                DownloadMbps = dlMbps,
                UploadMbps = ulMbps,
                InstantMbps = ulMbps,
                AvgMbps = ulMbps,
                StatusText = $"Done — {dlMbps:0.0} Mbps Down · {ulMbps:0.0} Mbps Up · {pingMs:0.0} ms Ping"
            });

            Completed?.Invoke(result);
        }
        catch (OperationCanceledException)
        {
            result.Cancelled = true;
            LogReceived?.Invoke("[SPEEDTEST] Test cancelled by user.");
            Completed?.Invoke(result);
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex.Message;
            LogReceived?.Invoke($"[SPEEDTEST ERROR] {ex.Message}");
            Completed?.Invoke(result);
        }
    }

    private void Emit(SpeedTestProgress p) => ProgressChanged?.Invoke(p);

    private static async Task<SpeedTestMeta> FetchMetaAsync(HttpClient client, CancellationToken ct)
    {
        var meta = new SpeedTestMeta();

        // 1. Coba Cloudflare /meta dengan timeout singkat (4 detik)
        try
        {
            using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            reqCts.CancelAfter(MetaRequestTimeout);

            using var req = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/meta");
            req.Headers.Referrer = new Uri($"{BaseUrl}/");
            req.Headers.TryAddWithoutValidation("Origin", BaseUrl);
            using var resp = await client.SendAsync(req, reqCts.Token);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync(reqCts.Token);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("clientIp", out var ipEl) && ipEl.GetString() is { Length: > 0 } ip)
                    meta.ClientIp = ip;
                if (root.TryGetProperty("asOrganization", out var ispEl) && ispEl.GetString() is { Length: > 0 } isp)
                    meta.Isp = isp;

                var city = root.TryGetProperty("city", out var cityEl) ? cityEl.GetString() : null;
                var country = root.TryGetProperty("country", out var countryEl) ? countryEl.GetString() : null;
                var colo = root.TryGetProperty("colo", out var coloEl) ? coloEl.GetString() : null;

                var locParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(city)) locParts.Add(city);
                if (!string.IsNullOrWhiteSpace(country)) locParts.Add(country);
                if (locParts.Count > 0)
                    meta.Location = string.Join(", ", locParts);

                if (!string.IsNullOrWhiteSpace(colo))
                    meta.ServerColo = $"Cloudflare ({colo})";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Lanjut ke fallback trace & geo
        }

        // 2. Fallback: Cloudflare /cdn-cgi/trace (andal untuk IP + Edge Colo + Country)
        if (meta.ClientIp == "—" || meta.ServerColo == "Cloudflare Edge")
        {
            try
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(MetaRequestTimeout);

                using var resp = await client.GetAsync($"{BaseUrl}/cdn-cgi/trace", reqCts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    var text = await resp.Content.ReadAsStringAsync(reqCts.Token);
                    foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        var key = line[..idx].Trim();
                        var val = line[(idx + 1)..].Trim();
                        if (string.IsNullOrEmpty(val)) continue;

                        if (key == "ip" && meta.ClientIp == "—")
                            meta.ClientIp = val;
                        else if (key == "colo" && meta.ServerColo == "Cloudflare Edge")
                            meta.ServerColo = $"Cloudflare ({val})";
                        else if (key == "loc" && meta.Location == "—")
                            meta.Location = val;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch { }
        }

        // 3. Fallback untuk ISP + City/Country via ipinfo.io/json
        if (meta.Isp == "—" || meta.Location == "—" || meta.Location.Length <= 2)
        {
            try
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(MetaRequestTimeout);

                using var resp = await client.GetAsync("https://ipinfo.io/json", reqCts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(reqCts.Token);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    if (meta.ClientIp == "—" && root.TryGetProperty("ip", out var ipEl) && ipEl.GetString() is { Length: > 0 } ip)
                        meta.ClientIp = ip;
                    if (meta.Isp == "—" && root.TryGetProperty("org", out var orgEl) && orgEl.GetString() is { Length: > 0 } org)
                        meta.Isp = org;

                    var city = root.TryGetProperty("city", out var cityEl) ? cityEl.GetString() : null;
                    var region = root.TryGetProperty("region", out var regEl) ? regEl.GetString() : null;
                    var country = root.TryGetProperty("country", out var cntEl) ? cntEl.GetString() : null;

                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(city)) parts.Add(city);
                    if (!string.IsNullOrWhiteSpace(region) && !string.Equals(region, city, StringComparison.OrdinalIgnoreCase)) parts.Add(region);
                    if (!string.IsNullOrWhiteSpace(country)) parts.Add(country);
                    if (parts.Count > 0)
                        meta.Location = string.Join(", ", parts);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch { }
        }

        return meta;
    }

    private async Task<(double PingMs, double JitterMs)> MeasurePingAsync(HttpClient client, int samples, CancellationToken ct)
    {
        // Warm-up koneksi TLS/TCP
        using (var warm = await client.GetAsync($"{BaseUrl}/__down?bytes=0", HttpCompletionOption.ResponseHeadersRead, ct))
        {
            warm.EnsureSuccessStatusCode();
        }

        var rtts = new List<double>(samples);
        for (int i = 0; i < samples; i++)
        {
            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            using var resp = await client.GetAsync($"{BaseUrl}/__down?bytes=0&r={i}", HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            sw.Stop();

            var ms = sw.Elapsed.TotalMilliseconds;
            rtts.Add(ms);

            var avg = rtts.Average();
            var jitter = ComputeJitter(rtts);
            var pct = 5.0 + ((i + 1.0) / samples) * 15.0;

            Emit(new SpeedTestProgress
            {
                Phase = "ping",
                Percent = pct,
                PingMs = avg,
                JitterMs = jitter,
                StatusText = $"Measuring latency ({i + 1}/{samples}) — {ms:0.0} ms"
            });
        }

        // Hitung jitter kronologis sebelum sorting untuk trimmed-mean ping
        var finalJitter = ComputeJitter(rtts);
        var sorted = new List<double>(rtts);
        sorted.Sort();
        double finalPing = sorted.Count >= 4
            ? sorted.Skip(1).Take(sorted.Count - 2).Average()
            : sorted.Average();

        return (finalPing, finalJitter);
    }

    private static double ComputeJitter(List<double> samples)
    {
        if (samples.Count < 2) return 0;
        double sumDiff = 0;
        for (int i = 1; i < samples.Count; i++)
            sumDiff += Math.Abs(samples[i] - samples[i - 1]);
        return sumDiff / (samples.Count - 1);
    }

    private async Task<(double AvgMbps, double PeakMbps, long TotalBytes)> MeasureDownloadAsync(
        HttpClient client,
        int streamCount,
        double durationSec,
        double pingMs,
        double jitterMs,
        CancellationToken ct)
    {
        const long chunkRequestBytes = 25_000_000;
        long totalBytes = 0;
        double peakMbps = 0;
        Exception? lastWorkerError = null;

        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        phaseCts.CancelAfter(TimeSpan.FromSeconds(durationSec));
        var phaseToken = phaseCts.Token;

        var sw = Stopwatch.StartNew();
        var samples = new Queue<(double TimeSec, long Bytes)>();
        samples.Enqueue((0, 0));

        var workers = new List<Task>(streamCount);
        for (int s = 0; s < streamCount; s++)
        {
            var streamId = s;
            workers.Add(Task.Run(async () =>
            {
                var buf = new byte[65536];
                while (!phaseToken.IsCancellationRequested)
                {
                    try
                    {
                        using var resp = await client.GetAsync(
                            $"{BaseUrl}/__down?bytes={chunkRequestBytes}&s={streamId}&t={Environment.TickCount64}",
                            HttpCompletionOption.ResponseHeadersRead,
                            phaseToken);
                        resp.EnsureSuccessStatusCode();

                        await using var stream = await resp.Content.ReadAsStreamAsync(phaseToken);
                        while (true)
                        {
                            var read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), phaseToken);
                            if (read <= 0) break;
                            Interlocked.Add(ref totalBytes, read);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // Toleransi reset koneksi sementara pada satu stream agar stream lain tetap berjalan
                        Volatile.Write(ref lastWorkerError, ex);
                        break;
                    }
                }
            }, CancellationToken.None));
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(120));
        try
        {
            while (await timer.WaitForNextTickAsync(phaseToken))
            {
                if (workers.All(w => w.IsCompleted))
                    break;

                var nowSec = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
                var bytesNow = Interlocked.Read(ref totalBytes);
                var avgMbps = (bytesNow * 8.0) / 1_000_000.0 / nowSec;

                samples.Enqueue((nowSec, bytesNow));
                while (samples.Count > 1 && nowSec - samples.Peek().TimeSec > 1.0)
                    samples.Dequeue();

                var instMbps = avgMbps;
                if (samples.Count > 0)
                {
                    var (oldT, oldB) = samples.Peek();
                    var win = nowSec - oldT;
                    if (win >= 0.15)
                        instMbps = (Math.Max(0, bytesNow - oldB) * 8.0) / 1_000_000.0 / win;
                }

                if (instMbps > peakMbps) peakMbps = instMbps;

                var frac = Math.Clamp(nowSec / durationSec, 0, 1);
                var pct = 20.0 + frac * 45.0;

                Emit(new SpeedTestProgress
                {
                    Phase = "download",
                    Percent = pct,
                    PingMs = pingMs,
                    JitterMs = jitterMs,
                    DownloadMbps = instMbps,
                    InstantMbps = instMbps,
                    AvgMbps = avgMbps,
                    StatusText = $"Testing Download ({streamCount} streams) — {instMbps:0.0} Mbps"
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Durasi fase selesai atau dibatalkan user
        }
        finally
        {
            phaseCts.Cancel();
            // Pastikan seluruh worker selesai sebelum keluar dari blok using HttpClient
            try { await Task.WhenAll(workers); } catch { }
        }

        ct.ThrowIfCancellationRequested();

        var elapsed = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
        var finalBytes = Interlocked.Read(ref totalBytes);
        if (finalBytes == 0 && lastWorkerError is not null)
            throw new HttpRequestException($"Download test failed: {lastWorkerError.Message}", lastWorkerError);

        var finalMbps = (finalBytes * 8.0) / 1_000_000.0 / elapsed;
        peakMbps = Math.Max(peakMbps, finalMbps);

        return (finalMbps, peakMbps, finalBytes);
    }

    private async Task<(double AvgMbps, double PeakMbps, long TotalBytes)> MeasureUploadAsync(
        HttpClient client,
        int streamCount,
        double durationSec,
        double pingMs,
        double jitterMs,
        double dlMbps,
        CancellationToken ct)
    {
        // Ramp-up ukuran payload secara bertahap agar buffer kirim TCP lokal tidak membiaskan kecepatan koneksi lambat
        int[] payloadSteps = [256 * 1024, 1024 * 1024, 2 * 1024 * 1024, 4 * 1024 * 1024];
        const double warmupSec = 0.6;

        var payloadBuffer = new byte[65536];
        Random.Shared.NextBytes(payloadBuffer);

        long totalBytes = 0;
        double peakMbps = 0;
        double? steadyStartSec = null;
        long steadyStartBytes = 0;
        Exception? lastWorkerError = null;

        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        phaseCts.CancelAfter(TimeSpan.FromSeconds(durationSec));
        var phaseToken = phaseCts.Token;

        var sw = Stopwatch.StartNew();
        var samples = new Queue<(double TimeSec, long Bytes)>();
        samples.Enqueue((0, 0));

        var workers = new List<Task>(streamCount);
        for (int s = 0; s < streamCount; s++)
        {
            workers.Add(Task.Run(async () =>
            {
                int stepIdx = 0;
                while (!phaseToken.IsCancellationRequested)
                {
                    try
                    {
                        var payloadLen = payloadSteps[Math.Min(stepIdx, payloadSteps.Length - 1)];
                        stepIdx++;

                        using var content = new StreamingUploadContent(
                            payloadBuffer,
                            payloadLen,
                            written => Interlocked.Add(ref totalBytes, written),
                            phaseToken);
                        using var resp = await client.PostAsync($"{BaseUrl}/__up", content, phaseToken);
                        resp.EnsureSuccessStatusCode();
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        Volatile.Write(ref lastWorkerError, ex);
                        break;
                    }
                }
            }, CancellationToken.None));
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(120));
        try
        {
            while (await timer.WaitForNextTickAsync(phaseToken))
            {
                if (workers.All(w => w.IsCompleted))
                    break;

                var nowSec = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
                var bytesNow = Interlocked.Read(ref totalBytes);

                if (steadyStartSec is null && nowSec >= warmupSec)
                {
                    steadyStartSec = nowSec;
                    steadyStartBytes = bytesNow;
                }

                double avgMbps;
                if (steadyStartSec.HasValue && nowSec - steadyStartSec.Value >= 0.25)
                {
                    avgMbps = (Math.Max(0, bytesNow - steadyStartBytes) * 8.0) / 1_000_000.0 / (nowSec - steadyStartSec.Value);
                }
                else
                {
                    avgMbps = (bytesNow * 8.0) / 1_000_000.0 / nowSec;
                }

                samples.Enqueue((nowSec, bytesNow));
                while (samples.Count > 1 && nowSec - samples.Peek().TimeSec > 1.0)
                    samples.Dequeue();

                var instMbps = avgMbps;
                if (samples.Count > 0)
                {
                    var (oldT, oldB) = samples.Peek();
                    var win = nowSec - oldT;
                    if (win >= 0.15)
                        instMbps = (Math.Max(0, bytesNow - oldB) * 8.0) / 1_000_000.0 / win;
                }

                if (nowSec >= warmupSec && instMbps > peakMbps)
                    peakMbps = instMbps;

                var frac = Math.Clamp(nowSec / durationSec, 0, 1);
                var pct = 65.0 + frac * 34.0;

                Emit(new SpeedTestProgress
                {
                    Phase = "upload",
                    Percent = pct,
                    PingMs = pingMs,
                    JitterMs = jitterMs,
                    DownloadMbps = dlMbps,
                    UploadMbps = instMbps,
                    InstantMbps = instMbps,
                    AvgMbps = avgMbps,
                    StatusText = $"Testing Upload ({streamCount} streams) — {instMbps:0.0} Mbps"
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Durasi fase selesai atau dibatalkan user
        }
        finally
        {
            phaseCts.Cancel();
            try { await Task.WhenAll(workers); } catch { }
        }

        ct.ThrowIfCancellationRequested();

        var elapsed = Math.Max(sw.Elapsed.TotalSeconds, 0.05);
        var finalBytes = Interlocked.Read(ref totalBytes);
        if (finalBytes == 0 && lastWorkerError is not null)
            throw new HttpRequestException($"Upload test failed: {lastWorkerError.Message}", lastWorkerError);

        double finalMbps;
        if (steadyStartSec.HasValue && elapsed - steadyStartSec.Value >= 0.5 && finalBytes >= steadyStartBytes)
        {
            finalMbps = ((finalBytes - steadyStartBytes) * 8.0) / 1_000_000.0 / (elapsed - steadyStartSec.Value);
        }
        else
        {
            finalMbps = (finalBytes * 8.0) / 1_000_000.0 / elapsed;
        }
        peakMbps = Math.Max(peakMbps, finalMbps);

        return (finalMbps, peakMbps, finalBytes);
    }

    private sealed class StreamingUploadContent : HttpContent
    {
        private readonly byte[] _chunk;
        private readonly int _totalLength;
        private readonly Action<int> _onBytesWritten;
        private readonly CancellationToken _ct;

        public StreamingUploadContent(byte[] chunk, int totalLength, Action<int> onBytesWritten, CancellationToken ct)
        {
            _chunk = chunk;
            _totalLength = totalLength;
            _onBytesWritten = onBytesWritten;
            _ct = ct;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            int remaining = _totalLength;
            while (remaining > 0)
            {
                _ct.ThrowIfCancellationRequested();
                int toWrite = Math.Min(remaining, _chunk.Length);
                await stream.WriteAsync(_chunk.AsMemory(0, toWrite), _ct);
                remaining -= toWrite;
                _onBytesWritten(toWrite);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _totalLength;
            return true;
        }
    }
}
