// 파란 둥근 사각형 위에 흰색 QR 모양 아이콘을 그려서 app.ico(16~256px)와 icon.png로 저장
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static readonly Color Blue = Color.FromArgb(255, 49, 130, 246);

    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = Math.Max(r * 2, 0.01f);
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static byte[] Render(int size, string savePng)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            using (var white = new SolidBrush(Color.White))
            using (var blue = new SolidBrush(Blue))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float s = size / 256f;
                g.FillPath(blue, Round(8 * s, 8 * s, 240 * s, 240 * s, 56 * s));

                float u = 18 * s, ox = 56 * s, oy = 56 * s;
                int[][] finders = { new[] { 0, 0 }, new[] { 5, 0 }, new[] { 0, 5 } };
                foreach (var f in finders)
                {
                    float fx = ox + f[0] * u, fy = oy + f[1] * u;
                    g.FillPath(white, Round(fx, fy, 3 * u, 3 * u, 0.8f * u));
                    g.FillPath(blue, Round(fx + 0.6f * u, fy + 0.6f * u, 1.8f * u, 1.8f * u, 0.4f * u));
                    g.FillPath(white, Round(fx + 1.0f * u, fy + 1.0f * u, 1.0f * u, 1.0f * u, 0.25f * u));
                }
                if (size >= 32)
                {
                    float[][] dots = { new[] { 5f, 5f }, new[] { 7f, 5f }, new[] { 6f, 6f }, new[] { 5f, 7f }, new[] { 7f, 7f }, new[] { 3.5f, 5.5f }, new[] { 5.5f, 3.5f } };
                    foreach (var c in dots)
                        g.FillPath(white, Round(ox + c[0] * u, oy + c[1] * u, 0.95f * u, 0.95f * u, 0.3f * u));
                }
                else
                {
                    g.FillPath(white, Round(ox + 5 * u, oy + 5 * u, 3 * u, 3 * u, 0.6f * u));
                }
            }
            if (savePng != null) bmp.Save(savePng, ImageFormat.Png);
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static void Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : ".";
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
            pngs[i] = Render(sizes[i], sizes[i] == 256 ? Path.Combine(dir, "icon.png") : null);

        using (var bw = new BinaryWriter(File.Create(Path.Combine(dir, "app.ico"))))
        {
            bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                bw.Write(dim); bw.Write(dim); bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((ushort)1); bw.Write((ushort)32);
                bw.Write((uint)pngs[i].Length); bw.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) bw.Write(p);
        }
        Console.WriteLine("done");
    }
}
