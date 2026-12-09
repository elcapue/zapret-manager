using System.Reflection;
using System.Windows.Forms;
using ZapretManager.App.Services;
using ZapretManager.App.UI;

namespace ZapretManager.Tests;

public sealed class SpeedTestPageTests
{
    [Fact]
    public void HidingPage_CancelsActiveTest()
    {
        CancellationToken token = default;
        using var page = new SpeedTestPage((_, cancellationToken) =>
        {
            token = cancellationToken;
            var completion = new TaskCompletionSource<SpeedTestResult>();
            token.Register(() => completion.TrySetCanceled(token));
            return completion.Task;
        });
        var start = Get<Button>(page, "SpeedTestAction");

        Click(start);
        Assert.Equal("Остановить", start.Text);
        page.Hide();
        Application.DoEvents();

        Assert.True(token.IsCancellationRequested);
        Assert.Equal("Тест остановлен.", Get<Label>(page, "SpeedTestStatus").Text);
        Assert.Equal("Начать тест", start.Text);
    }

    [Fact]
    public void SuccessfulTest_DisplaysAllResults()
    {
        using var page = new SpeedTestPage((_, _) => Task.FromResult(new SpeedTestResult(24, 152.5, 65.2)));

        Click(Get<Button>(page, "SpeedTestAction"));

        Assert.Equal("24 мс", Get<Label>(page, "SpeedTestLatency").Text);
        Assert.Equal($"{152.5:F1} Мбит/с", Get<Label>(page, "SpeedTestDownload").Text);
        Assert.Equal($"{65.2:F1} Мбит/с", Get<Label>(page, "SpeedTestUpload").Text);
        Assert.Equal("Тест завершён.", Get<Label>(page, "SpeedTestStatus").Text);
    }

    [Fact]
    public void LinkmeterSelectionUsesItsOwnTestAndShowsServer()
    {
        using var page = new SpeedTestPage(
            (_, _) => throw new InvalidOperationException("Cloudflare should stay idle."),
            (_, _) => Task.FromResult(new SpeedTestResult(8, 201, 102, "Сервер в Москве")));
        var linkmeter = Get<Button>(page, "SpeedTestLinkmeter");
        var download = Get<Label>(page, "SpeedTestDownload");
        Click(linkmeter);
        Click(Get<Button>(page, "SpeedTestAction"));

        Assert.Equal("Сервер: Сервер в Москве", Get<Label>(page, "SpeedTestStatus").Text);
        Assert.Equal($"{201d:F1} Мбит/с", download.Text);
        Assert.Equal("Выбран", linkmeter.AccessibleDescription);

        Click(Get<Button>(page, "SpeedTestCloudflare"));
        Assert.Equal("—", download.Text);
    }

    private static T Get<T>(Control parent, string name) where T : Control =>
        Assert.IsAssignableFrom<T>(Assert.Single(parent.Controls.Find(name, searchAllChildren: true)));

    private static void Click(Control control) =>
        typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(control, [EventArgs.Empty]);
}
