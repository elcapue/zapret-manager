using System.Drawing.Drawing2D;
using ZapretManager.App.Core;

namespace ZapretManager.App.UI;

/// <summary>
/// Главный переключатель zapret: строка во всю ширину карточки — значок питания, состояние,
/// подпись (время работы и стратегия) и тумблер справа. Кликабельна вся строка.
/// Для внешнего zapret вместо тумблера — «Действия ›»: переключать чужой процесс менеджер не может.
/// </summary>
public sealed partial class PowerStatusButton : Button
{
    private const int CornerRadius = 14;
    private const int IconDiameter = 46;
    private const int SwitchWidth = 52;
    private const int SwitchHeight = 30;
    private const int Inset = 16;
    private const int ExternalActionWidth = 96;

    private ZapretState _state = ZapretState.RuntimeMissing;
    private string _detailText = string.Empty;
    private bool _isHovered;
    private bool _isPressed;

    public PowerStatusButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        Size = new Size(422, 68);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
        UpdateAccessibility();
    }

    public ZapretState StatusState
    {
        get => _state;
        set
        {
            if (_state == value)
            {
                return;
            }

            _state = value;
            UpdateAnimation();
            UpdateAccessibility();
            Invalidate();
        }
    }

    /// <summary>Подпись под состоянием: время работы и стратегия, стратегия или пояснение.</summary>
    public string DetailText
    {
        get => _detailText;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_detailText, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _detailText = normalized;
            UpdateAccessibility();
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? UiTheme.Surface);
        UiDrawing.ConfigureSurfaceGraphics(e.Graphics);
        if (UiTheme.IsAscii)
        {
            DrawTerminal(e.Graphics);
            return;
        }

        var isRunning = _state == ZapretState.Running;
        var accentColor = GetAccentColor();
        DrawSurface(e.Graphics, isRunning);

        var icon = new RectangleF(Inset, (Height - IconDiameter) / 2F, IconDiameter, IconDiameter);
        using (var iconBack = new SolidBrush(isRunning ? UiTheme.AccentBack : UiTheme.WindowBack))
        {
            e.Graphics.FillEllipse(iconBack, icon);
        }

        DrawPowerGlyph(e.Graphics, Enabled ? accentColor : UiTheme.DisabledText, icon);
        DrawTexts(e.Graphics, (int)icon.Right + 14);

        if (_state == ZapretState.External)
        {
            var actionFont = UiTheme.GetFont(8.5F);
            TextRenderer.DrawText(
                e.Graphics,
                "Действия ›",
                actionFont,
                new Rectangle(Width - Inset - ExternalActionWidth, 0, ExternalActionWidth, Height),
                _isHovered ? UiTheme.Text : accentColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
        else if (_state != ZapretState.RuntimeMissing)
        {
            DrawSwitch(e.Graphics, isRunning);
        }

        if (Focused && ShowFocusCues)
        {
            using var focusPath = UiDrawing.CreateRoundedPath(
                new RectangleF(3.5F, 3.5F, Width - 7F, Height - 7F),
                CornerRadius - 3);
            using var focusPen = new Pen(UiTheme.Text) { DashStyle = DashStyle.Dot };
            e.Graphics.DrawPath(focusPen, focusPath);
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _isHovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _isHovered = false;
        _isPressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            _isPressed = true;
            Invalidate();
        }

        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _isPressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnChangeUICues(UICuesEventArgs e)
    {
        Invalidate();
        base.OnChangeUICues(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        UpdateAccessibility();
        Invalidate();
        base.OnEnabledChanged(e);
    }

    private void DrawSurface(Graphics graphics, bool isRunning)
    {
        var (backColor, borderColor) = GetSurfaceColors(isRunning);
        var bounds = UiDrawing.GetInsetBounds(this);
        if (!isRunning || !Enabled)
        {
            UiDrawing.DrawRoundedSurface(graphics, bounds, CornerRadius, backColor, borderColor);
            return;
        }

        using var path = UiDrawing.CreateRoundedPath(bounds, CornerRadius);
        using var fill = new LinearGradientBrush(bounds, backColor, UiTheme.SurfaceRaised, LinearGradientMode.Horizontal);
        using var border = new Pen(borderColor);
        graphics.FillPath(fill, path);
        graphics.DrawPath(border, path);
    }

    private void DrawTexts(Graphics graphics, int textLeft)
    {
        const TextFormatFlags flags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var trailingSpace = _state switch
        {
            ZapretState.External => ExternalActionWidth + 12,
            ZapretState.RuntimeMissing => 0,
            _ => SwitchWidth + 12
        };
        var textWidth = Math.Max(1, Width - Inset - trailingSpace - textLeft);
        var hasDetail = !string.IsNullOrEmpty(_detailText);

        var titleFont = UiTheme.GetFont(15F, FontStyle.Regular, "Segoe UI Semibold");
        TextRenderer.DrawText(
            graphics,
            _state.ToDisplayText(),
            titleFont,
            new Rectangle(textLeft, hasDetail ? Height / 2 - 24 : Height / 2 - 14, textWidth, 28),
            Enabled ? UiTheme.Text : UiTheme.DisabledText,
            flags);

        if (!hasDetail)
        {
            return;
        }

        var detailFont = UiTheme.GetFont(9F);
        TextRenderer.DrawText(
            graphics,
            _detailText,
            detailFont,
            new Rectangle(textLeft, Height / 2 + 5, textWidth, 18),
            UiTheme.MutedText,
            flags);
    }

    private void DrawSwitch(Graphics graphics, bool isOn)
    {
        var track = new RectangleF(Width - Inset - SwitchWidth, (Height - SwitchHeight) / 2F, SwitchWidth, SwitchHeight);
        var trackColor = isOn ? UiTheme.Accent : UiTheme.Border;
        UiDrawing.DrawRoundedSurface(graphics, track, SwitchHeight / 2F, trackColor, trackColor);

        const float knobInset = 4F;
        var knobSize = SwitchHeight - knobInset * 2;
        var knobX = isOn ? track.Right - knobInset - knobSize : track.X + knobInset;
        using var knob = new SolidBrush(isOn ? UiTheme.WindowBack : UiTheme.StatusNeutral);
        graphics.FillEllipse(knob, knobX, track.Y + knobInset, knobSize, knobSize);
    }

    private static void DrawPowerGlyph(Graphics graphics, Color color, RectangleF icon)
    {
        var centerX = icon.X + icon.Width / 2F;
        var centerY = icon.Y + icon.Height / 2F;
        using var pen = new Pen(color, 2.4F)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawArc(pen, centerX - 9F, centerY - 8F, 18F, 18F, -50F, 280F);
        graphics.DrawLine(pen, centerX, centerY - 11F, centerX, centerY - 1F);
    }

    private Color GetAccentColor()
    {
        return _state switch
        {
            ZapretState.Running => UiTheme.Accent,
            ZapretState.External => UiTheme.StatusExternal,
            _ => UiTheme.StatusNeutral
        };
    }

    private (Color Back, Color Border) GetSurfaceColors(bool isRunning)
    {
        if (!Enabled)
        {
            return (UiTheme.Surface, UiTheme.Border);
        }

        if (isRunning)
        {
            return (_isHovered ? UiTheme.StatusRunningBackHovered : UiTheme.StatusRunningBack, UiTheme.StatusRunningBorder);
        }

        if (_isPressed)
        {
            return (UiTheme.SurfacePressed, UiTheme.Border);
        }

        return _isHovered
            ? (UiTheme.SurfaceHovered, UiTheme.BorderHovered)
            : (UiTheme.SurfaceRaised, UiTheme.Border);
    }

    private void UpdateAccessibility()
    {
        AccessibleName = _state switch
        {
            ZapretState.Running => "Выключить zapret",
            ZapretState.Stopped => "Включить zapret",
            ZapretState.External => "Действия с внешним zapret",
            _ => "zapret недоступен"
        };
        var statusText = _state.ToDisplayText();
        AccessibleDescription = string.IsNullOrWhiteSpace(_detailText)
            ? statusText
            : statusText + ". " + _detailText;
    }
}
