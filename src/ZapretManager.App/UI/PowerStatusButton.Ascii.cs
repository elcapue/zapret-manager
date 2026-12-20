using System.Diagnostics;
using ZapretManager.App.Core;

namespace ZapretManager.App.UI;

public sealed partial class PowerStatusButton
{
    private readonly Stopwatch _artTime = new();
    private System.Windows.Forms.Timer? _artTimer;
    private bool _animateArt;
    private Rectangle ArtBounds => new(Width - 156, 10, 150, Height - 20);

    internal bool AnimateArt
    {
        get => _animateArt;
        set
        {
            _animateArt = value;
            if (!value)
            {
                _artTime.Reset();
            }

            UpdateAnimation();
            Invalidate();
        }
    }

    internal void UpdateAnimation()
    {
        if (!AnimateArt || !Visible || IsDisposed || FindForm()?.WindowState != FormWindowState.Normal)
        {
            _artTimer?.Stop();
            _artTime.Stop();
            return;
        }

        if (_artTimer is null)
        {
            _artTimer = new System.Windows.Forms.Timer { Interval = 83 };
            _artTimer.Tick += (_, _) => Invalidate(ArtBounds);
        }

        _artTime.Start();
        _artTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _artTimer?.Dispose();
            _artTimer = null;
        }

        base.Dispose(disposing);
    }

    private void DrawTerminal(Graphics graphics)
    {
        var ink = Enabled ? UiTheme.Accent : UiTheme.DisabledText;
        var border = Focused && ShowFocusCues ? UiTheme.Text : _isHovered ? ink : UiTheme.Border;
        var background = _isPressed ? UiTheme.SurfacePressed : _isHovered ? UiTheme.SurfaceRaised : UiTheme.WindowBack;
        UiDrawing.DrawRoundedSurface(graphics, UiDrawing.GetInsetBounds(this), 0, background, border);
        AsciiTorus.Draw(graphics, ArtBounds, ink, _artTime.Elapsed.TotalSeconds);

        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var status = _state switch
        {
            ZapretState.Running => UiTheme.Accent,
            ZapretState.External => UiTheme.StatusExternal,
            ZapretState.Stopped => UiTheme.Text,
            _ => UiTheme.DisabledText
        };
        int width = ArtBounds.Left - Inset;
        TextRenderer.DrawText(graphics, _state.ToDisplayText(), UiTheme.GetMonoFont(17F, FontStyle.Bold),
            new Rectangle(Inset, 12, width, 30), status, flags);
        TextRenderer.DrawText(graphics, DetailText, UiTheme.GetMonoFont(9F),
            new Rectangle(Inset, 44, width, 20), UiTheme.MutedText, flags);

        if (Enabled)
        {
            var action = _state switch
            {
                ZapretState.Running => "> Выключить",
                ZapretState.External => "> Действия",
                _ => "> Включить"
            };
            var button = new Rectangle(Inset, Height - 45, 136, 30);
            using var fill = new SolidBrush(_isPressed ? UiTheme.AccentPressed : ink);
            graphics.FillRectangle(fill, button);
            TextRenderer.DrawText(graphics, action, UiTheme.GetMonoFont(10F, FontStyle.Bold),
                button, UiTheme.WindowBack, flags | TextFormatFlags.HorizontalCenter);
        }
    }
}
