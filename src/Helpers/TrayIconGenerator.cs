using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace SoundMixerWidget.Helpers
{
    /// <summary>
    /// Generates crisp Windows 11 Fluent-style speaker icons dynamically for the system tray.
    /// </summary>
    public static class TrayIconGenerator
    {
        public static Icon CreateVolumeIcon(int volumePercent, bool isMuted, bool isDarkTaskbar, int size = 16)
        {
            int px = Math.Max(16, size);
            using var bmp = new Bitmap(px, px);
            using var g = Graphics.FromImage(bmp);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var fg = isDarkTaskbar ? Color.White : Color.FromArgb(26, 26, 26);
            var mutedColor = Color.FromArgb(255, 110, 110);

            float s = px / 16f;

            // Speaker body polygon
            using var speakerBrush = new SolidBrush(fg);
            var pts = new[]
            {
                new PointF(1.5f * s, 5.8f * s),
                new PointF(4.4f * s, 5.8f * s),
                new PointF(8.0f * s, 2.5f * s),
                new PointF(8.0f * s, 13.5f * s),
                new PointF(4.4f * s, 10.2f * s),
                new PointF(1.5f * s, 10.2f * s)
            };
            g.FillPolygon(speakerBrush, pts);

            if (isMuted || volumePercent <= 0)
            {
                using var xPen = new Pen(isMuted ? mutedColor : fg, 1.5f * s)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawLine(xPen, 10.2f * s, 5.5f * s, 14.5f * s, 10.5f * s);
                g.DrawLine(xPen, 14.5f * s, 5.5f * s, 10.2f * s, 10.5f * s);
            }
            else
            {
                using var wavePen = new Pen(fg, 1.35f * s)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };

                // Wave 1 (always shown for > 0%)
                g.DrawArc(wavePen, 7.6f * s, 5.0f * s, 3.6f * s, 6.0f * s, -50, 100);

                // Wave 2 (> 33%)
                if (volumePercent > 33)
                {
                    g.DrawArc(wavePen, 8.6f * s, 3.2f * s, 5.2f * s, 9.6f * s, -52, 104);
                }

                // Wave 3 (> 66%)
                if (volumePercent > 66)
                {
                    g.DrawArc(wavePen, 9.6f * s, 1.4f * s, 6.4f * s, 13.2f * s, -54, 108);
                }
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                return (Icon)Icon.FromHandle(hIcon).Clone();
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
    }
}
