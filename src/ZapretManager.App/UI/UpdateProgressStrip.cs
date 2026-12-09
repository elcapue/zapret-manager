namespace ZapretManager.App.UI;

internal sealed class UpdateProgressStrip : Panel
{
    private readonly Label _status = new()
    {
        AutoEllipsis = true,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft
    };

    private readonly ProgressBar _bar = new()
    {
        Dock = DockStyle.Bottom,
        Height = 6,
        MarqueeAnimationSpeed = 30,
        Style = ProgressBarStyle.Marquee
    };

    public UpdateProgressStrip()
    {
        Name = "UpdateProgress";
        Visible = false;
        TabStop = false;
        UiTheme.StyleLabel(_status, UiTheme.Text, 9F);
        Controls.AddRange([_status, _bar]);
    }

    public void ShowProgress(string status, int? percent)
    {
        var text = percent is int value ? $"{status} {value}%" : status;
        _status.Text = _bar.AccessibleName = text;
        _bar.Style = percent.HasValue ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        _bar.Value = percent ?? 0;
        Show();
    }
}
