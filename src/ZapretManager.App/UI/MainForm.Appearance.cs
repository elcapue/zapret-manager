namespace ZapretManager.App.UI;

public sealed partial class MainForm
{
    private const int SettingsHeight = 152;
    private readonly ThemedSectionPanel _controlGroup;
    private readonly ThemedSectionPanel _strategyGroup;
    private readonly List<(Control Control, Font Font, Color Text)> _standardStyles = [];

    private void InitializeAppearance(string? path)
    {
        var saved = path is null ? new AppearanceSettings() : AppearanceSettings.Load(path);
        var section = new ThemedSectionPanel
        {
            Name = "AppearanceSection",
            Title = "Оформление",
            Bounds = new Rectangle(LayoutMargin, ControlSectionTop + SettingsHeight + 12, CardWidth, 84)
        };
        UiTheme.StyleSection(section);
        var standard = new ThemedButton
        {
            Name = "StandardThemeButton", Text = "Стандартная",
            Bounds = new Rectangle(CardInset, 36, 138, 32), Cursor = Cursors.Hand
        };
        var ascii = new ThemedButton
        {
            Name = "AsciiThemeButton", Text = "ASCII",
            Bounds = new Rectangle(162, 36, 98, 32), Cursor = Cursors.Hand
        };
        UiTheme.StyleButton(standard, UiButtonKind.Primary);
        UiTheme.StyleButton(ascii);
        standard.AccessibleDescription = "Выбрана";

        var motion = new CheckBox
        {
            Name = "AsciiAnimationCheckBox",
            Text = "Анимация ASCII",
            Location = new Point(278, 42),
            AutoSize = true,
            Checked = saved.AnimateAscii,
            Enabled = false
        };
        UiTheme.StyleCheckBox(motion);
        var saveError = new Label
        {
            Name = "AppearanceSaveError",
            Text = "Не удалось сохранить оформление.",
            Visible = false,
            Location = new Point(CardInset, 80),
            Size = new Size(ContentWidth, 21)
        };
        UiTheme.StyleLabel(saveError, UiTheme.MutedText, 9F);
        section.Controls.AddRange([standard, ascii, motion, saveError]);
        _settingsPage.Controls.Add(section);
        SelectTheme(saved.UseAscii);

        motion.CheckedChanged += (_, _) =>
        {
            _powerButton.AnimateArt = UiTheme.IsAscii && motion.Checked;
            SaveAppearance();
        };
        standard.Click += (_, _) => SelectTheme(false, save: true);
        ascii.Click += (_, _) => SelectTheme(true, save: true);

        void SelectTheme(bool useAscii, bool save = false)
        {
            if (UiTheme.IsAscii != useAscii)
            {
                standard.Kind = useAscii ? UiButtonKind.Secondary : UiButtonKind.Primary;
                ascii.Kind = useAscii ? UiButtonKind.Primary : UiButtonKind.Secondary;
                standard.AccessibleDescription = useAscii ? null : "Выбрана";
                ascii.AccessibleDescription = useAscii ? "Выбрана" : null;
                motion.Enabled = useAscii;
                ApplyAppearance(useAscii);
                section.Title = "Оформление";
                _powerButton.AnimateArt = useAscii && motion.Checked;
            }

            if (save)
            {
                SaveAppearance();
            }
        }

        void SaveAppearance()
        {
            if (path is null)
            {
                return;
            }

            var selection = new AppearanceSettings { UseAscii = UiTheme.IsAscii, AnimateAscii = motion.Checked };
            bool success = selection.TrySave(path);
            saveError.Visible = !success;
            section.Height = success ? 84 : 114;
        }
    }

    private void ApplyAppearance(bool ascii)
    {
        // Перекрашиваем существующие страницы, сохраняя фокус, значения и прогресс.
        if (_standardStyles.Count == 0)
        {
            RememberStyles(this);
        }

        SuspendLayout();
        try
        {
            UiTheme.IsAscii = ascii;
            UiTheme.RefreshWindow(this);
            foreach (var (control, font, text) in _standardStyles)
            {
                if (control is ThemedSectionPanel or UserControl)
                {
                    control.BackColor = UiTheme.Surface;
                    control.ForeColor = UiTheme.Text;
                    continue;
                }

                control.Font = ascii ? UiTheme.GetFont(font.Size, font.Style, font.Name) : font;
                control.ForeColor = ascii ? UiTheme.TerminalText(text) : text;
            }

            _controlGroup.Title = "Управление";
            _strategyGroup.Title = "Стратегия";
            _restartButton.Width = ascii ? 160 : 128;
            _restartButton.Left = CardWidth - CardInset - _restartButton.Width;
            const int artSpace = 44;
            int extra = ascii ? artSpace : 0;
            ClientSize = new Size(WindowWidth, WindowHeight + extra);
            _controlGroup.Height = ControlSectionHeight + extra;
            _powerButton.Height = _controlGroup.Height - _powerButton.Top - CardInset;
            _strategyGroup.Top = StrategySectionTop + extra;
            _clearDiscordCacheButton.Top = _strategyGroup.Bottom + 10;
        }
        finally
        {
            ResumeLayout(true);
        }

        Invalidate(true);
    }

    private void RememberStyles(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is Label or CheckBox or ThemedButton or StrategyPicker or StrategyResultsList
                or ThemedSectionPanel or UserControl)
            {
                _standardStyles.Add((child, child.Font, child.ForeColor));
            }

            RememberStyles(child);
        }
    }
}
