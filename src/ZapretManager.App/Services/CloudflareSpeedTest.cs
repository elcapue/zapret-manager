using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace ZapretManager.App.Services;

internal enum SpeedTestPhase
{
    Latency,
    Download,
    Upload
}

internal sealed record SpeedTestResult(
    double LatencyMilliseconds, double DownloadMbps, double UploadMbps, string? ServerName = null);

internal sealed class CloudflareSpeedTest(HttpClient client, TimeProvider? clock = null)
{
    private const string DownloadUrl = "https://speed.cloudflare.com/__down?bytes=";
    private const string UploadUrl = "https://speed.cloudflare.com/__up";
    private static readonly (int Bytes, int Count)[] DownloadSamples =
        [(100_000, 10), (1_000_000, 8), (10_000_000, 6), (25_000_000, 4), (100_000_000, 3), (250_000_000, 2)];
    private static readonly (int Bytes, int Count)[] UploadSamples =
        [(100_000, 8), (1_000_000, 6), (10_000_000, 4), (25_000_000, 4), (50_000_000, 3)];
    private static readonly Regex ServerDurations = new(
        @"(?:^|,)\s*(cfReq(?:uest)?Dur(?:ation)?|cfSpeed[A-Za-z]*)\s*;\s*dur=([0-9]+(?:\.[0-9]+)?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TargetSampleTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MinimumSampleTime = TimeSpan.FromMilliseconds(10);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestPhase> progress, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var token = deadline.Token;

        progress.Report(SpeedTestPhase.Latency);
        // Прогрев соединения отделяет установку HTTPS от оценки задержки запросов.
        await DownloadAsync(0, token).ConfigureAwait(false);
        var latency = new double[20];
        for (var i = 0; i < latency.Length; i++)
        {
            latency[i] = (await DownloadAsync(0, token).ConfigureAwait(false)).TotalMilliseconds;
        }

        progress.Report(SpeedTestPhase.Download);
        var download = await MeasureBandwidthAsync(DownloadSamples, DownloadAsync, token).ConfigureAwait(false);

        progress.Report(SpeedTestPhase.Upload);
        var upload = await MeasureBandwidthAsync(UploadSamples, UploadAsync, token).ConfigureAwait(false);
        return new SpeedTestResult(Percentile(latency, 0.5), download, upload);
    }

    private static async Task<double> MeasureBandwidthAsync(
        IReadOnlyList<(int Bytes, int Count)> batches,
        Func<int, CancellationToken, Task<TimeSpan>> measure,
        CancellationToken cancellationToken)
    {
        var samples = new List<double>();
        foreach (var (bytes, count) in batches)
        {
            var shortestSample = TimeSpan.MaxValue;
            for (var index = 0; index < count; index++)
            {
                var elapsed = await measure(bytes, cancellationToken).ConfigureAwait(false);
                if (elapsed > TimeSpan.Zero && elapsed < shortestSample)
                {
                    shortestSample = elapsed;
                }

                if (elapsed >= MinimumSampleTime)
                {
                    samples.Add(bytes * 8d / elapsed.TotalSeconds / 1_000_000d);
                }
            }

            if (shortestSample != TimeSpan.MaxValue && shortestSample >= TargetSampleTime)
            {
                break;
            }
        }

        if (samples.Count == 0)
        {
            throw new IOException("Cloudflare не вернул ни одного пригодного замера.");
        }

        return Percentile(samples.ToArray(), 0.9);
    }

    private static double Percentile(double[] samples, double percentile)
    {
        Array.Sort(samples);
        var rank = percentile * (samples.Length - 1);
        var lower = (int)rank;
        return samples[lower] + (samples[(int)Math.Ceiling(rank)] - samples[lower]) * (rank - lower);
    }

    private async Task<TimeSpan> DownloadAsync(int bytes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DownloadUrl + bytes);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        request.Headers.AcceptEncoding.ParseAdd("identity");

        using var timeout = CreateRequestTimeout(cancellationToken);
        var started = _clock.GetTimestamp();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        var untilHeaders = _clock.GetElapsedTime(started);
        response.EnsureSuccessStatusCode();

        using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, bytes - total + 1)), timeout.Token)
                .ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > bytes)
                {
                    break;
                }
            }

            if (total != bytes)
            {
                throw new IOException("Cloudflare вернул неполные или неожиданные данные.");
            }

            return _clock.GetElapsedTime(started) - GetServerTime(response, untilHeaders);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<TimeSpan> UploadAsync(int bytes, CancellationToken cancellationToken)
    {
        var content = new TestDataContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var request = new HttpRequestMessage(HttpMethod.Post, UploadUrl) { Content = content };
        using var timeout = CreateRequestTimeout(cancellationToken);
        var started = _clock.GetTimestamp();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return _clock.GetElapsedTime(started);
    }

    private static TimeSpan GetServerTime(HttpResponseMessage response, TimeSpan untilHeaders)
    {
        if (!response.Headers.TryGetValues("Server-Timing", out var values))
        {
            return TimeSpan.Zero;
        }

        var serverTime = 0d;
        foreach (Match match in ServerDurations.Matches(string.Join(",", values)))
        {
            if (!double.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var milliseconds)
                || !double.IsFinite(milliseconds) || milliseconds <= 0.01)
            {
                continue;
            }

            if (!match.Groups[1].Value.StartsWith("cfSpeed", StringComparison.OrdinalIgnoreCase))
            {
                serverTime = milliseconds;
                break;
            }

            serverTime += milliseconds;
        }

        return TimeSpan.FromMilliseconds(Math.Min(serverTime, untilHeaders.TotalMilliseconds));
    }

    private static CancellationTokenSource CreateRequestTimeout(CancellationToken cancellationToken)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        return timeout;
    }

    private sealed class TestDataContent(int bytes) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = bytes;
            return true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var buffer = new byte[64 * 1024];
            Random.Shared.NextBytes(buffer);
            for (var remaining = bytes; remaining > 0; remaining -= buffer.Length)
            {
                await stream.WriteAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
