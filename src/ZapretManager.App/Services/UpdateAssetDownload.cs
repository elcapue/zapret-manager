using System.Diagnostics;

namespace ZapretManager.App.Services;

public enum UpdatePreparationStage
{
    Downloading,
    Verifying,
    Extracting
}

public sealed record UpdatePreparationProgress(
    UpdatePreparationStage Stage, long DownloadedBytes = 0, long? TotalBytes = null);

internal static class UpdateAssetDownload
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(200);

    public static async Task SaveAsync(
        HttpClient client, string url, string path, IProgress<UpdatePreparationProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new(UpdatePreparationStage.Downloading));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            timeout.CancelAfter(ReadTimeout);
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 64 * 1024, useAsync: true);
            var buffer = new byte[64 * 1024];
            long downloaded = 0;
            var sinceReport = Stopwatch.StartNew();
            progress?.Report(new(UpdatePreparationStage.Downloading, downloaded, total));

            while (true)
            {
                timeout.CancelAfter(ReadTimeout);
                var count = await source.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                downloaded += count;
                if (sinceReport.Elapsed >= ReportInterval)
                {
                    progress?.Report(new(UpdatePreparationStage.Downloading, downloaded, total));
                    sinceReport.Restart();
                }
            }

            if (total.HasValue && downloaded != total.Value)
            {
                throw new IOException("Скачивание прервалось. Файл получен не полностью.");
            }

            progress?.Report(new(UpdatePreparationStage.Downloading, downloaded, total));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Сервер не ответил или перестал передавать файл. Попробуйте ещё раз.");
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
