using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml.Serialization;

[assembly: System.Reflection.AssemblyTitle("QR 명함 만들기")]
[assembly: System.Reflection.AssemblyProduct("QR 명함 만들기")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]

// QR 명함 만들기 - 윈도우 프로그램 (WinForms, .NET Framework 4)
// QR·이미지를 끌어다 놓고 글자를 고쳐서 명함 앞·뒷면 시안(PNG)과 인쇄용 PDF를 만듭니다.
namespace QRCard
{
    // ───────────────────────── 데이터 ─────────────────────────
    public enum K { Text, Image, Qr, Rect }

    public class El
    {
        public string Name = "";
        public K Kind;
        public float X, Y, W = 20, H = 20;
        public string Text = "";
        public float Size = 3f;               // mm
        public int ColorArgb = -16777216;      // 글자/도형 색
        public int Color2Argb = -16777216;     // 굵은 글씨 색
        public int Align;                      // 0 왼쪽 1 가운데 2 오른쪽
        public float Track;                    // 자간 mm
        public float Gap = 1.45f;              // 줄 간격 배수
        public bool Bold;
        public string Font = "";
        public bool HasFill = true;            // QR/이미지 바탕
        public int FillArgb = -1;
        public float Pad;
        public float Radius;
        public bool Cover;
        public int Opacity = 100;
        public bool Lock;
        public string ImgB64;

        [XmlIgnore] public Bitmap Img;
        [XmlIgnore] public RectangleF Bounds;
        [XmlIgnore] public Color Color { get { return Color.FromArgb(ColorArgb); } set { ColorArgb = value.ToArgb(); } }
        [XmlIgnore] public Color Color2 { get { return Color.FromArgb(Color2Argb); } set { Color2Argb = value.ToArgb(); } }
        [XmlIgnore] public Color Fill { get { return Color.FromArgb(FillArgb); } set { FillArgb = value.ToArgb(); } }

        public El Clone() { return (El)MemberwiseClone(); }
    }

    public class Side
    {
        public int BgArgb = -1;
        public List<El> Els = new List<El>();
        [XmlIgnore] public Color Bg { get { return Color.FromArgb(BgArgb); } set { BgArgb = value.ToArgb(); } }
        public Side Clone()
        {
            var s = new Side(); s.BgArgb = BgArgb;
            foreach (var e in Els) s.Els.Add(e.Clone());
            return s;
        }
    }

    public class Doc
    {
        public string Title = "베이직 백색 233g/90×50/양면칼라/400매";
        public Side Front = new Side();
        public Side Back = new Side();
        public bool Double = true;
        public float Bleed = 1f;
        public float CardW = 90, CardH = 50;
        public string Font = "Malgun Gothic";
        public Doc Clone()
        {
            var d = (Doc)MemberwiseClone();
            d.Front = Front.Clone(); d.Back = Back.Clone();
            return d;
        }
    }

    // ───────────────────────── 그리기 ─────────────────────────
    public static class Rn
    {
        public const float M = 6f;        // 시안 바깥 여백 mm
        public const float Gap = 8f;      // 앞/뒷면 사이 mm
        public static readonly Color Trim = Color.FromArgb(222, 0, 140);

        static Bitmap mb = new Bitmap(1, 1);
        static Graphics mg;
        public static StringFormat Fmt;
        static Dictionary<string, FontFamily> fams = new Dictionary<string, FontFamily>();
        static Dictionary<string, Font> mfonts = new Dictionary<string, Font>();

        static Rn()
        {
            mg = Graphics.FromImage(mb);
            mg.TextRenderingHint = TextRenderingHint.AntiAlias;
            Fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
            Fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        }

        public static FontFamily Fam(string name)
        {
            if (string.IsNullOrEmpty(name)) name = "Malgun Gothic";
            FontFamily f;
            if (fams.TryGetValue(name, out f)) return f;
            try { f = new FontFamily(name); } catch { f = new FontFamily("Malgun Gothic"); }
            fams[name] = f;
            return f;
        }

        public static FontStyle St(FontFamily ff, bool bold)
        {
            var s = bold ? FontStyle.Bold : FontStyle.Regular;
            if (ff.IsStyleAvailable(s)) return s;
            return ff.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
        }

        public static float Mw(string s, FontFamily ff, FontStyle st, float size)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string key = ff.Name + "|" + (int)st;
            Font f;
            if (!mfonts.TryGetValue(key, out f)) { f = new Font(ff, 100f, st, GraphicsUnit.Pixel); mfonts[key] = f; }
            return mg.MeasureString(s, f, PointF.Empty, Fmt).Width / 100f * size;
        }

        class Seg { public string T; public bool B, D; }

        static List<List<Seg>> Parse(string s, bool allBold)
        {
            var lines = new List<List<Seg>>();
            bool b = false, d = false;
            foreach (var raw in (s ?? "").Replace("\r", "").Split('\n'))
            {
                var line = new List<Seg>();
                var sb = new StringBuilder();
                foreach (char ch in raw)
                {
                    if (ch == '*' || ch == '^')
                    {
                        if (sb.Length > 0) { line.Add(new Seg { T = sb.ToString(), B = b || d || allBold, D = d }); sb.Length = 0; }
                        if (ch == '*') b = !b; else d = !d;
                    }
                    else sb.Append(ch);
                }
                if (sb.Length > 0) line.Add(new Seg { T = sb.ToString(), B = b || d || allBold, D = d });
                lines.Add(line);
            }
            return lines;
        }

        static Color A(Color c, int op) { return Color.FromArgb(c.A * op / 100, c); }

        // PDF 내보내기용: 값이 있으면 글자를 화면에 그리지 않고 윤곽선으로 넘김 (좌표 mm)
        public static Action<GraphicsPath, Color> Sink;
        static void Glyphs(string t, FontFamily ff, FontStyle st, float size, float x, float y, Color c)
        {
            using (var p = new GraphicsPath())
            using (var m = new Matrix(size / 100f, 0, 0, size / 100f, x, y))
            {
                p.AddString(t, ff, (int)st, 100f, PointF.Empty, Fmt);
                if (p.PointCount == 0) return;
                p.Transform(m); Sink(p, c);
            }
        }

        static float Line(Graphics g, List<Seg> line, FontFamily ff, float size, float track, float x, float top,
                          float asc, Color nc, Color bc, bool draw)
        {
            float cx = x;
            foreach (var s in line)
            {
                var st = St(ff, s.B);
                Font f = null; Brush br = null;
                if (draw) { f = new Font(ff, size, st, GraphicsUnit.World); br = new SolidBrush(s.B ? bc : nc); }
                if (track == 0 && !s.D)
                {
                    if (draw && Sink != null) Glyphs(s.T, ff, st, size, cx, top, s.B ? bc : nc);
                    else if (draw) g.DrawString(s.T, f, br, cx, top, Fmt);
                    cx += Mw(s.T, ff, st, size);
                }
                else
                {
                    foreach (char ch in s.T)
                    {
                        string c = ch.ToString();
                        float cw = Mw(c, ff, st, size);
                        if (draw)
                        {
                            if (Sink != null) Glyphs(c, ff, st, size, cx, top, s.B ? bc : nc);
                            else g.DrawString(c, f, br, cx, top, Fmt);
                            if (s.D && !char.IsWhiteSpace(ch))
                            {
                                float r = size * 0.075f, dy = top + asc - size * 1.12f;
                                if (Sink != null) using (var dot = new GraphicsPath()) { dot.AddEllipse(cx + cw / 2 - r, dy - r, 2 * r, 2 * r); Sink(dot, s.B ? bc : nc); }
                                else g.FillEllipse(br, cx + cw / 2 - r, dy - r, 2 * r, 2 * r);
                            }
                        }
                        cx += cw + track;
                    }
                }
                if (f != null) f.Dispose();
                if (br != null) br.Dispose();
            }
            return cx - x;
        }

