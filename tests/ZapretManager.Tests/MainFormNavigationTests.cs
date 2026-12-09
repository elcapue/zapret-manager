using System.Reflection;
using System.Windows.Forms;
using ZapretManager.App.UI;

namespace ZapretManager.Tests;

public sealed class MainFormNavigationTests
{
    [Fact]
    public void UpdateProgressStaysVisibleAcrossPagesAndRestoresHomeActions()
    {
        using var form = new MainForm(new FakeZapretManagerCommands());
        var update = Get<Button>(form, "CheckUpdatesButton");
        var discord = Get<Button>(form, "ClearDiscordCacheButton");
        var progress = Get<Panel>(form, "UpdateProgress");
        var bar = Assert.Single(progress.Controls.OfType<ProgressBar>());

        form.SetUpdateProgress("Скачиваем Flowseal…", 42);
        form.ShowSettings(checkUpdates: false, startWithWindows: false);

        Assert.True(IsLocallyVisible(progress));
        Assert.Equal(0, form.Controls.GetChildIndex(progress));
        Assert.False(update.Enabled);
        Assert.False(IsLocallyVisible(discord));
        Assert.Equal(42, bar.Value);
        Assert.Contains("42%", bar.AccessibleName);

        form.SetUpdateProgress("Устанавливаем Flowseal…");
        Assert.Equal(ProgressBarStyle.Marquee, bar.Style);
        form.ClearUpdateProgress();
        form.ShowHomePage();

        Assert.False(IsLocallyVisible(progress));
        Assert.True(IsLocallyVisible(discord));
        Assert.True(update.Enabled);
    }

    [Theory]
    [InlineData("Settings", "SettingsButton")]
    [InlineData("SpeedTest", "SpeedTestButton")]
    public void PageReplacesHomeAndBackRestoresIt(string name, string openButtonName)
    {
        var commands = new FakeZapretManagerCommands();
        using var form = new MainForm(commands);
        commands.OpenSettingsHook = () => form.ShowSettings(checkUpdates: true, startWithWindows: false);
        var originalSize = form.ClientSize;
        var home = Get<Panel>(form, "HomePage");
        var page = Get<Panel>(form, name + "Page");
        var back = Get<Button>(form, name + "BackButton");

        Click(Get<Button>(form, openButtonName));

        Assert.False(IsLocallyVisible(home));
        Assert.True(IsLocallyVisible(page));
        Assert.Same(form, back.FindForm());
        Assert.Equal("Назад", back.AccessibleName);
        Assert.Equal(originalSize, form.ClientSize);

        form.RefreshState();
        Assert.True(IsLocallyVisible(page));
        Assert.False(IsLocallyVisible(home));

        Click(back);

        Assert.True(IsLocallyVisible(home));
        Assert.False(IsLocallyVisible(page));
        Assert.Equal(originalSize, form.ClientSize);
    }

    [Fact]
    public void EscapeReturnsFromSettingsToHome()
    {
        using var form = new MainForm(new FakeZapretManagerCommands());
        form.ShowSettings(false, false);

        var processKey = typeof(MainForm).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.True((bool)processKey.Invoke(form, [new Message(), Keys.Escape])!);

        Assert.True(IsLocallyVisible(Get<Panel>(form, "HomePage")));
        Assert.False(IsLocallyVisible(Get<Panel>(form, "SettingsPage")));
    }

    [Fact]
    public void ReopeningSettingsReadsValuesWithoutApplyingThemAgain()
    {
        var commands = new FakeZapretManagerCommands();
        using var form = new MainForm(commands);
        form.ShowSettings(checkUpdates: true, startWithWindows: false);
        var checkUpdates = Get<CheckBox>(form, "CheckUpdatesOnStartupCheckBox");
        var startWithWindows = Get<CheckBox>(form, "StartWithWindowsCheckBox");

        Assert.True(checkUpdates.Checked);
        Assert.False(startWithWindows.Checked);
        checkUpdates.Checked = false;
        startWithWindows.Checked = true;
        form.ShowHomePage();
        form.ShowSettings(checkUpdates: false, startWithWindows: true);

        Assert.False(checkUpdates.Checked);
        Assert.True(startWithWindows.Checked);
        Assert.Equal(["SetCheckForUpdatesOnStartup:False", "SetStartWithWindows:True"], commands.Calls);
    }

    [Fact]
    public void StartWithWindows_WhenApplyFails_RevertsCheckBox()
    {
        var commands = new FakeZapretManagerCommands { SetStartWithWindowsHook = _ => false };
        using var form = new MainForm(commands);
        form.ShowSettings(false, false);
        var startWithWindows = Get<CheckBox>(form, "StartWithWindowsCheckBox");

        startWithWindows.Checked = true;

        Assert.False(startWithWindows.Checked);
        Assert.Equal(["SetStartWithWindows:True"], commands.Calls);
    }

    private static T Get<T>(Control parent, string name) where T : Control =>
        Assert.IsAssignableFrom<T>(Assert.Single(parent.Controls.Find(name, searchAllChildren: true)));

    private static void Click(Control control) =>
        typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(control, [EventArgs.Empty]);

    private static bool IsLocallyVisible(Control control)
    {
        // Родительская форма в тестах не показывается. Проверяем собственный флаг панели.
        var getState = typeof(Control).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(method => method.Name == "GetState" && method.GetParameters().Length == 1);
        var flagType = getState.GetParameters()[0].ParameterType;
        var visible = flagType.IsEnum ? Enum.ToObject(flagType, 2) : (object)2;
        return (bool)getState.Invoke(control, [visible])!;
    }
}
