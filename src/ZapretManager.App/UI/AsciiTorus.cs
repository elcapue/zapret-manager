using System.Drawing.Text;

namespace ZapretManager.App.UI;

// Adapted from https://github.com/kailashsr38/ascii-magic-art/blob/main/pieces/spinning-torus.js
// Copyright (c) 2026 ASCII Magic (ascii-magic.com). MIT, see THIRD_PARTY_NOTICES.md.
internal static class AsciiTorus
{
    private const int Columns = 33;
    private const int Rows = 15;
    private const string Ramp = ".:;=+!*%$#@";
    private static readonly (double Sin, double Cos)[] Circle =
        Enumerable.Range(0, 160).Select(i => Math.SinCos(i * Math.Tau / 160)).ToArray();

    public static void Draw(Graphics graphics, Rectangle bounds, Color ink, double seconds)
    {
        float scale = Math.Min(bounds.Width / 165f, bounds.Height / 135f);
        if (scale <= 0) return;

        Span<double> depth = stackalloc double[Columns * Rows];
        Span<char> cells = stackalloc char[Columns * Rows];
        depth.Clear();
        cells.Fill(' ');

        double phase = seconds * Math.Tau / 18;
        var (sinTilt, cosTilt) = Math.SinCos(1.02 + 0.24 * Math.Sin(phase));
        var (sinRoll, cosRoll) = Math.SinCos(0.44 * Math.Cos(phase));
        for (int i = 0; i < 64; i++)
        {
            var (st, ct) = Math.SinCos(i * Math.Tau / 64);
            double radius = 2.45 + ct;
            foreach (var (sp, cp) in Circle)
            {
                double y = st * cosTilt - radius * sp * sinTilt;
                double z = 1 / (10 + radius * sp * cosTilt + st * sinTilt);
                // Compensate for tall glyphs and the perspective shift of the near rim.
                int col = (int)Math.Round(16 + 43 * z * (radius * cp * cosRoll - y * sinRoll));
                int row = (int)Math.Round(7.5 - 21 * z * (radius * cp * sinRoll + y * cosRoll));
                if ((uint)col >= Columns || (uint)row >= Rows) continue;

                int index = row * Columns + col;
                if (z <= depth[index]) continue;
                depth[index] = z;
                double ny = ct * cp * sinRoll + (st * cosTilt - ct * sp * sinTilt) * cosRoll;
                double nz = ct * sp * cosTilt + st * sinTilt;
                double light = Math.Clamp(0.24 + 0.76 * (ny - nz) * 0.7071, 0, 1);
                cells[index] = Ramp[(int)(light * (Ramp.Length - 0.01))];
            }
        }

        // Оставляем место для статуса даже при максимальном наклоне кольца.
        for (int row = Rows / 2 - 1; row <= Rows / 2 + 1; row++)
        {
            cells.Slice(row * Columns + Columns / 2 - 3, 7).Fill(' ');
        }

        using var font = new Font("Consolas", 9.09f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(ink);
        using var format = StringFormat.GenericTypographic;
        var state = graphics.Save();
        try
        {
            graphics.TranslateTransform(bounds.X + (bounds.Width - 165 * scale) / 2,
                bounds.Y + (bounds.Height - 135 * scale) / 2);
            graphics.ScaleTransform(scale, scale);
            graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            for (int row = 0; row < Rows; row++)
            {
                var line = new string(cells.Slice(row * Columns, Columns));
                graphics.DrawString(line, font, brush, 0, row * 9, format);
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }
}
