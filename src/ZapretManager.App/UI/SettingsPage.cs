namespace ZapretManager.App.UI;

internal sealed class SettingsPage : UserControl
{
    private readonly CheckBox _checkUpdates;
    private readonly CheckBox _startWithWindows;
    private bool _syncing;

    public SettingsPage(IZapretManagerCommands commands)
    {
        Name = "SettingsContent";
        TabStop = false;
        BackColor = UiTheme.Surface;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 4,
            TabStop = false
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

        _checkUpdates = CreateCheckBox("CheckUpdatesOnStartupCheckBox", "Проверять обновления при запуске");
        _checkUpdates.CheckedChanged += (_, _) =>
        {
            if (!_syncing)
            {
                commands.SetCheckForUpdatesOnStartup(_checkUpdates.Checked);
            }
        };

        _startWithWindows = CreateCheckBox("StartWithWindowsCheckBox", "Запускать zapret вместе с Windows");
        _startWithWindows.CheckedChanged += (_, _) =>
        {
            if (!_syncing && !commands.SetStartWithWindows(_startWithWindows.Checked))
            {
                LoadSettings(_checkUpdates.Checked, !_startWithWindows.Checked);
            }
        };

        layout.Controls.Add(_checkUpdates, 0, 0);
        layout.Controls.Add(CreateDescription("CheckUpdatesOnStartupDescription",
            "Уведомление о новых версиях менеджера и Flowseal."), 0, 1);
        layout.Controls.Add(_startWithWindows, 0, 2);
        layout.Controls.Add(CreateDescription("StartWithWindowsDescription",
            "Запуск в трее с последней выбранной стратегией."), 0, 3);
        Controls.Add(layout);
    }

    public void LoadSettings(bool checkUpdates, bool startWithWindows)
    {
        _syncing = true;
        try
        {
            _checkUpdates.Checked = checkUpdates;
            _startWithWindows.Checked = startWithWindows;
        }
        finally
        {
            _syncing = false;
        }
    }

    private static CheckBox CreateCheckBox(string name, string text)
    {
        var checkBox = new CheckBox { Name = name, Text = text, AutoSize = true, Margin = Padding.Empty };
        UiTheme.StyleCheckBox(checkBox);
        return checkBox;
    }

    private static Label CreateDescription(string name, string text)
    {
        var label = new Label
        {
            Name = name,
            Text = text,
            Dock = DockStyle.Fill,
            Margin = new Padding(20, 4, 0, 0)
        };
        UiTheme.StyleLabel(label, UiTheme.MutedText, 8.5F);
        return label;
    }
}
