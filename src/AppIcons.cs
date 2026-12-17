using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DshDictation
{
    internal static class AppIcons
    {
        public static Icon CreateIdle(int size)
        {
            using (Bitmap bmp = NewCanvas(size))
            using (Graphics g = Begin(bmp, size))
            {
                FillRounded(g, size, Color.FromArgb(37, 99, 235));
                using (Pen pen = new Pen(Color.White, Math.Max(1.55f, size * 0.085f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float cx = size / 2f;
                    float capW = size * 0.30f;
                    float capH = size * 0.46f;
                    float capTop = size * 0.17f;
                    g.DrawRoundedRectangle(pen, cx - capW / 2f, capTop, capW, capH, capW / 2f);
                    float arcPad = size * 0.235f;
                    float arcTop = size * 0.34f;
                    float arcH = size * 0.37f;
                    g.DrawArc(pen, arcPad, arcTop, size - 2f * arcPad, arcH, 10f, 160f);
                    float stemTop = arcTop + arcH * 0.96f;
                    g.DrawLine(pen, cx, stemTop, cx, size * 0.86f);
                    g.DrawLine(pen, cx - size * 0.12f, size * 0.86f, cx + size * 0.12f, size * 0.86f);
                }
                return ToIcon(bmp);
            }
        }

        public static Icon CreateRecording(int size)
        {
            using (Bitmap bmp = NewCanvas(size))
            using (Graphics g = Begin(bmp, size))
            {
                FillCircle(g, size, Color.FromArgb(220, 38, 38));
                float w = size * 0.34f;
                using (SolidBrush b = new SolidBrush(Color.White))
                using (GraphicsPath p = RoundedPath(new RectangleF((size - w) / 2f, (size - w) / 2f, w, w), size * 0.045f))
                    g.FillPath(b, p);
                return ToIcon(bmp);
            }
        }

        public static Icon CreatePaused(int size)
        {
            using (Bitmap bmp = NewCanvas(size))
            using (Graphics g = Begin(bmp, size))
            {
                FillCircle(g, size, Color.FromArgb(100, 116, 139));
                float barW = size * 0.14f;
                float gap = size * 0.16f;
                float h = size * 0.38f;
                float y = (size - h) / 2f;
                using (SolidBrush b = new SolidBrush(Color.White))
                {
                    using (GraphicsPath p = RoundedPath(new RectangleF(size / 2f - gap / 2f - barW, y, barW, h), barW * 0.32f)) g.FillPath(b, p);
                    using (GraphicsPath p = RoundedPath(new RectangleF(size / 2f + gap / 2f, y, barW, h), barW * 0.32f)) g.FillPath(b, p);
                }
                return ToIcon(bmp);
            }
        }

        public static Icon CreateAttention(int size)
        {
            using (Bitmap bmp = NewCanvas(size))
            using (Graphics g = Begin(bmp, size))
            {
                FillCircle(g, size, Color.FromArgb(217, 119, 6));
                using (SolidBrush b = new SolidBrush(Color.White))
                {
                    using (GraphicsPath p = RoundedPath(new RectangleF(size * 0.43f, size * 0.20f, size * 0.14f, size * 0.39f), size * 0.07f)) g.FillPath(b, p);
                    g.FillEllipse(b, size * 0.424f, size * 0.67f, size * 0.152f, size * 0.152f);
                }
                return ToIcon(bmp);
            }
        }

        private static Bitmap NewCanvas(int size)
        {
            Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            bmp.SetResolution(96f, 96f);
            return bmp;
        }

        private static Graphics Begin(Bitmap bmp, int size)
        {
            Graphics g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.Transparent);
            return g;
        }

        private static void FillRounded(Graphics g, int size, Color color)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (GraphicsPath p = RoundedPath(new RectangleF(0, 0, size, size), size * 0.22f))
                g.FillPath(b, p);
        }

        private static void FillCircle(Graphics g, int size, Color color)
        {
            using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, 0.5f, 0.5f, size - 1f, size - 1f);
        }

        private static GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.01f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void DrawRoundedRectangle(this Graphics g, Pen pen, float x, float y, float w, float h, float radius)
        {
            using (GraphicsPath p = RoundedPath(new RectangleF(x, y, w, h), radius)) g.DrawPath(pen, p);
        }

        private static Icon ToIcon(Bitmap bmp)
        {
            IntPtr h = bmp.GetHicon();
            try
            {
                using (Icon wrapper = Icon.FromHandle(h))
                {
                    return (Icon)wrapper.Clone();
                }
            }
            finally { Native.DestroyIcon(h); }
        }
    }
}