        public static void DrawText(Graphics g, El e, string font, bool draw)
        {
            var ff = Fam(string.IsNullOrEmpty(e.Font) ? font : e.Font);
            var lines = Parse(e.Text, e.Bold);
            var st = FontStyle.Regular;
            if (!ff.IsStyleAvailable(st)) st = FontStyle.Bold;
            float em = ff.GetEmHeight(st);
            float asc = e.Size * ff.GetCellAscent(st) / em;
            float lh = e.Size * (ff.GetCellAscent(st) + ff.GetCellDescent(st)) / em;
            float step = e.Size * e.Gap;
            Color nc = A(e.Color, e.Opacity), bc = A(e.Color2, e.Opacity);
            float minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < lines.Count; i++)
            {
                float w = Line(g, lines[i], ff, e.Size, e.Track, 0, 0, asc, nc, bc, false);
                float x = e.Align == 0 ? e.X : e.Align == 1 ? e.X - w / 2 : e.X - w;
                if (draw && (g != null || Sink != null)) Line(g, lines[i], ff, e.Size, e.Track, x, e.Y + i * step, asc, nc, bc, true);
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x + w);
            }
            if (maxX < minX) { minX = e.X; maxX = e.X + 2; }
            e.Bounds = new RectangleF(minX, e.Y, Math.Max(1f, maxX - minX), (lines.Count - 1) * step + lh);
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2);
            if (rad <= 0.01f) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Img(Graphics g, Bitmap img, RectangleF r, bool cover, int op, bool crisp)
        {
            float sx = r.Width / img.Width, sy = r.Height / img.Height;
            float s = cover ? Math.Max(sx, sy) : Math.Min(sx, sy);
            float w = img.Width * s, h = img.Height * s;
            var dst = new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            var state = g.Save();
            if (cover) g.SetClip(r, CombineMode.Intersect);
            float pxPerUnit = g.Transform.Elements[0];
            bool up = dst.Width * pxPerUnit >= img.Width * 0.98f;
            if (crisp && up) { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; }
            else { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; }
            var pts = new[] { new PointF(dst.Left, dst.Top), new PointF(dst.Right, dst.Top), new PointF(dst.Left, dst.Bottom) };
            if (op >= 100)
                g.DrawImage(img, pts, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel);
            else
            {
                var cm = new ColorMatrix(); cm.Matrix33 = op / 100f;
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    g.DrawImage(img, pts, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, ia);
                }
            }
            g.Restore(state);
        }

        static void Placeholder(Graphics g, RectangleF r, string label, bool solid)
        {
            if (solid) using (var b = new SolidBrush(Color.FromArgb(242, 244, 246))) g.FillRectangle(b, r);
            float px = 1f / g.Transform.Elements[0];
            using (var p = new Pen(Color.FromArgb(176, 184, 193), 1.2f * px) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            float sz = Math.Min(r.Height * 0.14f, 2.4f);
            var ff = Fam("Malgun Gothic");
            float lw = 0;
            foreach (var ln in label.Split('\n')) lw = Math.Max(lw, Mw(ln, ff, FontStyle.Regular, sz));
            if (lw > r.Width * 0.85f) sz *= r.Width * 0.85f / lw;
            var t = new El { Text = label, Size = sz, X = r.X + r.Width / 2, Align = 1, Gap = 1.4f, Color = Color.FromArgb(139, 149, 161), Color2 = Color.FromArgb(139, 149, 161) };
            int lines = label.Split('\n').Length;
            t.Y = r.Y + r.Height / 2 - (sz * 1.33f + (lines - 1) * sz * 1.4f) / 2;
            DrawText(g, t, "Malgun Gothic", true);
        }

        public static void DrawEl(Graphics g, El e, string font, bool preview)
        {
            var r = new RectangleF(e.X, e.Y, e.W, e.H);
            if (e.Kind == K.Text) { DrawText(g, e, font, true); return; }
            e.Bounds = r;
            if (e.Kind == K.Rect)
            {
                using (var b = new SolidBrush(A(e.Color, e.Opacity)))
                using (var p = Round(r, e.Radius)) g.FillPath(b, p);
                return;
            }
            bool qr = e.Kind == K.Qr;
            if (e.HasFill && (e.Img != null || qr))
                using (var b = new SolidBrush(A(e.Fill, e.Opacity)))
                using (var p = Round(r, e.Radius)) g.FillPath(b, p);
            var inner = RectangleF.Inflate(r, -e.Pad, -e.Pad);
            if (e.Img != null) Img(g, e.Img, inner, e.Cover, e.Opacity, qr);
            else if (preview) Placeholder(g, inner, qr ? "QR 이미지를\n끌어놓으세요" : "이미지를\n끌어놓으세요", qr);
        }

        public static void RenderSide(Graphics g, Doc d, Side s, bool preview)
        {
            float b = d.Bleed;
            using (var br = new SolidBrush(s.Bg)) g.FillRectangle(br, -b, -b, d.CardW + 2 * b, d.CardH + 2 * b);
            foreach (var e in s.Els) DrawEl(g, e, d.Font, preview);
        }

        public static float TitleH(Doc d) { return string.IsNullOrEmpty(d.Title) ? 0 : 12f; }
        public static SizeF SheetSize(Doc d, bool preview = true)
        {
            float cw = d.CardW + 2 * d.Bleed, ch = d.CardH + 2 * d.Bleed;
            float w = M * 2 + cw + (d.Double ? Gap + cw : 0);
            float h = M * 2 + TitleH(d) + ch + (preview ? 6f : 0f);
            return new SizeF(w, h);
        }
        // 재단선 기준 원점 (시안 좌표 mm)
        public static PointF TrimOrigin(Doc d, bool back)
        {
            float cw = d.CardW + 2 * d.Bleed;
            float x = M + (back ? cw + Gap : 0) + d.Bleed;
            float y = M + TitleH(d) + d.Bleed;
            return new PointF(x, y);
        }

        public static void Quality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        // 시안 한 장 (상단 문구 + 앞면 + 뒷면). g 는 mm 단위로 변환된 상태.
        public static void DrawSheet(Graphics g, Doc d, bool preview, El sel, bool actBack)
        {
            var ss = SheetSize(d, preview);
            g.FillRectangle(Brushes.White, 0, 0, ss.Width, ss.Height);
            if (!string.IsNullOrEmpty(d.Title))
            {
                var t = new El { Text = d.Title, Size = 4.2f, X = M, Y = M + 1f, Bold = true, Color = Color.FromArgb(17, 17, 17), Color2 = Color.FromArgb(17, 17, 17) };
                DrawText(g, t, d.Font, true);
            }
            float px = 1f / g.Transform.Elements[0];
            for (int i = 0; i < (d.Double ? 2 : 1); i++)
            {
                bool back = i == 1;
                var side = back ? d.Back : d.Front;
                var o = TrimOrigin(d, back);
                var st = g.Save();
                g.TranslateTransform(o.X, o.Y);
                float b = d.Bleed;
                g.SetClip(new RectangleF(-b, -b, d.CardW + 2 * b, d.CardH + 2 * b));
                RenderSide(g, d, side, preview);
                g.ResetClip();
                using (var p = new Pen(Trim, Math.Max(0.18f, px))) g.DrawRectangle(p, 0, 0, d.CardW, d.CardH);
                if (preview)
                {
                    bool act = back == actBack;
                    var lab = new El { Text = (back ? "뒷면" : "앞면") + (act ? "  · 편집 중" : "  · 클릭해서 편집"), Size = 2.3f, X = -b, Y = d.CardH + b + 1.6f, Bold = act };
                    lab.Color = lab.Color2 = act ? Color.FromArgb(49, 130, 246) : Color.FromArgb(139, 149, 161);
                    DrawText(g, lab, "Malgun Gothic", true);
                    if (sel != null && side.Els.Contains(sel))
                    {
                        var r = sel.Bounds;
                        using (var p = new Pen(Color.FromArgb(49, 130, 246), 1.5f * px) { DashStyle = DashStyle.Dash })
                            g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                        float hs = 9 * px;
                        using (var bb = new SolidBrush(Color.FromArgb(49, 130, 246)))
                            g.FillRectangle(bb, r.Right - hs / 2, r.Bottom - hs / 2, hs, hs);
                        g.FillRectangle(Brushes.White, r.Right - hs / 4, r.Bottom - hs / 4, hs / 2, hs / 2);
                    }
                }
                g.Restore(st);
            }
        }

        public static Bitmap RenderSheet(Doc d, float dpi)
        {
            float ppm = dpi / 25.4f;
            var ss = SheetSize(d, false);
            var bmp = new Bitmap((int)Math.Round(ss.Width * ppm), (int)Math.Round(ss.Height * ppm), PixelFormat.Format24bppRgb);
            bmp.SetResolution(dpi, dpi);
            using (var g = Graphics.FromImage(bmp))
            {
                Quality(g); g.Clear(Color.White);
                g.ScaleTransform(ppm, ppm);
                DrawSheet(g, d, false, null, false);
            }
            return bmp;
        }
    }

    // ───────────────────────── PDF ─────────────────────────
    // 시안 한 장짜리 PDF: 상단 문구 + 앞면 + 뒷면 + 재단선, 실제 크기(1:1).
    // 글자·도형은 벡터 윤곽선, QR·이미지는 원본 해상도로 넣습니다.
    public static class Pdf
    {
        // 인쇄소에 보내는 기준 시안과 같은 판형·위치 (mm)
        const float PageW = 214f, PageH = 301f, PageBleed = 1f;
        const float LeftX = 15.3f, TopY = 112.2f, CardGap = 5f, TitleSize = 4.2f;

        class ImgObj { public Bitmap B; public string Name; }
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double v) { return v.ToString("0.####", Inv); }

        static byte[] Argb(Bitmap bm)
        {
            var bd = bm.LockBits(new Rectangle(0, 0, bm.Width, bm.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var raw = new byte[bm.Width * bm.Height * 4];
            Marshal.Copy(bd.Scan0, raw, 0, raw.Length);
            bm.UnlockBits(bd);
            return raw;
        }

        static byte[] Zlib(byte[] data)
        {
            var o = new MemoryStream();
            o.WriteByte(0x78); o.WriteByte(0x9C);
            using (var ds = new DeflateStream(o, CompressionMode.Compress, true)) ds.Write(data, 0, data.Length);
            uint a = 1, b = 0;
            foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
            uint ad = (b << 16) | a;
            o.WriteByte((byte)(ad >> 24)); o.WriteByte((byte)(ad >> 16)); o.WriteByte((byte)(ad >> 8)); o.WriteByte((byte)ad);
            return o.ToArray();
        }

        static void PathOps(StringBuilder s, GraphicsPath p)
        {
            if (p.PointCount == 0) return;
            var pts = p.PathPoints; var ty = p.PathTypes;
            for (int i = 0; i < pts.Length; i++)
            {
                int t = ty[i] & 7;
                if (t == 0) s.Append(N(pts[i].X) + " " + N(pts[i].Y) + " m\n");
                else if (t == 1) s.Append(N(pts[i].X) + " " + N(pts[i].Y) + " l\n");
                else
                {
                    s.Append(N(pts[i].X) + " " + N(pts[i].Y) + " " + N(pts[i + 1].X) + " " + N(pts[i + 1].Y) + " " + N(pts[i + 2].X) + " " + N(pts[i + 2].Y) + " c\n");
                    i += 2;
                }
                if ((ty[i] & 0x80) != 0) s.Append("h\n");
            }
        }

        static string Rgb(Color c, string op) { return N(c.R / 255.0) + " " + N(c.G / 255.0) + " " + N(c.B / 255.0) + " " + op + "\n"; }
        static string Box(RectangleF r) { return N(r.X) + " " + N(r.Y) + " " + N(r.Width) + " " + N(r.Height) + " re\n"; }

        static void FillPath(StringBuilder s, GraphicsPath p, Color c, int op, SortedSet<int> ops)
        {
            ops.Add(op);
            s.Append("/G" + op + " gs\n" + Rgb(c, "rg"));
            PathOps(s, p); s.Append("f\n");
        }

        static void Text(StringBuilder s, El e, string font, SortedSet<int> ops)
        {
            int op = e.Opacity;
            var t = e.Clone(); t.Opacity = 100;
            Rn.Sink = (p, c) => FillPath(s, p, c, op, ops);
            try { Rn.DrawText(null, t, font, true); } finally { Rn.Sink = null; }
        }

        static void Element(StringBuilder s, El e, string font, List<ImgObj> imgs, SortedSet<int> ops)
        {
            if (e.Kind == K.Text) { Text(s, e, font, ops); return; }
            var r = new RectangleF(e.X, e.Y, e.W, e.H);
            if (r.Width <= 0 || r.Height <= 0) return;
            if (e.Kind == K.Rect || (e.HasFill && (e.Img != null || e.Kind == K.Qr)))
                using (var p = Rn.Round(r, e.Radius)) FillPath(s, p, e.Kind == K.Rect ? e.Color : e.Fill, e.Opacity, ops);
            if (e.Kind == K.Rect || e.Img == null) return;
            var q = RectangleF.Inflate(r, -e.Pad, -e.Pad);
            if (q.Width <= 0 || q.Height <= 0) return;
            var io = imgs.Find(x => x.B == e.Img);
            if (io == null) { io = new ImgObj { B = e.Img, Name = "Im" + imgs.Count }; imgs.Add(io); }
            float sx = q.Width / e.Img.Width, sy = q.Height / e.Img.Height;
            float k = e.Cover ? Math.Max(sx, sy) : Math.Min(sx, sy);
            float w = e.Img.Width * k, h = e.Img.Height * k;
            ops.Add(e.Opacity);
            s.Append("q\n");
            if (e.Cover) s.Append(Box(q) + "W n\n");
            // 좌표계가 위→아래라서 이미지는 뒤집어 놓음
            s.Append("/G" + e.Opacity + " gs\n" + N(w) + " 0 0 " + N(-h) + " " + N(q.X + (q.Width - w) / 2) + " " + N(q.Y + (q.Height + h) / 2) + " cm /" + io.Name + " Do\nQ\n");
        }

        public static void Save(string path, Doc d)
        {
            const double pt = 72.0 / 25.4;
            float b = d.Bleed, cw = d.CardW + 2 * b, ch = d.CardH + 2 * b;
            // 나란히 놓을 자리가 없을 만큼 큰 명함은 위아래로 놓음
            bool stack = d.Double && cw * 2 + CardGap > PageW - 16;
            float totW = d.Double && !stack ? cw * 2 + CardGap : cw;
            float totH = stack ? ch * 2 + CardGap : ch;
            float W = Math.Max(PageW, totW + 20), H = PageH;
            float x0 = LeftX + totW <= W - 8 ? LeftX : (W - totW) / 2;
            float y0 = TopY;
            if (y0 + totH > H - 10) { y0 = Math.Max(22, (H - totH) / 2); H = Math.Max(H, y0 + totH + 10); }

            var imgs = new List<ImgObj>(); var ops = new SortedSet<int>(); var s = new StringBuilder();
            s.Append(N(pt) + " 0 0 " + N(-pt) + " 0 " + N(H * pt) + " cm\n");   // mm, 왼쪽 위 원점
            if (!string.IsNullOrEmpty(d.Title))
            {
                var ink = Color.FromArgb(17, 17, 17);
                Text(s, new El { Text = d.Title, Size = TitleSize, X = x0 + 0.7f, Y = y0 - 9.7f - TitleSize * 0.66f, Bold = true, Color = ink, Color2 = ink }, d.Font, ops);
            }
            for (int i = 0; i < (d.Double ? 2 : 1); i++)
            {
                var side = i == 1 ? d.Back : d.Front;
                float ox = x0 + b + (i == 1 && !stack ? cw + CardGap : 0), oy = y0 + b + (i == 1 && stack ? ch + CardGap : 0);
                var full = new RectangleF(-b, -b, cw, ch);
                s.Append("q 1 0 0 1 " + N(ox) + " " + N(oy) + " cm\nq\n" + Box(full) + "W n\n");
                using (var p = Rn.Round(full, 0)) FillPath(s, p, side.Bg, 100, ops);
                foreach (var e in side.Els) Element(s, e, d.Font, imgs, ops);
                ops.Add(100);
                s.Append("Q\n/G100 gs\n" + Rgb(Rn.Trim, "RG") + "0.18 w\n" + Box(new RectangleF(0, 0, d.CardW, d.CardH)) + "S\nQ\n");
            }

            var ms = new MemoryStream(); var off = new List<long> { 0 };
            Action<string> w = t => { var by = Encoding.ASCII.GetBytes(t); ms.Write(by, 0, by.Length); };
            Action<string> obj = t => { off.Add(ms.Position); w((off.Count - 1) + " 0 obj\n" + t + "\nendobj\n"); };
            Action<string, byte[]> stream = (dict, data) =>
            {
                var z = Zlib(data);
                off.Add(ms.Position);
                w((off.Count - 1) + " 0 obj\n<< " + dict + " /Filter /FlateDecode /Length " + z.Length + " >>\nstream\n");
                ms.Write(z, 0, z.Length); w("\nendstream\nendobj\n");
            };
            w("%PDF-1.4\n"); ms.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);
            string box = "[0 0 " + N(W * pt) + " " + N(H * pt) + "]";
            string trim = "[" + N(PageBleed * pt) + " " + N(PageBleed * pt) + " " + N((W - PageBleed) * pt) + " " + N((H - PageBleed) * pt) + "]";
            var gs = new StringBuilder(); foreach (int o in ops) gs.Append("/G" + o + " << /ca " + N(o / 100.0) + " >> ");
            var xo = new StringBuilder(); for (int i = 0; i < imgs.Count; i++) xo.Append("/" + imgs[i].Name + " " + (5 + i * 2) + " 0 R ");
            obj("<< /Type /Catalog /Pages 2 0 R >>");
            obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
            obj("<< /Type /Page /Parent 2 0 R /MediaBox " + box + " /BleedBox " + box + " /TrimBox " + trim +
                " /Group << /S /Transparency /CS /DeviceRGB >> /Resources << /ExtGState << " + gs + ">> /XObject << " + xo + ">> >> /Contents 4 0 R >>");
            stream("", Encoding.ASCII.GetBytes(s.ToString()));
            for (int i = 0; i < imgs.Count; i++)
            {
                var bm = imgs[i].B; var raw = Argb(bm); int n = bm.Width * bm.Height;
                var rgb = new byte[n * 3]; var a = new byte[n];
                for (int j = 0; j < n; j++) { rgb[j * 3] = raw[j * 4 + 2]; rgb[j * 3 + 1] = raw[j * 4 + 1]; rgb[j * 3 + 2] = raw[j * 4]; a[j] = raw[j * 4 + 3]; }
                string dim = "/Type /XObject /Subtype /Image /Width " + bm.Width + " /Height " + bm.Height + " /BitsPerComponent 8 ";
                bool opaque = Array.TrueForAll(a, v => v == 255);
                stream(dim + "/ColorSpace /DeviceRGB" + (opaque ? "" : " /SMask " + (6 + i * 2) + " 0 R"), rgb);
                stream(dim + "/ColorSpace /DeviceGray", a);
            }
            long xr = ms.Position;
            w("xref\n0 " + off.Count + "\n0000000000 65535 f \n");
            for (int i = 1; i < off.Count; i++) w(off[i].ToString("D10") + " 00000 n \n");
            w("trailer\n<< /Size " + off.Count + " /Root 1 0 R >>\nstartxref\n" + xr + "\n%%EOF\n");
            File.WriteAllBytes(path, ms.ToArray());
        }
    }

    // ───────────────────────── 템플릿 ─────────────────────────
    public static class Tpl
    {
        public static readonly string[] Names = {
            "네이비 띠 · 가운데 QR", "베이지 줄 · 가운데 QR", "로고 + 파란 띠",
            "다크 그린 · 블로그형", "일러스트 배경 · 왼쪽 QR", "빈 명함" };

        static Color C(string hex) { return ColorTranslator.FromHtml(hex); }

        static El Tx(string name, string text, float x, float cy, float size, int align, string c, string c2 = null, float track = 0, float gap = 1.45f, bool bold = false)
        {
            return new El { Kind = K.Text, Name = name, Text = text, X = x, Y = cy - size * 0.66f, Size = size, Align = align, Color = C(c), Color2 = C(c2 ?? c), Track = track, Gap = gap, Bold = bold };
        }
        static El Rc(string name, float x, float y, float w, float h, string c)
        {
            return new El { Kind = K.Rect, Name = name, X = x, Y = y, W = w, H = h, Color = C(c) };
        }
        static El Qr(float x, float y, float s, float pad = 0, float rad = 0)
        {
            return new El { Kind = K.Qr, Name = "QR", X = x, Y = y, W = s, H = s, Pad = pad, Radius = rad, Fill = Color.White };
        }
        static El Im(string name, float x, float y, float w, float h, bool cover)
        {
            return new El { Kind = K.Image, Name = name, X = x, Y = y, W = w, H = h, Cover = cover, HasFill = false, Fill = Color.White };
        }
        static void Memo(Side s, string url, string fill)
        {
            s.Bg = Color.White;
            s.Els.Add(Rc("메모 영역", -3, 9.2f, 96, 44, fill));
            s.Els.Add(Tx("웹주소", url, 3.5f, 6.0f, 3.7f, 0, "#222222"));
            s.Els.Add(Tx("MEMO", "MEMO", 86.5f, 6.6f, 2.2f, 2, "#9A9A9A", null, 0.05f));
            s.Els.Add(Tx("고객센터", "*고객센터* : 080-020-2544", 88.2f, 46.5f, 2.6f, 2, "#333333", "#111111"));
        }

        public static void Apply(Doc d, int i)
        {
            var f = new Side(); var b = new Side();
            string sub = "Immune System Companion drtoc";
            switch (i)
            {
                case 0:
                    f.Bg = Color.White;
                    f.Els.Add(Rc("띠", -3, 26.7f, 96, 27, "#13203F"));
                    f.Els.Add(Tx("헤드라인", "*맞춤* ^영양^으로 이어가는 *건강 관리*", 45, 7.8f, 3.9f, 1, "#1B2440"));
                    f.Els.Add(Tx("영문 문구", sub, 45, 12.6f, 1.65f, 1, "#4A5068", null, 0.63f));
                    f.Els.Add(Qr(34, 16, 22));
                    f.Els.Add(Tx("웹주소", "drtoc.caretoc.com", 45, 43.6f, 3.7f, 1, "#FFFFFF"));
                    Memo(b, "drtoc.caretoc.com", "#EEF6FD");
                    d.Title = "베이직 백색 233g/90×50/양면칼라/400매";
                    break;
                case 1:
                    f.Bg = Color.White;
                    f.Els.Add(Rc("아래 배경", -3, 28.6f, 96, 25, "#EEEDE6"));
                    f.Els.Add(Rc("줄", -3, 26f, 96, 2.6f, "#9C978A"));
                    f.Els.Add(Tx("헤드라인", "*함께*하는 ^면역^ 케어 *DRTOC*", 45, 7.8f, 3.9f, 1, "#3A3A3A", "#262626"));
                    f.Els.Add(Tx("영문 문구", sub, 45, 12.6f, 1.65f, 1, "#555555", null, 0.63f));
                    f.Els.Add(Qr(34, 16, 22));
                    f.Els.Add(Tx("웹주소", "drtoc.caretoc.com", 45, 43.6f, 3.7f, 1, "#5D6659"));
                    Memo(b, "drtoc.caretoc.com", "#F5F4F1");
                    d.Title = "베이직 백색 233g/90×50/양면칼라/400매";
                    break;
                case 2:
                    f.Bg = Color.White;
                    f.Els.Add(Rc("띠", -3, 33, 96, 20, "#1F6EB8"));
                    f.Els.Add(Tx("헤드라인", "의학박사가 처방하는\n*내 몸에 딱* 맞는 *유전자 맞춤 영양 치료*", 45, 6.3f, 3.2f, 1, "#444444", "#222222", 0, 1.6f));
                    f.Els.Add(Im("로고", 5, 15.5f, 46, 13.5f, false));
                    f.Els.Add(Qr(54.25f, 16.25f, 22.5f));
                    f.Els.Add(Tx("웹주소", "닥터에스케어랩.caretoc.com", 45, 43.6f, 3.0f, 1, "#FFFFFF"));
                    Memo(b, "닥터에스케어랩.caretoc.com", "#E8EEF7");
                    d.Title = "베이직 백색 233g/90×50/양면칼라/400매";
                    break;
                case 3:
                    f.Bg = C("#1E2B26");
                    f.Els.Add(Tx("제목", "치유와 균형", 6, 10.5f, 5.0f, 0, "#A9C7A0"));
                    f.Els.Add(Tx("영문 문구", "HEALING & BALANCE · FUNCTIONAL\nMEDICINE", 6, 15.8f, 1.2f, 0, "#7E9A7A", null, 0.22f, 1.6f));
                    f.Els.Add(Rc("세로선", 6, 21.6f, 0.35f, 8.4f, "#7E9A7A"));
                    f.Els.Add(Tx("문구", "답 없다 하지 마세요.\n아직 묻지 않은 질문이 있습니다.", 8.3f, 23.5f, 2.15f, 0, "#EDEDE8", null, 0, 1.95f));
                    f.Els.Add(Tx("라벨", "BLOG", 6, 35.8f, 1.1f, 0, "#8A968F", null, 0.3f));
                    f.Els.Add(Tx("웹주소", "blog.naver.com/drholos", 6, 39.8f, 2.65f, 0, "#F2F2EE", null, 0, 1.45f, true));
                    f.Els.Add(Rc("구분선", 64, 5, 0.12f, 40, "#3A4842"));
                    f.Els.Add(Qr(67.75f, 11.75f, 18.5f, 1.3f, 1.2f));
                    f.Els.Add(Tx("QR 안내", "QR 스캔", 77, 33.5f, 1.1f, 1, "#8A968F"));
                    b.Bg = C("#F3EFE6");
                    b.Els.Add(Tx("제목", "치유와 균형", 6, 10.5f, 4.6f, 0, "#1E2B26"));
                    b.Els.Add(Tx("부제", "기능의학 · 근거중심 통합치료", 6, 15.3f, 1.15f, 0, "#8A8F88", null, 0.15f));
                    b.Els.Add(Rc("세로선", 6, 20.6f, 0.35f, 12.8f, "#1E2B26"));
                    b.Els.Add(Tx("문구", "*당신의 병에는 이유가 있습니다.*\n병의 이름이 아닌,\n병의 뿌리를 찾습니다.", 8.3f, 22.5f, 2.15f, 0, "#8C9A8E", "#1E2B26", 0, 1.95f));
                    b.Els.Add(Tx("라벨", "BLOG", 6, 37.5f, 1.1f, 0, "#8A8F88", null, 0.3f));
                    b.Els.Add(Tx("웹주소", "blog.naver.com/drholos", 6, 41.5f, 2.6f, 0, "#1E2B26", null, 0, 1.45f, true));
                    d.Title = "베이직 백색 233g/90×50/양면칼라/400매";
                    break;
                case 4:
                    f.Bg = C("#F4956A");
                    f.Els.Add(Im("배경 일러스트", -3, -3, 96, 56, true));
                    f.Els.Add(Qr(9, 11.5f, 27));
                    Memo(b, "labscaremall.caretoc.com", "#FFF4EE");
                    d.Title = "베이직 백색 233g/90×50/양면칼라/200매";
                    break;
                default:
                    f.Bg = Color.White;
                    f.Els.Add(Qr(35, 15, 20));
                    b.Bg = Color.White;
                    break;
            }
            d.Front = f; d.Back = b;
        }
    }

    // ───────────────────────── 색상 선택 ─────────────────────────
    // ───────────────────────── 테마 (토스 스타일) ─────────────────────────
    public static class Th
    {
        public static readonly Color Bg = Color.FromArgb(242, 244, 246);
        public static readonly Color Card = Color.White;
        public static readonly Color Ink = Color.FromArgb(25, 31, 40);
        public static readonly Color Sub = Color.FromArgb(78, 89, 104);
        public static readonly Color Hint = Color.FromArgb(139, 149, 161);
        public static readonly Color Blue = Color.FromArgb(49, 130, 246);
        public static readonly Color BlueHover = Color.FromArgb(34, 114, 235);
        public static readonly Color BlueDk = Color.FromArgb(27, 100, 218);
        public static readonly Color BlueLt = Color.FromArgb(232, 243, 255);
        public static readonly Color BlueLt2 = Color.FromArgb(214, 232, 255);
        public static readonly Color Field = Color.FromArgb(242, 244, 246);
        public static readonly Color FieldHover = Color.FromArgb(229, 232, 235);
        public static readonly Color Line = Color.FromArgb(229, 232, 235);
        public static readonly Color Check = Color.FromArgb(209, 214, 219);
        static string font;
        public static string FontName
        {
            get
            {
                if (font != null) return font;
                font = "Malgun Gothic";
                foreach (var f in new InstalledFontCollection().Families)
                    if (f.Name == "Pretendard" || f.Name == "Pretendard Variable") { font = f.Name; break; }
                return font;
            }
        }
        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static float K = 1f;
        public static int P(float v) { return (int)Math.Round(v * K); }
    }

    // 둥근 버튼: 0 파랑(주요) 1 연파랑(보조) 2 회색
    public class TButton : Control
    {
        public int Kind;
        bool hover, down;
        public TButton(string text, int kind)
        {
            Text = text; Kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Th.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg, fg;
            if (Kind == 0) { bg = down ? Th.BlueDk : hover ? Th.BlueHover : Th.Blue; fg = Color.White; }
            else if (Kind == 1) { bg = down || hover ? Th.BlueLt2 : Th.BlueLt; fg = Th.BlueDk; }
            else { bg = down || hover ? Th.FieldHover : Th.Field; fg = Th.Sub; }
            if (!Enabled) { bg = Th.Field; fg = Th.Hint; }
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (down) r.Inflate(-1, -1);
            using (var b = new SolidBrush(bg)) using (var p = Th.Round(r, Th.P(10))) g.FillPath(b, p);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    // 둥근 회색 입력칸 (TextBox / NumericUpDown / ComboBox 를 감쌈)
    public class Field : Panel
    {
        public Control Inner; bool focus;
        public Field(Control inner)
        {
            Inner = inner;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            inner.BackColor = Th.Field; inner.ForeColor = Th.Ink;
            var tb = inner as TextBox; if (tb != null) tb.BorderStyle = BorderStyle.None;
            var nu = inner as NumericUpDown;
            if (nu != null) { nu.BorderStyle = BorderStyle.None; if (nu.Controls.Count > 0) nu.Controls[0].Visible = false; }
            var cb = inner as ComboBox; if (cb != null) cb.FlatStyle = FlatStyle.Flat;
            Controls.Add(inner);
            Height = Th.P(36);
            inner.GotFocus += (s, e) => { focus = true; Invalidate(); };
            inner.LostFocus += (s, e) => { focus = false; Invalidate(); };
            Click += (s, e) => inner.Focus();
            Cursor = Cursors.IBeam;
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Inner == null) return;
            int px = Th.P(cbPad), py = Th.P(8);
            var tb = Inner as TextBox;
            if (tb != null && tb.Multiline) Inner.Bounds = new Rectangle(px, py, Width - px * 2 + Th.P(4), Height - py * 2);
            else
            {
                int w = Width - px * 2; if (Inner is ComboBox) w = Width - Th.P(8) * 2;
                Inner.Width = Math.Max(10, w);
                Inner.Left = Inner is ComboBox ? Th.P(8) : px;
                Inner.Top = (Height - Inner.Height) / 2;
                var nu = Inner as NumericUpDown;
                if (nu != null && nu.Controls.Count > 1)
                {
                    nu.Controls[1].Left = 0;
                    nu.Controls[1].Width = nu.ClientSize.Width;
                    nu.Controls[1].BackColor = Th.Field;
                }
            }
        }
        const int cbPad = 12;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Th.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Th.Field)) using (var p = Th.Round(r, Th.P(10))) g.FillPath(b, p);
            if (focus)
            {
                var r2 = new Rectangle(1, 1, Width - 3, Height - 3);
                using (var pen = new Pen(Th.Blue, Math.Max(1.5f, Th.K * 1.5f))) using (var p = Th.Round(r2, Th.P(10))) g.DrawPath(pen, p);
            }
        }
    }

    // 숫자 입력칸 (휠·방향키로 증감)
    public class NumBox : TextBox
    {
        decimal v; bool busy;
        public decimal Minimum, Maximum = 100, Increment = 1;
        public int DecimalPlaces;
        public event EventHandler ValueChanged;
        decimal Clamp(decimal d) { return Math.Max(Minimum, Math.Min(Maximum, Math.Round(d, DecimalPlaces))); }
        void ShowValue() { busy = true; Text = v.ToString("F" + DecimalPlaces, CultureInfo.InvariantCulture); busy = false; }
        public decimal Value
        {
            get { return v; }
            set { v = Clamp(value); ShowValue(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
        }
        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (busy) return;
            decimal d;
            if (decimal.TryParse(Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out d))
            { v = Clamp(d); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
        }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); ShowValue(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            decimal step = Increment * (e.Shift ? 10 : 1);
            if (e.KeyCode == Keys.Up) { Value = v + step; SelectAll(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Down) { Value = v - step; SelectAll(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter) { ShowValue(); e.Handled = e.SuppressKeyPress = true; }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Focused) Value = v + (e.Delta > 0 ? Increment : -Increment);
        }
    }

    // 토스 스타일 체크박스
    public class TCheck : CheckBox
    {
        public TCheck(string text)
        {
            Text = text; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = Th.P(28);
        }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Th.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int s = Th.P(20), y0 = (Height - s) / 2;
            var r = new Rectangle(0, y0, s, s);
            using (var p = Th.Round(r, Th.P(6)))
            {
                if (Checked) using (var b = new SolidBrush(Th.Blue)) g.FillPath(b, p);
                else using (var pen = new Pen(Th.Check, Math.Max(1.5f, Th.K * 1.6f))) g.DrawPath(pen, p);
            }
            if (Checked)
                using (var pen = new Pen(Color.White, Math.Max(2f, Th.K * 2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(r.X + s * 0.27f, r.Y + s * 0.52f), new PointF(r.X + s * 0.44f, r.Y + s * 0.68f), new PointF(r.X + s * 0.74f, r.Y + s * 0.34f) });
            var tr = new Rectangle(s + Th.P(8), 0, Width - s - Th.P(8), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Th.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
        }
    }

    // 색상 견본 (클릭하면 색 고르기)
    public class Swatch : Control
    {
        public Color Value = Color.Black;
        public Swatch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Th.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var b = new SolidBrush(Value)) using (var p = Th.Round(r, Th.P(10))) g.FillPath(b, p);
            using (var pen = new Pen(Th.Line, 1f)) using (var p = Th.Round(r, Th.P(10))) g.DrawPath(pen, p);
        }
    }

    public class ColorPick : Panel
    {
        public Swatch Sw; public TextBox Hex; Color c = Color.Black; bool busy;
        public event EventHandler Changed;
        public ColorPick(float k)
        {
            Sw = new Swatch { Size = new Size(Th.P(48), Th.P(36)), Location = new Point(0, 0) };
            Hex = new TextBox { CharacterCasing = CharacterCasing.Upper };
            var f = new Field(Hex) { Location = new Point(Th.P(56), 0), Width = Th.P(120) };
            Controls.Add(Sw); Controls.Add(f);
            Height = Th.P(36);
            Sw.Click += (s, e) =>
            {
                using (var dlg = new ColorDialog { Color = c, FullOpen = true, AnyColor = true })
                    if (dlg.ShowDialog(FindForm()) == DialogResult.OK) Value = dlg.Color;
            };
            Hex.TextChanged += (s, e) =>
            {
                if (busy) return;
                string t = Hex.Text.Trim().TrimStart('#');
                int v;
                if (t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                { c = Color.FromArgb(255, Color.FromArgb(v)); Sw.Value = c; Sw.Invalidate(); Fire(); }
            };
        }
        public Color Value
        {
            get { return c; }
            set { c = Color.FromArgb(255, value); Sw.Value = c; Sw.Invalidate(); busy = true; Hex.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); busy = false; Fire(); }
        }
        void Fire() { if (Changed != null) Changed(this, EventArgs.Empty); }
    }

    // ───────────────────────── 캔버스 ─────────────────────────
    public class Canvas : Control
    {
        public MainForm F;
        float ppm = 4; PointF org;
        enum Mode { None, Move, Resize }
        Mode mode; PointF start; El startEl; bool moved; bool snapX, snapY;

        public Canvas()
        {
            DoubleBuffered = true; ResizeRedraw = true; AllowDrop = true; TabStop = true;
            BackColor = Th.Bg;
        }

        protected override bool IsInputKey(Keys k)
        {
            var b = k & Keys.KeyCode;
            if (b == Keys.Left || b == Keys.Right || b == Keys.Up || b == Keys.Down) return true;
            return base.IsInputKey(k);
        }

        void Fit()
        {
            var ss = Rn.SheetSize(F.D);
            int top = Th.P(84), pad = Th.P(40);
            ppm = Math.Max(0.5f, Math.Min((Width - pad * 2) / ss.Width, (Height - top - pad) / ss.Height));
            org = new PointF((Width - ss.Width * ppm) / 2, top + (Height - top - pad - ss.Height * ppm) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (F == null || F.D == null) return;
            Fit();
            var ss = Rn.SheetSize(F.D);
            TextRenderer.DrawText(g, "미리보기", new Font(Th.FontName, 15f, FontStyle.Bold), new Point(Th.P(40), Th.P(28)), Th.Ink);
            TextRenderer.DrawText(g, "끌어서 옮기기 · 파란 점으로 크기 조절 · 저장하면 이 모습 그대로 나와요", new Font(Th.FontName, 9.5f), new Point(Th.P(150), Th.P(35)), Th.Hint);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var sr = new Rectangle((int)org.X - Th.P(16), (int)org.Y - Th.P(16), (int)(ss.Width * ppm) + Th.P(32), (int)(ss.Height * ppm) + Th.P(32));
            using (var b = new SolidBrush(Color.White)) using (var p = Th.Round(sr, Th.P(20))) g.FillPath(b, p);
            Rn.Quality(g);
            g.TranslateTransform(org.X, org.Y);
            g.ScaleTransform(ppm, ppm);
            Rn.DrawSheet(g, F.D, true, F.Sel, F.ActBack);
            if (mode == Mode.Move && (snapX || snapY))
            {
                var o = Rn.TrimOrigin(F.D, F.ActBack);
                using (var p = new Pen(Color.FromArgb(236, 72, 153), 1f / ppm))
                {
                    if (snapX) g.DrawLine(p, o.X + F.D.CardW / 2, o.Y - F.D.Bleed, o.X + F.D.CardW / 2, o.Y + F.D.CardH + F.D.Bleed);
                    if (snapY) g.DrawLine(p, o.X - F.D.Bleed, o.Y + F.D.CardH / 2, o.X + F.D.CardW + F.D.Bleed, o.Y + F.D.CardH / 2);
                }
            }
        }

        PointF ToSheet(Point p) { return new PointF((p.X - org.X) / ppm, (p.Y - org.Y) / ppm); }

        // 어느 면인지, 그리고 그 면의 재단선 기준 좌표
        bool HitSide(PointF s, out bool back, out PointF local)
        {
            back = false; local = PointF.Empty;
            var d = F.D;
            for (int i = 0; i < (d.Double ? 2 : 1); i++)
            {
                var o = Rn.TrimOrigin(d, i == 1);
                var lp = new PointF(s.X - o.X, s.Y - o.Y);
                float b = d.Bleed + 1;
                if (lp.X >= -b && lp.Y >= -b && lp.X <= d.CardW + b && lp.Y <= d.CardH + b + 6)
                { back = i == 1; local = lp; return true; }
            }
            return false;
        }

        El TopAt(Side side, PointF p)
        {
            for (int i = side.Els.Count - 1; i >= 0; i--)
            {
                var e = side.Els[i];
                if (e.Lock) continue;
                if (RectangleF.Inflate(e.Bounds, 0.4f, 0.4f).Contains(p)) return e;
            }
            return null;
        }

        bool OnHandle(PointF local)
        {
            if (F.Sel == null || !F.Act.Els.Contains(F.Sel)) return false;
            var r = F.Sel.Bounds; float h = 9 / ppm;
            return Math.Abs(local.X - r.Right) < h && Math.Abs(local.Y - r.Bottom) < h;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            F.UndoTag = null;
            var s = ToSheet(e.Location);
            bool back; PointF lp;
            if (!HitSide(s, out back, out lp)) { F.Select(null); return; }
            if (back != F.ActBack) { F.SetActive(back); }
            if (e.Button != MouseButtons.Left) return;
            start = lp; moved = false;
            if (OnHandle(lp)) { mode = Mode.Resize; startEl = F.Sel.Clone(); return; }
            var hit = TopAt(F.Act, lp);
            F.Select(hit);
            if (hit != null) { mode = Mode.Move; startEl = hit.Clone(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var s = ToSheet(e.Location);
            bool back; PointF lp;
            bool inside = HitSide(s, out back, out lp);
            if (mode == Mode.None)
            {
                if (inside && back == F.ActBack && OnHandle(lp)) Cursor = Cursors.SizeNWSE;
                else if (inside && back == F.ActBack && TopAt(F.Act, lp) != null) Cursor = Cursors.SizeAll;
                else Cursor = Cursors.Default;
                return;
            }
            var o = Rn.TrimOrigin(F.D, F.ActBack);
            lp = new PointF(s.X - o.X, s.Y - o.Y);
            float dx = lp.X - start.X, dy = lp.Y - start.Y;
            if (!moved && Math.Abs(dx) * ppm < 2 && Math.Abs(dy) * ppm < 2) return;
            if (!moved) { F.PushUndo(); moved = true; }
            var el = F.Sel; if (el == null) return;
            if (mode == Mode.Move)
            {
                float nx = startEl.X + dx, ny = startEl.Y + dy;
                var sb = startEl.Bounds;
                float bx = sb.X + dx, by = sb.Y + dy;
                float tol = 6 / ppm;
                snapX = snapY = false;
                if ((ModifierKeys & Keys.Alt) == 0)
                {
                    float cx = bx + sb.Width / 2 - F.D.CardW / 2;
                    if (Math.Abs(cx) < tol) { nx -= cx; snapX = true; }
                    float cy = by + sb.Height / 2 - F.D.CardH / 2;
                    if (Math.Abs(cy) < tol) { ny -= cy; snapY = true; }
                }
                el.X = nx; el.Y = ny;
            }
            else
            {
                if (el.Kind == K.Text)
                {
                    float h0 = Math.Max(0.5f, startEl.Bounds.Height);
                    float f = Math.Max(0.1f, (h0 + dy) / h0);
                    el.Size = Math.Max(0.5f, startEl.Size * f);
                    el.Track = startEl.Track * f;
                }
                else if (el.Kind == K.Rect || (ModifierKeys & Keys.Shift) != 0)
                {
                    el.W = Math.Max(0.1f, startEl.W + dx); el.H = Math.Max(0.1f, startEl.H + dy);
                }
                else
                {
                    float w = Math.Max(1f, startEl.W + dx);
                    el.H = startEl.H * w / startEl.W; el.W = w;
                }
            }
            F.SyncProps();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            mode = Mode.None; snapX = snapY = false;
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (F.Sel != null) F.FocusMain();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Control && e.KeyCode == Keys.Z) { F.Undo(); return; }
            if (e.Control && e.KeyCode == Keys.D) { F.Duplicate(); return; }
            if (F.Sel == null) return;
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) { F.DeleteSel(); return; }
            float st = e.Shift ? 1f : 0.2f;
            float dx = 0, dy = 0;
            if (e.KeyCode == Keys.Left) dx = -st; else if (e.KeyCode == Keys.Right) dx = st;
            else if (e.KeyCode == Keys.Up) dy = -st; else if (e.KeyCode == Keys.Down) dy = st;
            else return;
            if (F.UndoTag != (object)this) { F.PushUndo(); F.UndoTag = this; }
            F.Sel.X += dx; F.Sel.Y += dy;
            F.SyncProps(); Invalidate();
            e.Handled = true;
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            e.Effect = MainForm.HasImage(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            var img = MainForm.GetImage(e.Data);
            if (img == null) { MessageBox.Show(FindForm(), "이미지 파일(PNG, JPG 등)만 넣을 수 있어요.", "QR 명함 만들기"); return; }
            var s = ToSheet(PointToClient(new Point(e.X, e.Y)));
            bool back; PointF lp;
            if (!HitSide(s, out back, out lp)) { back = F.ActBack; lp = new PointF(F.D.CardW / 2, F.D.CardH / 2); }
            F.SetActive(back);
            F.DropImage(img, lp);
        }
    }

    // ───────────────────────── 메인 창 ─────────────────────────
    public class MainForm : Form
    {
        public Doc D;
        public El Sel;
        public bool ActBack;
        public Side Act { get { return ActBack && D.Double ? D.Back : D.Front; } }
        public object UndoTag;
        List<Doc> undo = new List<Doc>();
        bool loading;
        float k;
        string projectPath;

        Canvas canvas;
        Panel left, props;
        TextBox tTitle;
        ComboBox cbTpl, cbFont;
        CheckBox chkDouble;
        NumBox nW, nH, nBleed;
        ColorPick cFrontBg, cBackBg;
        Label lblAct;
        ListBox lstLayers;
        int y;

        // 속성 컨트롤
        class PRow { public Label L; public Control C; public string Kinds; public int H; }
        List<PRow> rows = new List<PRow>();
        Label pHeader, pEmpty;
        TextBox pName, pText;
        NumBox pX, pY, pW, pH, pSize, pTrack, pGap, pPad, pRadius, pOpacity;
        ComboBox pFont, pAlign;
        ColorPick pColor, pColor2, pFill;
        CheckBox pBold, pHasFill, pCover, pLock;
        TButton pImgBtn;
        Panel pBtns;
        Label pColorLbl;

        static string AppDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QR명함만들기"); } }
        static string LastPath { get { return Path.Combine(AppDir, "마지막작업.qrcard"); } }

        int P(float v) { return (int)Math.Round(v * k); }

        public MainForm()
        {
            using (var g = CreateGraphics()) { k = g.DpiX / 96f; Th.K = k; }
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font(Th.FontName, 9.5f);
            Text = "QR 명함 만들기";
            Size = new Size(P(1440), P(900));
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(P(1000), P(640));
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildUi();

            D = new Doc();
            try { if (File.Exists(LastPath)) { D = LoadFile(LastPath); } else Tpl.Apply(D, 0); }
            catch { D = new Doc(); Tpl.Apply(D, 0); }
            LoadDocToUi();

            FormClosing += (s, e) => { try { Directory.CreateDirectory(AppDir); SaveDoc(LastPath); } catch { } };
        }

        // ───── UI 구성 ─────
        int LW { get { return P(104); } }          // 라벨 너비
        int CX { get { return P(20) + LW + P(8); } }  // 입력칸 시작 x
        int CW { get { return P(392) - CX - P(20); } } // 입력칸 너비

        Label Head(Control parent, string t)
        {
            var l = new Label { Text = t, Font = new Font(Th.FontName, 12.5f, FontStyle.Bold), AutoSize = true, Location = new Point(P(20), y), ForeColor = Th.Ink };
            parent.Controls.Add(l); y += P(38); return l;
        }
        void Divider(Control parent)
        {
            y += P(10);
            var d = new Panel { BackColor = Th.Bg, Location = new Point(0, y), Size = new Size(P(392), P(10)) };
            parent.Controls.Add(d); y += P(10) + P(22);
        }
        Label Hint(Control parent, string t, int h)
        {
            var l = new Label { Text = t, AutoSize = false, Location = new Point(P(20), y), Size = new Size(P(352), h), ForeColor = Th.Hint, Font = new Font(Th.FontName, 9f) };
            parent.Controls.Add(l); y += h + P(6); return l;
        }
        static Control Wrap(Control c)
        {
            if (c is TextBox || c is NumBox || c is ComboBox) return new Field(c);
            return c;
        }
        T Row<T>(Control parent, string label, T c, int width = 0, int h = 0) where T : Control
        {
            var w = Wrap(c);
            var l = new Label { Text = label, AutoSize = false, Size = new Size(LW, P(36)), Location = new Point(P(20), y), ForeColor = Th.Sub, TextAlign = ContentAlignment.MiddleLeft };
            w.Location = new Point(CX, y); w.Width = width > 0 ? width : CW;
            if (h > 0) w.Height = h; else if (!(w is TCheck)) w.Height = Math.Max(w.Height, P(36)); else w.Height = P(36);
            parent.Controls.Add(l); parent.Controls.Add(w);
            y += w.Height + P(10);
            return c;
        }
        NumBox Num(decimal min, decimal max, int dec, decimal inc)
        {
            return new NumBox { Minimum = min, Maximum = max, DecimalPlaces = dec, Increment = inc, TextAlign = HorizontalAlignment.Left };
        }
        TButton Btn(string t, int w, int kind, EventHandler h, int height = 40)
        {
            var b = new TButton(t, kind) { Width = P(w), Height = P(height), Margin = new Padding(0, 0, P(8), P(8)) };
            b.Click += h; return b;
        }

        void BuildUi()
        {
            BackColor = Th.Card;
            canvas = new Canvas { Dock = DockStyle.Fill, F = this };
            left = new Panel { Dock = DockStyle.Left, Width = P(410), BackColor = Th.Card };
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Th.Card };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = P(128), BackColor = Th.Card };
            bottom.Paint += (s, e) => { using (var p = new Pen(Th.Line)) e.Graphics.DrawLine(p, 0, 0, bottom.Width, 0); };
            left.Controls.Add(scroll); left.Controls.Add(bottom); scroll.BringToFront();
            Controls.Add(canvas); Controls.Add(left); canvas.BringToFront();
            var split = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Th.Line };
            Controls.Add(split); split.BringToFront(); canvas.BringToFront();

            // 하단 버튼
            var b1 = Btn("열기", 80, 2, (s, e) => OpenProject(), 36); b1.Location = new Point(P(20), P(14));
            var b2 = Btn("저장", 80, 2, (s, e) => SaveProject(false), 36); b2.Location = new Point(P(108), P(14));
            var b3 = Btn("다른 이름으로 저장", 160, 2, (s, e) => SaveProject(true), 36); b3.Location = new Point(P(196), P(14));
            var b4 = Btn("PDF", 80, 1, (s, e) => ExportPdf(), 52); b4.Location = new Point(P(20), P(60));
            var b5 = Btn("시안 이미지", 112, 1, (s, e) => ExportSheet(), 52); b5.Location = new Point(P(108), P(60));
            var b6 = Btn("인쇄용 AI 저장", 144, 0, (s, e) => ExportAi(), 52); b6.Location = new Point(P(228), P(60));
            b6.Font = new Font(Th.FontName, 11f, FontStyle.Bold);
            b5.Font = new Font(Th.FontName, 10.5f, FontStyle.Bold);
            b4.Font = new Font(Th.FontName, 10.5f, FontStyle.Bold);
            bottom.Controls.AddRange(new Control[] { b1, b2, b3, b4, b5, b6 });

            y = P(26);
            var title = new Label { Text = "QR 명함 만들기", Font = new Font(Th.FontName, 17f, FontStyle.Bold), ForeColor = Th.Ink, AutoSize = true, Location = new Point(P(18), y) };
            scroll.Controls.Add(title); y += P(42);
            Hint(scroll, "QR 이미지를 명함 위로 끌어놓고, 글자는 클릭해서 바꾸세요.", P(20));
            Divider(scroll);

            Head(scroll, "시안 정보");
            tTitle = Row(scroll, "상단 문구", new TextBox());
            tTitle.TextChanged += (s, e) => { if (loading) return; Snap(tTitle); D.Title = tTitle.Text; canvas.Invalidate(); };
            cbTpl = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cbTpl.Items.AddRange(Tpl.Names); cbTpl.SelectedIndex = 0;
            int ty = y;
            Row(scroll, "템플릿", cbTpl, CW - P(72));
            var bTpl = Btn("적용", 64, 1, (s, e) => ApplyTemplate(), 36);
            bTpl.Location = new Point(CX + CW - P(64), ty);
            scroll.Controls.Add(bTpl);
            chkDouble = Row(scroll, "인쇄면", new TCheck("양면 (앞면 + 뒷면)"));
            chkDouble.CheckedChanged += (s, e) => { if (loading) return; PushUndo(); D.Double = chkDouble.Checked; if (!D.Double) ActBack = false; Select(null); RefreshLayers(); canvas.Invalidate(); };
            var sizePanel = new Panel { Height = P(36), BackColor = Th.Card };
            nW = Num(20, 300, 1, 1); nH = Num(20, 300, 1, 1);
            var fW = new Field(nW) { Location = new Point(0, 0), Width = P(80) };
            var lx = new Label { Text = "×", AutoSize = false, Size = new Size(P(24), P(36)), Location = new Point(P(80), 0), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Th.Hint };
            var fH = new Field(nH) { Location = new Point(P(104), 0), Width = P(80) };
            var lmm = new Label { Text = "mm", AutoSize = false, Size = new Size(P(36), P(36)), Location = new Point(P(188), 0), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Th.Hint };
            sizePanel.Controls.AddRange(new Control[] { fW, lx, fH, lmm });
            Row(scroll, "명함 크기", sizePanel);
            nW.ValueChanged += (s, e) => { if (loading) return; Snap(nW); D.CardW = (float)nW.Value; canvas.Invalidate(); };
            nH.ValueChanged += (s, e) => { if (loading) return; Snap(nH); D.CardH = (float)nH.Value; canvas.Invalidate(); };
            nBleed = Row(scroll, "재단 여백 mm", Num(0, 5, 1, 0.5m), P(80));
            nBleed.ValueChanged += (s, e) => { if (loading) return; Snap(nBleed); D.Bleed = (float)nBleed.Value; canvas.Invalidate(); };
            cbFont = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 20 };
            foreach (var f in new InstalledFontCollection().Families) cbFont.Items.Add(f.Name);
            Row(scroll, "기본 글꼴", cbFont);
            cbFont.SelectedIndexChanged += (s, e) => { if (loading) return; Snap(cbFont); D.Font = (string)cbFont.SelectedItem; canvas.Invalidate(); };
            Divider(scroll);

            Head(scroll, "배경색");
            cFrontBg = Row(scroll, "앞면", new ColorPick(k));
            cBackBg = Row(scroll, "뒷면", new ColorPick(k));
            cFrontBg.Changed += (s, e) => { if (loading) return; Snap(cFrontBg); D.Front.Bg = cFrontBg.Value; canvas.Invalidate(); };
            cBackBg.Changed += (s, e) => { if (loading) return; Snap(cBackBg); D.Back.Bg = cBackBg.Value; canvas.Invalidate(); };
            Divider(scroll);

            Head(scroll, "요소 추가");
            lblAct = Hint(scroll, "", P(20));
            lblAct.ForeColor = Th.Blue; lblAct.Font = new Font(Th.FontName, 9f, FontStyle.Bold);
            var bx = P(20);
            foreach (var t in new[] {
                Btn("텍스트", 80, 2, (s, e) => AddText()),
                Btn("이미지", 80, 2, (s, e) => AddImageFromFile()),
                Btn("QR 자리", 80, 2, (s, e) => AddEl(new El { Kind = K.Qr, Name = "QR", W = 20, H = 20, Fill = Color.White })),
                Btn("사각형", 80, 2, (s, e) => AddEl(new El { Kind = K.Rect, Name = "사각형", W = 30, H = 10, Color = Color.FromArgb(49, 130, 246) })) })
            { t.Location = new Point(bx, y); bx += t.Width + P(8); scroll.Controls.Add(t); }
            y += P(50);
            Hint(scroll, "파일을 명함 위로 끌어놓아도 돼요. QR 자리에 놓으면 QR로,\n다른 곳에 놓으면 맨 위에 새 이미지로 올라가요.", P(38));
            Divider(scroll);

            Head(scroll, "레이어");
            Hint(scroll, "위에 있을수록 앞에 보여요.", P(20));
            lstLayers = new ListBox { Location = new Point(P(20), y), Size = new Size(P(352), P(176)), IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = P(34), BackColor = Th.Card };
            lstLayers.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                var g = e.Graphics;
                using (var bg = new SolidBrush(Th.Card)) g.FillRectangle(bg, e.Bounds);
                bool selItem = (e.State & DrawItemState.Selected) != 0;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(e.Bounds.X, e.Bounds.Y + P(2), e.Bounds.Width - 2, e.Bounds.Height - P(4));
                if (selItem) using (var b = new SolidBrush(Th.BlueLt)) using (var p = Th.Round(r, P(8))) g.FillPath(b, p);
                string txt = (string)lstLayers.Items[e.Index];
                int tab = txt.IndexOf('\t');
                string kind = tab >= 0 ? txt.Substring(0, tab) : "", name = tab >= 0 ? txt.Substring(tab + 1) : txt;
                var kr = new Rectangle(r.X + P(10), r.Y, P(52), r.Height);
                TextRenderer.DrawText(g, kind, new Font(Th.FontName, 8.5f, FontStyle.Bold), kr, selItem ? Th.Blue : Th.Hint, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                var nr = new Rectangle(r.X + P(64), r.Y, r.Width - P(70), r.Height);
                TextRenderer.DrawText(g, name, lstLayers.Font, nr, selItem ? Th.BlueDk : Th.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            };
            scroll.Controls.Add(lstLayers); y += P(182);
            lstLayers.SelectedIndexChanged += (s, e) =>
            {
                if (loading || lstLayers.SelectedIndex < 0) return;
                var list = Act.Els; Select(list[list.Count - 1 - lstLayers.SelectedIndex]);
            };
            bx = P(20);
            foreach (var t in new[] {
                Btn("앞으로", 64, 2, (s, e) => MoveLayer(1), 34),
                Btn("뒤로", 56, 2, (s, e) => MoveLayer(-1), 34),
                Btn("복제", 56, 2, (s, e) => Duplicate(), 34),
                Btn("삭제", 56, 2, (s, e) => DeleteSel(), 34),
                Btn("되돌리기", 84, 2, (s, e) => Undo(), 34) })
            { t.Location = new Point(bx, y); bx += t.Width + P(6); scroll.Controls.Add(t); }
            y += P(44);
            Divider(scroll);

            props = new Panel { Location = new Point(0, y), Width = P(392), Height = P(600), BackColor = Th.Card };
            scroll.Controls.Add(props);
            BuildProps();
        }

        void AddRow(string label, Control c, string kinds, int h = 0)
        {
            var w = Wrap(c);
            var l = new Label { Text = label, AutoSize = false, Size = new Size(LW, P(36)), ForeColor = Th.Sub, TextAlign = ContentAlignment.MiddleLeft };
            if (h > 0) w.Height = h; else if (w.Height < P(36)) w.Height = P(36);
            if (w.Width < P(60) || w is Field || w is TCheck || w is ColorPick) w.Width = CW;
            props.Controls.Add(l); props.Controls.Add(w);
            rows.Add(new PRow { L = l, C = w, Kinds = kinds, H = w.Height });
        }

        void BuildProps()
        {
            pHeader = new Label { Font = new Font(Th.FontName, 12.5f, FontStyle.Bold), AutoSize = true, Location = new Point(P(20), 0), ForeColor = Th.Ink, Text = "선택한 요소" };
            pEmpty = new Label { Text = "명함 위의 글자·QR·이미지·도형을 클릭하면\n여기서 바로 수정할 수 있어요.\n\n· 끌어서 옮기기\n· 오른쪽 아래 파란 점을 끌어서 크기 조절\n· 방향키로 미세 이동 (Shift를 누르면 1mm씩)\n· Delete 삭제 · Ctrl+Z 되돌리기 · Ctrl+D 복제", AutoSize = false, Size = new Size(P(352), P(150)), Location = new Point(P(20), P(38)), ForeColor = Th.Hint };
            props.Controls.Add(pHeader); props.Controls.Add(pEmpty);

            pName = new TextBox(); AddRow("이름", pName, "*");
            pText = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.None, Font = new Font(Th.FontName, 10.5f) };
            AddRow("내용", pText, "T", P(92));
            var hint = new Label { Text = "*굵게*   ^강조점^   Enter 줄바꿈", ForeColor = Th.Hint, AutoSize = false, Height = P(20), Width = P(250), Font = new Font(Th.FontName, 8.5f) };
            AddRow("", hint, "T");
            rows[rows.Count - 1].H = P(18);
            pFont = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 20 };
            pFont.Items.Add("(기본 글꼴)");
            foreach (var f in new InstalledFontCollection().Families) pFont.Items.Add(f.Name);
            AddRow("글꼴", pFont, "T");
            pSize = Num(1, 200, 1, 0.5m); AddRow("글자 크기 pt", pSize, "T");
            pColor = new ColorPick(k); AddRow("색상", pColor, "TR");
            pColor2 = new ColorPick(k); AddRow("굵은 글씨 색", pColor2, "T");
            pBold = new TCheck("전체 굵게"); AddRow("굵기", pBold, "T");
            pAlign = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            pAlign.Items.AddRange(new object[] { "왼쪽", "가운데", "오른쪽" }); AddRow("정렬", pAlign, "T");
            pTrack = Num(-2, 10, 2, 0.05m); AddRow("자간 mm", pTrack, "T");
            pGap = Num(0.5m, 5, 2, 0.05m); AddRow("줄 간격 (배)", pGap, "T");
            pImgBtn = new TButton("이미지 바꾸기", 1) { Height = P(36) };
            pImgBtn.Click += (s, e) => { var img = PickImage(); if (img != null && Sel != null) { PushUndo(); Sel.Img = img; FitAspect(Sel); SyncProps(); canvas.Invalidate(); } };
            AddRow("이미지", pImgBtn, "IQ");
            pHasFill = new TCheck("바탕 깔기"); AddRow("바탕", pHasFill, "IQ");
            pFill = new ColorPick(k); AddRow("바탕색", pFill, "IQ");
            pPad = Num(0, 20, 1, 0.1m); AddRow("안쪽 여백 mm", pPad, "IQ");
            pCover = new TCheck("영역 꽉 채우기 (넘치면 잘림)"); AddRow("채우기", pCover, "I");
            pRadius = Num(0, 50, 1, 0.2m); AddRow("모서리 mm", pRadius, "IQR");
            var xy = new Panel { Height = P(36), Width = CW, BackColor = Th.Card };
            pX = Num(-200, 400, 1, 0.5m); pY = Num(-200, 400, 1, 0.5m);
            int half = (CW - P(8)) / 2;
            xy.Controls.Add(new Field(pX) { Location = new Point(0, 0), Width = half });
            xy.Controls.Add(new Field(pY) { Location = new Point(half + P(8), 0), Width = half });
            AddRow("위치 X · Y", xy, "*");
            var wh = new Panel { Height = P(36), Width = CW, BackColor = Th.Card };
            pW = Num(0, 400, 1, 0.5m); pH = Num(0, 400, 1, 0.5m);
            wh.Controls.Add(new Field(pW) { Location = new Point(0, 0), Width = half });
            wh.Controls.Add(new Field(pH) { Location = new Point(half + P(8), 0), Width = half });
            AddRow("크기 W · H", wh, "IQR");
            pOpacity = Num(0, 100, 0, 5); AddRow("불투명도 %", pOpacity, "*");
            pLock = new TCheck("고정 (명함에서 클릭 안 됨)"); AddRow("고정", pLock, "*");
            pBtns = new Panel { Height = P(82), Width = CW, BackColor = Th.Card };
            int bw = (CW - P(8)) / 2;
            var a1 = new TButton("가로 가운데", 2) { Location = new Point(0, 0), Size = new Size(bw, P(36)) }; a1.Click += (s, e) => CenterSel(true, false);
            var a2 = new TButton("세로 가운데", 2) { Location = new Point(bw + P(8), 0), Size = new Size(bw, P(36)) }; a2.Click += (s, e) => CenterSel(false, true);
            var a3 = new TButton("명함 전체 크기로", 2) { Location = new Point(0, P(44)), Size = new Size(CW, P(36)) }; a3.Click += (s, e) => FullSel();
            pBtns.Controls.AddRange(new Control[] { a1, a2, a3 });
            AddRow("맞추기", pBtns, "*", P(82));
            pColorLbl = rows[5].L;

            Hook(pName, e => e.Name = pName.Text);
            Hook(pText, e => e.Text = pText.Text.Replace("\r\n", "\n"));
            Hook(pFont, e => e.Font = pFont.SelectedIndex <= 0 ? "" : (string)pFont.SelectedItem);
            Hook(pSize, e => e.Size = (float)pSize.Value * 0.3528f);
            Hook(pColor, e => e.Color = pColor.Value);
            Hook(pColor2, e => e.Color2 = pColor2.Value);
            Hook(pBold, e => e.Bold = pBold.Checked);
            Hook(pAlign, e => { var b = e.Bounds; e.Align = pAlign.SelectedIndex; e.X = e.Align == 0 ? b.X : e.Align == 1 ? b.X + b.Width / 2 : b.Right; });
            Hook(pTrack, e => e.Track = (float)pTrack.Value);
            Hook(pGap, e => e.Gap = (float)pGap.Value);
            Hook(pHasFill, e => e.HasFill = pHasFill.Checked);
            Hook(pFill, e => e.Fill = pFill.Value);
            Hook(pPad, e => e.Pad = (float)pPad.Value);
            Hook(pCover, e => e.Cover = pCover.Checked);
            Hook(pRadius, e => e.Radius = (float)pRadius.Value);
            Hook(pX, e => { float d = (float)pX.Value - e.Bounds.X; e.X += d; });
            Hook(pY, e => { float d = (float)pY.Value - e.Bounds.Y; e.Y += d; });
            Hook(pW, e => e.W = (float)pW.Value);
            Hook(pH, e => e.H = (float)pH.Value);
            Hook(pOpacity, e => e.Opacity = (int)pOpacity.Value);
            Hook(pLock, e => e.Lock = pLock.Checked);
            LayoutProps();
        }

        void Hook(Control c, Action<El> a)
        {
            EventHandler h = (s, e) =>
            {
                if (loading || Sel == null) return;
                Snap(c);
                a(Sel);
                canvas.Invalidate();
                if (c == pName || c == pLock || c == pText) RefreshLayers();
            };
            if (c is NumBox) ((NumBox)c).ValueChanged += h;
            else if (c is CheckBox) ((CheckBox)c).CheckedChanged += h;
            else if (c is ComboBox) ((ComboBox)c).SelectedIndexChanged += h;
            else if (c is ColorPick) ((ColorPick)c).Changed += h;
            else c.TextChanged += h;
        }

        // 같은 컨트롤을 연속으로 바꾸는 동안은 되돌리기 한 번으로 묶음
        void Snap(object tag) { if (UndoTag != tag) { PushUndo(); UndoTag = tag; } }

        void LayoutProps()
        {
            props.SuspendLayout();
            int yy = P(40);
            string kc = Sel == null ? "" : Sel.Kind == K.Text ? "T" : Sel.Kind == K.Image ? "I" : Sel.Kind == K.Qr ? "Q" : "R";
            pEmpty.Visible = Sel == null;
            pHeader.Text = Sel == null ? "선택한 요소" : "선택한 요소 · " + KindName(Sel.Kind);
            foreach (var r in rows)
            {
                bool v = Sel != null && (r.Kinds == "*" || r.Kinds.Contains(kc));
                r.L.Visible = r.C.Visible = v;
                if (!v) continue;
                r.L.Location = new Point(P(20), yy);
                r.C.Location = new Point(CX, yy);
                yy += r.H + P(10);
            }
            if (Sel != null) pColorLbl.Text = Sel.Kind == K.Text ? "글자 색" : "색상";
            props.Height = Sel == null ? P(220) : yy + P(30);
            props.ResumeLayout();
        }

        static string KindName(K k) { return k == K.Text ? "텍스트" : k == K.Image ? "이미지" : k == K.Qr ? "QR" : "사각형"; }

        static void SetN(NumBox n, float v)
        {
            decimal d = (decimal)Math.Round(v, n.DecimalPlaces);
            if (d < n.Minimum) d = n.Minimum; if (d > n.Maximum) d = n.Maximum;
            n.Value = d;
        }

        public void SyncProps()
        {
            if (Sel == null) return;
            loading = true;
            var e = Sel;
            if (e.Kind == K.Text) { using (var g = canvas.CreateGraphics()) Rn.DrawText(null, e, D.Font, false); }
            pName.Text = e.Name;
            string t = (e.Text ?? "").Replace("\r", "").Replace("\n", "\r\n");
            if (pText.Text != t) pText.Text = t;
            pFont.SelectedIndex = string.IsNullOrEmpty(e.Font) ? 0 : Math.Max(0, pFont.Items.IndexOf(e.Font));
            SetN(pSize, e.Size / 0.3528f);
            pColor.Value = e.Color; pColor2.Value = e.Color2;
            pBold.Checked = e.Bold;
            pAlign.SelectedIndex = Math.Max(0, Math.Min(2, e.Align));
            SetN(pTrack, e.Track); SetN(pGap, e.Gap);
            pHasFill.Checked = e.HasFill; pFill.Value = e.Fill; SetN(pPad, e.Pad);
            pCover.Checked = e.Cover; SetN(pRadius, e.Radius);
            SetN(pX, e.Kind == K.Text ? e.Bounds.X : e.X); SetN(pY, e.Kind == K.Text ? e.Bounds.Y : e.Y);
            SetN(pW, e.W); SetN(pH, e.H);
            SetN(pOpacity, e.Opacity); pLock.Checked = e.Lock;
            loading = false;
        }

        public void Select(El e)
        {
            Sel = e; UndoTag = null;
            LayoutProps(); SyncProps();
            loading = true;
            if (e != null) { int i = Act.Els.IndexOf(e); if (i >= 0) lstLayers.SelectedIndex = Act.Els.Count - 1 - i; }
            else lstLayers.ClearSelected();
            loading = false;
            canvas.Invalidate();
        }

        public void SetActive(bool back)
        {
            if (back && !D.Double) back = false;
            if (ActBack == back) return;
            ActBack = back;
            Sel = null;
            RefreshLayers(); LayoutProps();
            canvas.Invalidate();
        }

        public void FocusMain() { if (Sel != null && Sel.Kind == K.Text) { pText.Focus(); pText.SelectAll(); } }

        void RefreshLayers()
        {
            loading = true;
            lstLayers.BeginUpdate();
            lstLayers.Items.Clear();
            var list = Act.Els;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var e = list[i];
                string label = e.Name;
                if (e.Kind == K.Text) { string t = (e.Text ?? "").Replace("*", "").Replace("^", "").Replace("\n", " "); if (t.Length > 18) t = t.Substring(0, 18) + "…"; label += "  “" + t + "”"; }
                lstLayers.Items.Add(KindName(e.Kind) + "\t" + (e.Lock ? "[고정] " : "") + label);
            }
            if (Sel != null) { int i = list.IndexOf(Sel); if (i >= 0) lstLayers.SelectedIndex = list.Count - 1 - i; }
            lstLayers.EndUpdate();
            lblAct.Text = "추가할 면: " + (ActBack && D.Double ? "뒷면" : "앞면") + "  (명함을 클릭해서 바꾸기)";
            loading = false;
        }

        void LoadDocToUi()
        {
            loading = true;
            tTitle.Text = D.Title;
            chkDouble.Checked = D.Double;
            SetN(nW, D.CardW); SetN(nH, D.CardH); SetN(nBleed, D.Bleed);
            int fi = -1;
            for (int i = 0; i < cbFont.Items.Count; i++)
            {
                string n = (string)cbFont.Items[i];
                if (n == D.Font || n == Rn.Fam(D.Font).Name) { fi = i; break; }
            }
            if (fi < 0) fi = cbFont.Items.IndexOf("맑은 고딕");
            cbFont.SelectedIndex = Math.Max(0, fi);
            if (fi >= 0) D.Font = (string)cbFont.Items[fi];
            cFrontBg.Value = D.Front.Bg; cBackBg.Value = D.Back.Bg;
            loading = false;
            if (!D.Double) ActBack = false;
            Sel = null; RefreshLayers(); LayoutProps(); canvas.Invalidate();
        }

        // ───── 되돌리기 ─────
        public void PushUndo()
        {
            undo.Add(D.Clone());
            if (undo.Count > 80) undo.RemoveAt(0);
        }
        public void Undo()
        {
            if (undo.Count == 0) return;
            D = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1);
            UndoTag = null;
            LoadDocToUi();
        }

        // ───── 요소 조작 ─────
        void AddEl(El e)
        {
            PushUndo();
            if (e.X == 0 && e.Y == 0 && e.Kind != K.Text) { e.X = (D.CardW - e.W) / 2; e.Y = (D.CardH - e.H) / 2; }
            Act.Els.Add(e);
            RefreshLayers(); Select(e);
        }
        void AddText()
        {
            var e = new El { Kind = K.Text, Name = "텍스트", Text = "새 텍스트", Size = 3f, Align = 1, X = D.CardW / 2, Y = D.CardH / 2 - 2, Color = Color.FromArgb(34, 34, 34), Color2 = Color.FromArgb(17, 17, 17) };
            AddEl(e); FocusMain();
        }
        void AddImageFromFile()
        {
            var img = PickImage(); if (img == null) return;
            DropImage(img, new PointF(D.CardW / 2, D.CardH / 2));
        }

        public void DropImage(Bitmap img, PointF at)
        {
            var side = Act;
            El target = null;
            for (int i = side.Els.Count - 1; i >= 0; i--)
            {
                var e = side.Els[i];
                if (e.Kind != K.Qr && !(e.Kind == K.Image && e.Img == null)) continue;
                if (RectangleF.Inflate(e.Bounds, 0.5f, 0.5f).Contains(at)) { target = e; break; }
            }
            PushUndo();
            if (target != null)
            {
                target.Img = img;
                if (target.Kind == K.Image && !target.Cover) FitAspect(target);
                RefreshLayers(); Select(target);
                return;
            }
            float w = Math.Min(30f, D.CardW * 0.8f);
            float h = w * img.Height / img.Width;
            if (h > D.CardH * 0.8f) { h = D.CardH * 0.8f; w = h * img.Width / img.Height; }
            var n = new El { Kind = K.Image, Name = "이미지", Img = img, W = w, H = h, X = at.X - w / 2, Y = at.Y - h / 2, HasFill = false, Fill = Color.White };
            side.Els.Add(n);
            RefreshLayers(); Select(n);
        }

        static void FitAspect(El e)
        {
            if (e.Img == null || e.Kind != K.Image || e.Cover) return;
            float cx = e.X + e.W / 2, cy = e.Y + e.H / 2;
            float s = Math.Min(e.W / e.Img.Width, e.H / e.Img.Height);
            e.W = e.Img.Width * s; e.H = e.Img.Height * s;
            e.X = cx - e.W / 2; e.Y = cy - e.H / 2;
        }

        public void DeleteSel()
        {
            if (Sel == null) return;
            PushUndo(); Act.Els.Remove(Sel); Sel = null;
            RefreshLayers(); Select(null);
        }
        public void Duplicate()
        {
            if (Sel == null) return;
            PushUndo();
            var c = Sel.Clone(); c.X += 2; c.Y += 2; c.Name = Sel.Name + " 복사";
            Act.Els.Insert(Act.Els.IndexOf(Sel) + 1, c);
            RefreshLayers(); Select(c);
        }
        void MoveLayer(int dir)
        {
            if (Sel == null) return;
            var l = Act.Els; int i = l.IndexOf(Sel), j = i + dir;
            if (i < 0 || j < 0 || j >= l.Count) return;
            PushUndo(); l.RemoveAt(i); l.Insert(j, Sel);
            RefreshLayers(); canvas.Invalidate();
        }
        void CenterSel(bool h, bool v)
        {
            if (Sel == null) return;
            PushUndo();
            var b = Sel.Bounds;
            if (h) Sel.X += D.CardW / 2 - (b.X + b.Width / 2);
            if (v) Sel.Y += D.CardH / 2 - (b.Y + b.Height / 2);
            SyncProps(); canvas.Invalidate();
        }
        void FullSel()
        {
            if (Sel == null || Sel.Kind == K.Text) return;
            PushUndo();
            float b = D.Bleed;
            Sel.X = -b; Sel.Y = -b; Sel.W = D.CardW + 2 * b; Sel.H = D.CardH + 2 * b;
            if (Sel.Kind == K.Image) Sel.Cover = true;
            SyncProps(); canvas.Invalidate();
        }

        void ApplyTemplate()
        {
            if (MessageBox.Show(this, "'" + cbTpl.SelectedItem + "' 템플릿으로 앞면과 뒷면을 새로 만들까요?\n지금 화면의 내용은 바뀌어요. (되돌리기로 복구할 수 있어요)\nQR 이미지는 그대로 옮겨져요.",
                "템플릿 적용", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            PushUndo();
            Bitmap qr = null;
            foreach (var s in new[] { D.Front, D.Back }) foreach (var e in s.Els) if (e.Kind == K.Qr && e.Img != null && qr == null) qr = e.Img;
            var nd = D.Clone();
            Tpl.Apply(nd, cbTpl.SelectedIndex);
            if (qr != null) foreach (var s in new[] { nd.Front, nd.Back }) foreach (var e in s.Els) if (e.Kind == K.Qr) e.Img = qr;
            nd.Title = D.Title.Length > 0 ? nd.Title : nd.Title;
            D = nd; ActBack = false;
            LoadDocToUi();
        }

        // ───── 이미지 입력 ─────
        public static bool HasImage(IDataObject o)
        {
            return o.GetDataPresent(DataFormats.FileDrop) || o.GetDataPresent(DataFormats.Bitmap);
        }
        public static Bitmap GetImage(IDataObject o)
        {
            try
            {
                if (o.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])o.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0) return LoadImg(files[0]);
                }
                if (o.GetDataPresent(DataFormats.Bitmap)) return new Bitmap((Image)o.GetData(DataFormats.Bitmap));
            }
            catch { }
            return null;
        }
        public static Bitmap LoadImg(string p)
        {
            var bytes = File.ReadAllBytes(p);
            using (var ms = new MemoryStream(bytes))
            using (var im = Image.FromStream(ms))
            {
                var b = new Bitmap(im.Width, im.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(b)) g.DrawImage(im, 0, 0, im.Width, im.Height);
                return b;
            }
        }
        Bitmap PickImage()
        {
            using (var d = new OpenFileDialog { Filter = "이미지|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|모든 파일|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return null;
                try { return LoadImg(d.FileName); }
                catch { MessageBox.Show(this, "이미지를 열 수 없어요.", Text); return null; }
            }
        }

        // ───── 저장/열기 ─────
        void SaveDoc(string path)
        {
            foreach (var s in new[] { D.Front, D.Back })
                foreach (var e in s.Els)
                {
                    if (e.Img == null) { e.ImgB64 = null; continue; }
                    using (var ms = new MemoryStream()) { e.Img.Save(ms, ImageFormat.Png); e.ImgB64 = Convert.ToBase64String(ms.ToArray()); }
                }
            var xs = new XmlSerializer(typeof(Doc));
            using (var fs = File.Create(path)) xs.Serialize(fs, D);
            foreach (var s in new[] { D.Front, D.Back }) foreach (var e in s.Els) e.ImgB64 = null;
        }
        static Doc LoadFile(string path)
        {
            var xs = new XmlSerializer(typeof(Doc));
            Doc d;
            using (var fs = File.OpenRead(path)) d = (Doc)xs.Deserialize(fs);
            foreach (var s in new[] { d.Front, d.Back })
                foreach (var e in s.Els)
                {
                    if (string.IsNullOrEmpty(e.ImgB64)) continue;
                    using (var ms = new MemoryStream(Convert.FromBase64String(e.ImgB64)))
                    using (var im = Image.FromStream(ms)) e.Img = new Bitmap(im);
                    e.ImgB64 = null;
                }
            return d;
        }
        void OpenProject()
        {
            using (var dlg = new OpenFileDialog { Filter = "QR 명함 프로젝트|*.qrcard" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { PushUndo(); D = LoadFile(dlg.FileName); projectPath = dlg.FileName; ActBack = false; LoadDocToUi(); }
                catch (Exception ex) { MessageBox.Show(this, "파일을 열 수 없어요.\n" + ex.Message, Text); }
            }
        }
        void SaveProject(bool asNew)
        {
            string path = projectPath;
            if (asNew || path == null)
            {
                using (var dlg = new SaveFileDialog { Filter = "QR 명함 프로젝트|*.qrcard", FileName = SafeName() + ".qrcard" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    path = dlg.FileName;
                }
            }
            try { SaveDoc(path); projectPath = path; Text = "QR 명함 만들기 - " + Path.GetFileName(path); }
            catch (Exception ex) { MessageBox.Show(this, "저장하지 못했어요.\n" + ex.Message, Text); }
        }

        string SafeName()
        {
            string n = null;
            foreach (var e in D.Front.Els.Concat(D.Back.Els)) if (e.Kind == K.Text && e.Name == "웹주소") { n = e.Text; break; }
            if (string.IsNullOrEmpty(n)) n = "명함";
            n = n.Replace("*", "").Replace("^", "");
            foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n.Length > 60 ? n.Substring(0, 60) : n;
        }

        bool CheckQr()
        {
            int empty = 0;
            foreach (var s in D.Double ? new[] { D.Front, D.Back } : new[] { D.Front })
                foreach (var e in s.Els) if (e.Kind == K.Qr && e.Img == null) empty++;
            if (empty == 0) return true;
            return MessageBox.Show(this, "QR 이미지가 비어 있는 자리가 " + empty + "개 있어요. (빈 회색 칸으로 나와요)\n그래도 저장할까요?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        void Reveal(string path)
        {
            if (MessageBox.Show(this, "저장했어요.\n" + path + "\n\n폴더를 열까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        void ExportSheet()
        {
            if (!CheckQr()) return;
            using (var dlg = new SaveFileDialog { Filter = "PNG 이미지|*.png|JPG 이미지|*.jpg", FileName = SafeName() + "_시안.png" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    using (var bmp = Rn.RenderSheet(D, 300))
                    {
                        if (dlg.FilterIndex == 2 || dlg.FileName.ToLower().EndsWith(".jpg"))
                        {
                            var enc = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.FormatID == ImageFormat.Jpeg.Guid);
                            var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                            bmp.Save(dlg.FileName, enc, ep);
                        }
                        else bmp.Save(dlg.FileName, ImageFormat.Png);
                    }
                }
                catch (Exception ex) { Cursor = Cursors.Default; MessageBox.Show(this, "저장하지 못했어요.\n" + ex.Message, Text); return; }
                Cursor = Cursors.Default;
                Reveal(dlg.FileName);
            }
        }

        // 설치된 일러스트레이터로 PDF 시안을 CMYK AI 파일로 바꿔 저장
        public static void SaveAi(string path, Doc d)
        {
            Type t = Type.GetTypeFromProgID("Illustrator.Application");
            if (t == null) throw new Exception("이 PC에서 Adobe Illustrator를 찾을 수 없어요. AI 파일은 일러스트레이터가 설치된 PC에서 저장할 수 있어요.");
            string tmp = Path.Combine(Path.GetTempPath(), "qrcard-" + Guid.NewGuid().ToString("N"));
            try
            {
                Pdf.Save(tmp + ".pdf", d);
                string js;
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("to-ai.jsx"))
                using (var r = new StreamReader(s, Encoding.UTF8)) js = r.ReadToEnd();
                js = js.Replace("%SRC%", (tmp + ".pdf").Replace('\\', '/')).Replace("%DST%", (tmp + ".ai").Replace('\\', '/'));
                object app = Activator.CreateInstance(t);
                object res;
                try { res = t.InvokeMember("DoJavaScript", System.Reflection.BindingFlags.InvokeMethod, null, app, new object[] { js }); }
                catch (System.Reflection.TargetInvocationException ex) { throw new Exception("일러스트레이터가 응답하지 않았어요. 일러스트레이터에 열려 있는 창(대화상자)을 닫고 다시 시도해 주세요.\n" + (ex.InnerException ?? ex).Message); }
                finally { Marshal.ReleaseComObject(app); }
                if (!"OK".Equals(res as string) || !File.Exists(tmp + ".ai")) throw new Exception("일러스트레이터 변환에 실패했어요. " + res);
                File.Copy(tmp + ".ai", path, true);
            }
            finally
            {
                foreach (var x in new[] { ".pdf", ".ai" }) try { File.Delete(tmp + x); } catch { }
            }
        }

        void ExportAi()
        {
            if (!CheckQr()) return;
            using (var dlg = new SaveFileDialog { Filter = "Illustrator 파일|*.ai", FileName = SafeName() + ".ai" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string title = Text;
                Text = "일러스트레이터로 저장하는 중이에요… (처음에는 1분쯤 걸릴 수 있어요)";
                Cursor = Cursors.WaitCursor; Update();
                string err = null;
                try { SaveAi(dlg.FileName, D); } catch (Exception ex) { err = ex.Message; }
                Cursor = Cursors.Default; Text = title; TopMost = true; Activate(); TopMost = false;   // 일러스트레이터 창 뒤에 숨지 않게
                if (err != null) { MessageBox.Show(this, "저장하지 못했어요.\n" + err, title); return; }
                Reveal(dlg.FileName);
            }
        }

        void ExportPdf()
        {
            if (!CheckQr()) return;
            using (var dlg = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = SafeName() + ".pdf" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    Pdf.Save(dlg.FileName, D);
                }
                catch (Exception ex) { Cursor = Cursors.Default; MessageBox.Show(this, "저장하지 못했어요.\n" + ex.Message, Text); return; }
                Cursor = Cursors.Default;
                Reveal(dlg.FileName);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S)) { SaveProject(false); return true; }
            if (keyData == (Keys.Control | Keys.O)) { OpenProject(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            var args = Environment.GetCommandLineArgs();
            if (args.Length >= 3 && args[1] == "--selftest")
            {
                for (int i = 0; i < Tpl.Names.Length; i++)
                {
                    var d = new Doc(); Tpl.Apply(d, i);
                    if (args.Length >= 4)
                    {
                        var img = MainForm.LoadImg(args[3]);
                        foreach (var e in d.Front.Els) if (e.Img == null && (e.Kind == K.Qr || e.Kind == K.Image)) e.Img = img;
                    }
                    using (var b = Rn.RenderSheet(d, 200)) b.Save(Path.Combine(args[2], "sheet" + i + ".png"), ImageFormat.Png);
                    Pdf.Save(Path.Combine(args[2], "card" + i + ".pdf"), d);
                    if (args.Length >= 5 && args[4] == "ai") MainForm.SaveAi(Path.Combine(args[2], "명함 card" + i + ".ai"), d);
                }
                return;
            }
            if (args.Length < 2) try { Installer.Run(); } catch { }   // --no-install: 설치 없이 실행
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    // 처음 실행하면 내 PC(AppData\Local\Programs)에 설치하고 바탕화면·시작 메뉴 바로가기를 만듭니다.
    static class Installer
    {
        const string AppName = "QR 명함 만들기";
        const string ExeName = "QR명함만들기.exe";

        public static void Run()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(local, @"Programs\QRCardMaker");
            Directory.CreateDirectory(dir);
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string target = Path.Combine(dir, ExeName);
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Copy(self, target, true); }
                catch (IOException) { /* 설치된 프로그램이 열려 있으면 다음에 덮어씀 */ }
            }
            string exe = File.Exists(target) ? target : self;
            string marker = Path.Combine(dir, "shortcuts-created");
            if (File.Exists(marker)) return;
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"), exe);
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"), exe);
            File.WriteAllText(marker, DateTime.Now.ToString("s"));
        }

        static void Shortcut(string lnkPath, string exe)
        {
            var bf = System.Reflection.BindingFlags.InvokeMethod;
            var sp = System.Reflection.BindingFlags.SetProperty;
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", bf, null, shell, new object[] { lnkPath });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", sp, null, lnk, new object[] { exe });
            lt.InvokeMember("WorkingDirectory", sp, null, lnk, new object[] { Path.GetDirectoryName(exe) });
            lt.InvokeMember("IconLocation", sp, null, lnk, new object[] { exe + ",0" });
            lt.InvokeMember("Description", sp, null, lnk, new object[] { "QR 이미지를 넣어 명함 시안을 만들어요" });
            lt.InvokeMember("Save", bf, null, lnk, null);
        }
    }
}
