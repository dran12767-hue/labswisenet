// 굿밸런스 데일리 자동화 아이콘 만들기: MakeIcon.exe <out.ico> [preview.png]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Pen RoundPen(Color c, float w)
    {
        return new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    }

    static Bitmap Draw(int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float m = Math.Max(0.5f, s * 0.03f);
            using (var bg = Round(m, m, s - 2 * m, s - 2 * m, s * 0.24f))
            using (var grad = new LinearGradientBrush(new RectangleF(0, 0, s, s), Color.FromArgb(0x4C, 0x9A, 0xFF), Color.FromArgb(0x1B, 0x64, 0xDA), 90f))
                g.FillPath(grad, bg);

            Color blue = Color.FromArgb(0x31, 0x82, 0xF6);
            if (s <= 24)
            {
                using (var pen = RoundPen(Color.White, Math.Max(2f, s * 0.14f)))
                    g.DrawLines(pen, new[] { new PointF(s * 0.27f, s * 0.52f), new PointF(s * 0.44f, s * 0.68f), new PointF(s * 0.74f, s * 0.34f) });
                return bmp;
            }

            // 흰 문서 (오른쪽 위 접힌 모서리)
            float dx = s * 0.24f, dy = s * 0.18f, dw = s * 0.46f, dh = s * 0.60f, fold = s * 0.14f, r = s * 0.05f;
            var doc = new GraphicsPath();
            doc.AddArc(dx, dy, r * 2, r * 2, 180, 90);
            doc.AddLine(dx + r, dy, dx + dw - fold, dy);
            doc.AddLine(dx + dw - fold, dy, dx + dw, dy + fold);
            doc.AddArc(dx + dw - r * 2, dy + dh - r * 2, r * 2, r * 2, 0, 90);
            doc.AddArc(dx, dy + dh - r * 2, r * 2, r * 2, 90, 90);
            doc.CloseFigure();
            using (var sh = (GraphicsPath)doc.Clone())
            using (var shadow = new SolidBrush(Color.FromArgb(45, 0, 0, 0)))
            {
                var mt = new Matrix(); mt.Translate(0, s * 0.02f); sh.Transform(mt);
                g.FillPath(shadow, sh);
            }
            g.FillPath(Brushes.White, doc);
            using (var fb = new SolidBrush(Color.FromArgb(0xC9, 0xE2, 0xFF)))
                g.FillPolygon(fb, new[] { new PointF(dx + dw - fold, dy), new PointF(dx + dw - fold, dy + fold), new PointF(dx + dw, dy + fold) });

            // 표 줄
            float lh = Math.Max(1.5f, s * 0.035f);
            using (var lb = new SolidBrush(Color.FromArgb(0xD1, 0xD6, 0xDB)))
            {
                using (var p1 = Round(dx + s * 0.07f, dy + s * 0.13f, dw * 0.42f, lh, lh / 2)) g.FillPath(lb, p1);
                using (var p2 = Round(dx + s * 0.07f, dy + s * 0.21f, dw * 0.62f, lh, lh / 2)) g.FillPath(lb, p2);
                using (var p3 = Round(dx + s * 0.07f, dy + s * 0.29f, dw * 0.30f, lh, lh / 2)) g.FillPath(lb, p3);
            }

            // 파란 동그라미 + 흰 체크
            float cr = s * 0.36f, cx = s * 0.52f, cy = s * 0.50f, ring = s * 0.03f;
            g.FillEllipse(Brushes.White, cx - ring, cy - ring, cr + ring * 2, cr + ring * 2);
            using (var cb = new SolidBrush(blue)) g.FillEllipse(cb, cx, cy, cr, cr);
            using (var pen = RoundPen(Color.White, Math.Max(2f, s * 0.05f)))
                g.DrawLines(pen, new[] { new PointF(cx + cr * 0.27f, cy + cr * 0.52f), new PointF(cx + cr * 0.44f, cy + cr * 0.69f), new PointF(cx + cr * 0.74f, cy + cr * 0.35f) });
        }
        return bmp;
    }

    static void WriteDib(Bitmap b, Stream st)
    {
        int s = b.Width;
        var w = new BinaryWriter(st);
        w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int y = s - 1; y >= 0; y--)
            for (int x = 0; x < s; x++)
            {
                Color c = b.GetPixel(x, y);
                w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
            }
        int maskRow = ((s + 31) / 32) * 4;
        w.Write(new byte[maskRow * s]);
        w.Flush();
    }

    static int Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var data = new List<byte[]>();
        foreach (int s in sizes)
            using (var b = Draw(s))
            using (var ms = new MemoryStream())
            {
                if (s >= 256) b.Save(ms, ImageFormat.Png);
                else WriteDib(b, ms); // 작은 크기는 BMP 형식 (구형 프로그램 호환)
                data.Add(ms.ToArray());
                if (s == 256 && args.Length > 1) b.Save(args[1], ImageFormat.Png);
            }
        using (var fs = File.Create(args[0]))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                w.Write((ushort)1); w.Write((ushort)32);
                w.Write((uint)data[i].Length); w.Write((uint)offset);
                offset += data[i].Length;
            }
            foreach (var d in data) w.Write(d);
        }
        Console.WriteLine("ICON_OK");
        return 0;
    }
}
