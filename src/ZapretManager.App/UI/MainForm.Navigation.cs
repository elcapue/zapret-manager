namespace ZapretManager.App.UI;

public sealed partial class MainForm
{
    private readonly Panel _homePage = new() { Name = "HomePage", Dock = DockStyle.Fill, TabStop = false };
    private readonly Panel _settingsPage;
    private readonly Panel _speedTestPage;
    private readonly SettingsPage _settingsContent;
    private readonly Button _settingsButton;
    private readonly Button _speedTestButton;
    private readonly Button _settingsBack;
    private readonly Button _speedTestBack;
    private Panel _activePage;

    internal void ShowSettings(bool checkUpdates, bool startWithWindows)
    {
        _settingsContent.LoadSettings(checkUpdates, startWithWindows);
        NavigateTo(_settingsPage, _settingsBack);
    }

    internal void ShowHomePage()
    {
        if (_activePage != _homePage)
        {
            NavigateTo(_homePage, _activePage == _settingsPage ? _settingsButton : _speedTestButton);
        }
    }

    private void ShowSpeedTestPage() => NavigateTo(_speedTestPage, _speedTestBack);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_activePage != _homePage && keyData == Keys.Escape)
        {
            ShowHomePage();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void NavigateTo(Panel page, Button focus)
    {
        if (_activePage != page)
        {
            _strategyPicker.CloseDropDown();
            _activePage.Hide();
            _activePage = page;
            page.Show();
        }

        ActiveControl = focus;
    }

    private (Panel Page, Button Back) CreateSubpage(string name, string title, Control content, int cardHeight)
    {
        var panel = new Panel
        {
            Name = name + "Page",
            Size = ClientSize,
            Dock = DockStyle.Fill,
            Visible = false,
            TabStop = false
        };
        var back = CreateIconButton(UiIconKind.Back, LayoutMargin, HeaderTop, ShowHomePage, "Назад");
        back.Name = name + "BackButton";
        back.AccessibleName = "Назад";
        back.AccessibleDescription = "Вернуться на главный экран.";
        var titleLabel = new Label
        {
            Name = name + "TitleLabel",
            Text = title,
            Location = new Point(HeaderTextLeft, HeaderTop),
            Size = new Size(280, HeaderControlSize),
            TextAlign = ContentAlignment.MiddleLeft
        };
        UiTheme.StyleLabel(titleLabel, UiTheme.Text, 13F);
        titleLabel.Font = UiTheme.GetFont(13F, FontStyle.Regular, "Segoe UI Semibold");

        var card = new ThemedSectionPanel
        {
            Name = name + "Section",
            Location = new Point(LayoutMargin, ControlSectionTop),
            Size = new Size(CardWidth, cardHeight),
            Padding = new Padding(5),
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right
        };
        UiTheme.StyleSection(card);
        content.Dock = DockStyle.Fill;
        card.Controls.Add(content);
        panel.Controls.AddRange([back, titleLabel, card]);
        return (panel, back);
    }
}
