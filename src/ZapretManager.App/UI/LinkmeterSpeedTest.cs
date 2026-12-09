using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using ZapretManager.App.Services;

namespace ZapretManager.App.UI;

internal sealed class LinkmeterSpeedTest(Control owner)
{
    private const string TestPage = "https://speedtest.zapret-manager.invalid/";
    private const string TestHtml = """
        <!doctype html>
        <meta charset="utf-8">
        <script>
        const send = message => window.chrome.webview.postMessage(message);
        window.addEventListener("load", () => {
            if (!window.LinkmeterClient) {
                send({ type: "error" });
                return;
            }

            const client = new LinkmeterClient({ autoStart: true, locale: "ru" });
            client.on("status-change", ({ code }) => send({ type: "phase", phase: code }));
            client.on("error", () => send({ type: "error" }));
            client.on("finished", ({ status, report }) => {
                if (status !== "completed" || !report) {
                    send({ type: "error" });
                    return;
                }

                send({
                    type: "result",
                    latency: report.rttMs,
                    download: report.rxMbps,
                    upload: report.txMbps,
                    server: report.serverName
                });
            });
        });
        </script>
        <script src="https://api.linkmeter.net/linkmeter-client.js"></script>
        """;

    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestPhase> progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));

        using var view = new WebView2 { Size = new Size(1, 1), TabStop = false, AllowExternalDrop = false };
        owner.Controls.Add(view);
        view.SendToBack();
        try
        {
            var profile = Path.Combine(RuntimeLayout.ForDirectory(AppContext.BaseDirectory).TempDirectory, "webview2");
            LocateBundledLoader();
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile).WaitAsync(timeout.Token);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(timeout.Token);
            var browser = view.CoreWebView2;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.NavigationStarting += (_, args) => args.Cancel = args.Uri != TestPage;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.DownloadStarting += (_, args) => args.Cancel = true;
            browser.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            browser.AddWebResourceRequestedFilter(TestPage, CoreWebView2WebResourceContext.Document,
                CoreWebView2WebResourceRequestSourceKinds.Document);
            browser.WebResourceRequested += (_, args) =>
            {
                var html = new MemoryStream(Encoding.UTF8.GetBytes(TestHtml), writable: false);
                args.Response = environment.CreateWebResourceResponse(html, 200, "OK", "Content-Type: text/html; charset=utf-8");
            };

            var result = new TaskCompletionSource<SpeedTestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            browser.WebMessageReceived += (_, args) =>
            {
                if (args.Source == TestPage)
                {
                    Receive(args.WebMessageAsJson, progress, result);
                }
            };
            browser.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    result.TrySetException(new HttpRequestException("Не удалось открыть тест Линкметра."));
                }
            };
            browser.ProcessFailed += (_, _) => result.TrySetException(new IOException("Линкметр прервал замер."));
            browser.Navigate(TestPage);
            return await result.Task.WaitAsync(timeout.Token);
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            throw new InvalidOperationException("Для Линкметра нужен Microsoft Edge WebView2 Runtime.", ex);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or DllNotFoundException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Не удалось запустить WebView2 для Линкметра.", ex);
        }
    }

    private static void LocateBundledLoader()
    {
        // The single-file bundle extracts the loader under its NuGet runtime path.
        if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is not string searchPath)
        {
            return;
        }

        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        foreach (var directory in searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var loaderDirectory = Path.Combine(directory, "runtimes", $"win-{architecture}", "native");
            if (File.Exists(Path.Combine(loaderDirectory, "WebView2Loader.dll")))
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(loaderDirectory);
                return;
            }
        }
    }

    private static void Receive(
        string json, IProgress<SpeedTestPhase> progress, TaskCompletionSource<SpeedTestResult> completion)
    {
        try
        {
            using var message = JsonDocument.Parse(json);
            var data = message.RootElement;
            switch (data.GetProperty("type").GetString())
            {
                case "phase":
                    switch (data.GetProperty("phase").GetString())
                    {
                        case "download":
                            progress.Report(SpeedTestPhase.Download);
                            break;
                        case "upload":
                            progress.Report(SpeedTestPhase.Upload);
                            break;
                    }
                    break;
                case "result":
                    var server = data.TryGetProperty("server", out var name) && name.ValueKind == JsonValueKind.String
                        ? name.GetString()?.Trim()
                        : null;
                    completion.TrySetResult(new SpeedTestResult(
                        ReadMeasurement(data, "latency"), ReadMeasurement(data, "download"), ReadMeasurement(data, "upload"), server));
                    break;
                case "error":
                    completion.TrySetException(new HttpRequestException("Линкметр не смог завершить тест."));
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IOException)
        {
            completion.TrySetException(new IOException("Линкметр вернул неполные данные.", ex));
        }
    }

    private static double ReadMeasurement(JsonElement data, string key)
    {
        var value = data.GetProperty(key).GetDouble();
        return double.IsFinite(value) && value >= 0 ? value : throw new IOException("Некорректный результат теста.");
    }
}
