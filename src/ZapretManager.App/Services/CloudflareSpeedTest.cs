using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace ZapretManager.App.Services;

internal enum SpeedTestPhase
{
    Latency,
    Download,
    Upload
}

internal sealed record SpeedTestResult(double LatencyMilliseconds, double DownloadMbps, double UploadMbps);

internal sealed class CloudflareSpeedTest(HttpClient client)
{
    private const string DownloadUrl = "https://speed.cloudflare.com/__down?bytes=";
    private const string UploadUrl = "https://speed.cloudflare.com/__up";
    private static readonly int[] TransferSizes = [100_000, 1_000_000, 10_000_000, 50_000_000];
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TargetSampleTime = TimeSpan.FromSeconds(1);

    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestPhase> progress, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(1));
        var token = deadline.Token;

        progress.Report(SpeedTestPhase.Latency);
        // Прогрев соединения отделяет установку HTTPS от оценки задержки запросов.
        await DownloadAsync(0, token).ConfigureAwait(false);
        var latency = new double[5];
        for (var i = 0; i < latency.Length; i++)
        {
            latency[i] = (await DownloadAsync(0, token).ConfigureAwait(false)).TotalMilliseconds;
        }

        Array.Sort(latency);
        progress.Report(SpeedTestPhase.Download);
        var download = await MeasureBandwidthAsync(DownloadAsync, token).ConfigureAwait(false);

        progress.Report(SpeedTestPhase.Upload);
        var upload = await MeasureBandwidthAsync(UploadAsync, token).ConfigureAwait(false);
        return new SpeedTestResult(latency[latency.Length / 2], download, upload);
    }

    private static async Task<double> MeasureBandwidthAsync(
        Func<int, CancellationToken, Task<TimeSpan>> measure,
        CancellationToken cancellationToken)
    {
        var speed = 0d;
        foreach (var bytes in TransferSizes)
        {
            var elapsed = await measure(bytes, cancellationToken).ConfigureAwait(false);
            speed = bytes * 8d / Math.Max(elapsed.TotalSeconds, 0.001) / 1_000_000d;
            if (elapsed >= TargetSampleTime)
            {
                break;
            }
        }

        return speed;
    }

    private async Task<TimeSpan> DownloadAsync(int bytes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DownloadUrl + bytes);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        request.Headers.AcceptEncoding.ParseAdd("identity");

        using var timeout = CreateRequestTimeout(cancellationToken);
        var time = Stopwatch.StartNew();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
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

            return time.Elapsed;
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
        var time = Stopwatch.StartNew();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return time.Elapsed;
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
