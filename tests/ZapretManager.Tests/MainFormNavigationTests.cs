using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using ZapretManager.App.Core;
using ZapretManager.App.UI;

namespace ZapretManager.Tests;

public sealed class MainFormNavigationTests
{
    [Fact]
    public void AsciiLogoSurvivesRepaintAndRingChangesWithReportedStateInStaticMode()
    {
        var state = ZapretState.Stopped;
        using var form = new MainForm(new FakeZapretManagerCommands { StateProvider = () => state });
        form.ShowSettings(false, false);
        Click(Get<Button>(form, "AsciiThemeButton"));
        Get<CheckBox>(form, "AsciiAnimationCheckBox").Checked = false;
        form.ShowHomePage();

        var logo = Get<AppLogoTile>(form, "AppLogo");
        using var mark = new Bitmap(logo.Width, logo.Height);
        logo.DrawToBitmap(mark, logo.ClientRectangle);
        logo.DrawToBitmap(mark, logo.ClientRectangle);
        var colors = (from x in Enumerable.Range(0, mark.Width)
                      from y in Enumerable.Range(0, mark.Height)
                      select mark.GetPixel(x, y)).ToArray();
        Assert.Contains(colors, c => c.R > 190 && c.G < 140 && c.B < 140);
        Assert.Contains(colors, c => c.R > 190 && c.G > 150 && c.B < 140);
        Assert.Contains(colors, c => c.G > 190 && c.R < 160 && c.B < 140);
        Assert.Contains(colors, c => c.B > 190 && c.R < 140 && c.G > 150);

        var power = Get<PowerStatusButton>(form, "PowerButton");
        using var image = new Bitmap(power.Width, power.Height);
        int[] RingPixels()
        {
            form.RefreshState();
            power.DrawToBitmap(image, power.ClientRectangle);
            return (from x in Enumerable.Range(image.Width - 150, 140)
                    from y in Enumerable.Range(10, image.Height - 20)
                    select image.GetPixel(x, y).ToArgb()).ToArray();
        }

        var stopped = RingPixels();
        state = ZapretState.Running;
        Assert.False(stopped.SequenceEqual(RingPixels()));
        state = ZapretState.Stopped;
        Assert.Equal(stopped, RingPixels());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReopeningRestoresThemeAndMotionBeforeShowingTheWindow(bool animate)
    {
        var path = Path.Combine(Path.GetTempPath(), $"zapret-appearance-{Guid.NewGuid():N}.json");
        var commands = new FakeZapretManagerCommands();
        try
        {
            using (var form = new MainForm(commands, path))
            {
                Assert.False(UiTheme.IsAscii);
                Assert.False(File.Exists(path));
                form.ShowSettings(false, false);
                Click(Get<Button>(form, "AsciiThemeButton"));
                Get<CheckBox>(form, "AsciiAnimationCheckBox").Checked = animate;
                Assert.Equal(animate, AppearanceSettings.Load(path).AnimateAscii);
            }

            using (var restored = new MainForm(commands, path))
            {
                Assert.True(UiTheme.IsAscii);
                Assert.Equal(animate, Get<PowerStatusButton>(restored, "PowerButton").AnimateArt);
                restored.ShowSettings(false, false);
                Assert.Equal(animate, Get<CheckBox>(restored, "AsciiAnimationCheckBox").Checked);
                Click(Get<Button>(restored, "StandardThemeButton"));
            }

            using var standard = new MainForm(commands, path);
            Assert.False(UiTheme.IsAscii);
            Assert.False(Get<PowerStatusButton>(standard, "PowerButton").AnimateArt);
            Assert.Equal(animate, Get<CheckBox>(standard, "AsciiAnimationCheckBox").Checked);
            Assert.Empty(commands.Calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DamagedAppearanceFileFallsBackToStandardAndCanBeReplaced()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{");
            using var form = new MainForm(new FakeZapretManagerCommands(), path);
            Assert.False(UiTheme.IsAscii);
            Assert.Equal("{", File.ReadAllText(path));
            form.ShowSettings(false, false);
            Click(Get<Button>(form, "AsciiThemeButton"));
            Assert.True(AppearanceSettings.Load(path).UseAscii);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SelectingTheSameThemeRetriesAFailedSave()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var form = new MainForm(new FakeZapretManagerCommands(), path);
            form.ShowSettings(false, false);
            var ascii = Get<Button>(form, "AsciiThemeButton");
            var error = Get<Label>(form, "AppearanceSaveError");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Click(ascii);
                Assert.True(UiTheme.IsAscii);
                Assert.True(IsLocallyVisible(error));
            }

            Click(ascii);
            Assert.False(IsLocallyVisible(error));
            Assert.True(AppearanceSettings.Load(path).UseAscii);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AsciiThemeCanStopMotionAndRestoreTheStandardWindowWithoutApplyingSettings()
    {
        var commands = new FakeZapretManagerCommands();
        using var form = new MainForm(commands);
        commands.OpenSettingsHook = () => form.ShowSettings(checkUpdates: true, startWithWindows: false);
        var originalSize = form.ClientSize;
        var originalFont = form.Font;
        var originalColor = form.BackColor;
        var motion = Get<CheckBox>(form, "AsciiAnimationCheckBox");
        var power = Get<PowerStatusButton>(form, "PowerButton");
        var standard = Get<ThemedButton>(form, "StandardThemeButton");
        var ascii = Get<ThemedButton>(form, "AsciiThemeButton");

        Assert.False(UiTheme.IsAscii);
        Assert.False(motion.Enabled);
        Click(Get<Button>(form, "SettingsButton"));
        Click(ascii);
        Assert.Equal(UiButtonKind.Primary, ascii.Kind);
        Assert.NotEqual(originalColor, form.BackColor);
        Assert.Equal(UiTheme.GetMonoFont(10F).Name, form.Font.Name);
        Assert.True(motion.Enabled);
        motion.Checked = true;
        Assert.True(power.AnimateArt);
        motion.Checked = false;
        form.ShowHomePage();
        form.RefreshState();
        Assert.False(power.AnimateArt);
        Assert.True(UiTheme.IsAscii);
        Assert.True(Get<Panel>(form, "ControlSection").ClientRectangle.Contains(power.Bounds));

        Click(Get<Button>(form, "SettingsButton"));
        Click(standard);
        Assert.Equal(UiButtonKind.Primary, standard.Kind);
        Assert.False(motion.Enabled);
        Assert.False(UiTheme.IsAscii);
        Assert.Equal(originalSize, form.ClientSize);
        Assert.Equal(originalColor, form.BackColor);
        Assert.Equal(originalFont, form.Font);
        Click(ascii);
        Assert.False(motion.Checked);
        Assert.False(power.AnimateArt);
        Assert.Equal(["OpenSettings", "OpenSettings"], commands.Calls);
    }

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
