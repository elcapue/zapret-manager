using System.Net;
using System.Text;
using ZapretManager.App.Services;

namespace ZapretManager.Tests;

public sealed class CloudflareSpeedTestTests
{
    [Fact]
    public async Task RunAsync_GrowsSampleSizeAndReportsThe90thPercentile()
    {
        var clock = new TestClock();
        var uploads = 0;
        var downloadSamples = 0;
        using var handler = new TestHandler(async (request, token) =>
        {
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/__up", request.RequestUri!.AbsolutePath);
                Assert.Equal("application/octet-stream", request.Content!.Headers.ContentType!.MediaType);
                Assert.Equal(100_000, request.Content.Headers.ContentLength);
                using var buffer = new MemoryStream();
                await request.Content.CopyToAsync(buffer, token);
                Assert.Equal(100_000, buffer.Length);
                clock.Advance(++uploads switch { 1 => 1000, 8 => 2000, _ => 1250 });
                return Response([]);
            }

            var uri = request.RequestUri!;
            Assert.Equal("speed.cloudflare.com", uri.Host);
            Assert.Equal("/__down", uri.AbsolutePath);
            if (uri.Query == "?bytes=0")
            {
                clock.Advance(20);
                return Response([], "cfSpeedEdge;dur=2, cfSpeedWorker;dur=3");
            }

            if (uri.Query == "?bytes=100000")
            {
                clock.Advance(5);
                return Response(new byte[100_000]);
            }

            downloadSamples++;
            Assert.Equal("?bytes=1000000", uri.Query);
            clock.Advance(downloadSamples == 8 ? 2000 : 1050);
            return Response(new byte[1_000_000], "cfL4;desc=\"ignored\", cfReqDur;dur=50");
        });
        using var http = new HttpClient(handler);
        var phases = new RecordingProgress();

        var result = await new CloudflareSpeedTest(http, clock).RunAsync(phases, CancellationToken.None);

        Assert.Equal([SpeedTestPhase.Latency, SpeedTestPhase.Download, SpeedTestPhase.Upload], phases.Phases);
        Assert.Equal(15, result.LatencyMilliseconds);
        Assert.Equal(8, result.DownloadMbps);
        Assert.Equal(0.688, result.UploadMbps, precision: 3);
        Assert.Equal(47, handler.RequestCount);
    }

    [Fact]
    public async Task RunAsync_WhenDownloadIsTruncated_RejectsMeasurement()
    {
        using var handler = new TestHandler((request, _) => Task.FromResult(
            request.RequestUri!.Query == "?bytes=0" ? Response([]) : Response(Encoding.ASCII.GetBytes("truncated"))));
        using var http = new HttpClient(handler);
        var phase = new RecordingProgress();

        await Assert.ThrowsAsync<IOException>(() => new CloudflareSpeedTest(http).RunAsync(phase, CancellationToken.None));

        Assert.Equal([SpeedTestPhase.Latency, SpeedTestPhase.Download], phase.Phases);
    }

    [Fact]
    public async Task RunAsync_WhenCancelled_AbortsRequest()
    {
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new TestHandler(async (_, token) =>
        {
            connected.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response([]);
        });
        using var http = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();

        var run = new CloudflareSpeedTest(http).RunAsync(new RecordingProgress(), cancellation.Token);
        await connected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    private static HttpResponseMessage Response(byte[] bytes, string serverTiming = "")
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Headers.TryAddWithoutValidation("Server-Timing", serverTiming);
        return response;
    }

    private sealed class TestClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _timestamp;
        public void Advance(long milliseconds) => _timestamp += milliseconds;
    }

    private sealed class RecordingProgress : IProgress<SpeedTestPhase>
    {
        public List<SpeedTestPhase> Phases { get; } = [];

        public void Report(SpeedTestPhase value) => Phases.Add(value);
    }

    private sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return send(request, cancellationToken);
        }
    }
}
