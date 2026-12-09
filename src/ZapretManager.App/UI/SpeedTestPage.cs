using ZapretManager.App.Services;

namespace ZapretManager.App.UI;

internal sealed class SpeedTestPage : UserControl
{
    private readonly Func<IProgress<SpeedTestPhase>, CancellationToken, Task<SpeedTestResult>> _runTest;
    private readonly Label _latency;
    private readonly Label _download;
    private readonly Label _upload;
    private readonly Label _status;
    private readonly Button _action;
    private CancellationTokenSource? _activeTest;

    public SpeedTestPage(Func<IProgress<SpeedTestPhase>, CancellationToken, Task<SpeedTestResult>>? runTest = null)
    {
        _runTest = runTest ?? RunCloudflareTestAsync;
        Name = "SpeedTestContent";
        TabStop = false;
        BackColor = UiTheme.Surface;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 3,
            RowCount = 5,
            TabStop = false
        };
        for (var i = 0; i < 3; i++)
        {
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3F));
        }

        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

        AddFullRow(layout, CreateLabel("SpeedTestProvider", "Сервер замера — Cloudflare", 9F, UiTheme.MutedText), 0);
        layout.Controls.Add(CreateLabel("LatencyTitle", "Задержка", 9F, UiTheme.MutedText), 0, 1);
        layout.Controls.Add(CreateLabel("DownloadTitle", "Скачивание", 9F, UiTheme.MutedText), 1, 1);
        layout.Controls.Add(CreateLabel("UploadTitle", "Отдача", 9F, UiTheme.MutedText), 2, 1);
        _latency = CreateLabel("SpeedTestLatency", "—", 13F, UiTheme.Text);
        _download = CreateLabel("SpeedTestDownload", "—", 13F, UiTheme.Text);
        _upload = CreateLabel("SpeedTestUpload", "—", 13F, UiTheme.Text);
        layout.Controls.Add(_latency, 0, 2);
        layout.Controls.Add(_download, 1, 2);
        layout.Controls.Add(_upload, 2, 2);

        _status = CreateLabel("SpeedTestStatus", "Расход трафика — до 125 МБ за тест.", 9F, UiTheme.MutedText);
        AddFullRow(layout, _status, 3);

        _action = new ThemedButton
        {
            Name = "SpeedTestAction",
            Text = "Начать тест",
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Cursor = Cursors.Hand
        };
        UiTheme.StyleButton(_action, UiButtonKind.Primary);
        _action.Click += async (_, _) => await RunOrCancelAsync();
        AddFullRow(layout, _action, 4);
        Controls.Add(layout);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            _activeTest?.Cancel();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _activeTest?.Cancel();
        }

        base.Dispose(disposing);
    }

    private async Task RunOrCancelAsync()
    {
        if (_activeTest is { } activeTest)
        {
            _action.Enabled = false;
            activeTest.Cancel();
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _activeTest = cancellation;
        _action.Text = "Остановить";
        _latency.Text = _download.Text = _upload.Text = "—";
        var progress = new Progress<SpeedTestPhase>(phase =>
        {
            if (!IsDisposed && ReferenceEquals(_activeTest, cancellation) && !cancellation.IsCancellationRequested)
            {
                _status.Text = phase switch
                {
                    SpeedTestPhase.Download => "Измеряем скорость скачивания…",
                    SpeedTestPhase.Upload => "Измеряем скорость отдачи…",
                    _ => "Измеряем задержку…"
                };
            }
        });

        try
        {
            var result = await _runTest(progress, cancellation.Token);
            if (!IsDisposed)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                _latency.Text = $"{result.LatencyMilliseconds:F0} мс";
                _download.Text = $"{result.DownloadMbps:F1} Мбит/с";
                _upload.Text = $"{result.UploadMbps:F1} Мбит/с";
                _status.Text = "Тест завершён.";
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            SetStatus("Тест остановлен.");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Cloudflare не ответил вовремя. Повторите тест.");
        }
        catch (HttpRequestException ex)
        {
            SetStatus(ex.StatusCode is { } code
                ? $"Cloudflare вернул ошибку HTTP {(int)code}."
                : "Не удалось подключиться к Cloudflare.");
        }
        catch (IOException)
        {
            SetStatus("Передача данных прервалась. Повторите тест.");
        }
        finally
        {
            _activeTest = null;
            if (!IsDisposed)
            {
                _action.Text = "Начать тест";
                _action.Enabled = true;
            }
        }
    }

    private void SetStatus(string text)
    {
        if (!IsDisposed)
        {
            _status.Text = text;
        }
    }

    private static async Task<SpeedTestResult> RunCloudflareTestAsync(
        IProgress<SpeedTestPhase> progress, CancellationToken cancellationToken)
    {
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ZapretManager");
        return await new CloudflareSpeedTest(client).RunAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    private static Label CreateLabel(string name, string text, float size, Color color)
    {
        var label = new Label
        {
            Name = name,
            Text = text,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft
        };
        UiTheme.StyleLabel(label, color, size);
        return label;
    }

    private static void AddFullRow(TableLayoutPanel layout, Control control, int row)
    {
        layout.Controls.Add(control, 0, row);
        layout.SetColumnSpan(control, 3);
    }
}
