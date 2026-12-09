using System.Net;
using System.Text;
using ZapretManager.App.Services;

namespace ZapretManager.Tests;

public sealed class CloudflareSpeedTestTests
{
    [Fact]
    public async Task RunAsync_MeasuresLatencyDownloadAndUploadInOrder()
    {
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
                await Task.Delay(TimeSpan.FromMilliseconds(1050), token);
                return Response([]);
            }

            var uri = request.RequestUri!;
            Assert.Equal("speed.cloudflare.com", uri.Host);
            Assert.Equal("/__down", uri.AbsolutePath);
            if (uri.Query == "?bytes=0")
            {
                return Response([]);
            }

            Assert.Equal("?bytes=100000", uri.Query);
            await Task.Delay(TimeSpan.FromMilliseconds(1050), token);
            return Response(new byte[100_000]);
        });
        using var http = new HttpClient(handler);
        var phases = new RecordingProgress();

        var result = await new CloudflareSpeedTest(http).RunAsync(phases, CancellationToken.None);

        Assert.Equal([SpeedTestPhase.Latency, SpeedTestPhase.Download, SpeedTestPhase.Upload], phases.Phases);
        Assert.True(result.LatencyMilliseconds >= 0);
        Assert.InRange(result.DownloadMbps, double.Epsilon, 1);
        Assert.InRange(result.UploadMbps, double.Epsilon, 1);
        Assert.Equal(8, handler.RequestCount);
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

    private static HttpResponseMessage Response(byte[] bytes) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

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
