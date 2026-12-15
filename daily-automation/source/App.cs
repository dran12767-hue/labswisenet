// 굿밸런스 데일리 자동화 - 화면(토스 느낌의 깔끔한 디자인), 감시, 트레이, 테스트 모드
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GoodBalanceDaily
{
    static class Program
    {
        public const string AppTitle = "굿밸런스 데일리 자동화";

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 1 && args[0] == "--test") return TestRunner.Run(args);
            if (args.Length >= 2 && args[0] == "--foodtrace-check") return FoodtraceCheck(args[1]);

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length >= 2 && args[0] == "--ui-preview") return UiPreview.Run(args[1]);

            bool created;
            using (var mutex = new Mutex(true, "GoodBalanceDailyAutomation_SingleInstance", out created))
            {
                if (!created)
                {
                    if (!args.Contains("--startup"))
                        MessageBox.Show("이미 실행 중이에요.\n작업 표시줄 오른쪽 아래(숨겨진 아이콘)의 굿밸런스 아이콘을 두 번 눌러 주세요.",
                            AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Application.ThreadException += (s, e) =>
                {
                    Logger.Write("오류: " + e.Exception);
                    MessageBox.Show("예상하지 못한 오류가 생겼어요.\n" + e.Exception.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Application.Run(new MainForm(args.Contains("--startup"), null));
            }
            return 0;
        }

        // 점검용: Edge 연결 → 식약처 화면 확인까지만 (로그인·업로드 안 함). 결과는 파일로.
        static int FoodtraceCheck(string outFile)
        {
            var sb = new StringBuilder();
            try
            {
                var up = new FoodtraceUploader(null, null, null, s => sb.AppendLine("STEP " + s), (a, b, c) => false);
                sb.AppendLine("RESULT " + up.CheckOnly());
            }
            catch (Exception ex) { sb.AppendLine("ERROR " + ex.Message); }
            File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }
    }

    // 명령줄 테스트: --test <저장위치> <거래처csv> <판매현황.xlsx...>  (원본 삭제·창 없음)
    static class TestRunner
    {
        public static int Run(string[] args)
        {
            string outRoot = args[1];
            Directory.CreateDirectory(outRoot);
            string report = Path.Combine(outRoot, "result.txt");
            var sb = new StringBuilder();
            try
            {
                AppPaths.DataDirOverride = Path.Combine(outRoot, "데이터");
                var s = Settings.Defaults();
                s.OutputRoot = outRoot;
                s.CustomerFile = args[2];
                var conv = new Converter(s, Product.Load(), new CustomerStore(s.CustomerFile), null);
                var r = conv.Run(args.Skip(3).ToList(), DateTime.Now);
                foreach (var l in r.Lines) sb.AppendLine("OK " + l);
                foreach (var w in r.Warnings) sb.AppendLine("WARN " + w);
                foreach (var f in r.TraceFiles) sb.AppendLine("FILE " + f);
                if (r.CashFile != null) sb.AppendLine("FILE " + r.CashFile);
                File.WriteAllText(report, sb.ToString(), new UTF8Encoding(true));
                return 0;
            }
            catch (Exception ex)
            {
                sb.AppendLine("ERROR " + ex);
                File.WriteAllText(report, sb.ToString(), new UTF8Encoding(true));
                return 1;
            }
        }
    }

    // 화면 미리보기: --ui-preview <폴더>  (예시 데이터로 각 화면을 PNG로 저장, 감시·삭제·레지스트리 변경 없음)
    static class UiPreview
    {
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        public static int Run(string outDir)
        {
            Directory.CreateDirectory(outDir);
            AppPaths.DataDirOverride = Path.Combine(outDir, "데이터");
            var s = Settings.Defaults();
            string csv = Path.Combine(outDir, "거래처_예시.csv");
            File.WriteAllText(csv, "거래처명,사업자등록번호,주소\r\n예시상사,123-45-67890,서울특별시 강남구 테헤란로 123 4층\r\n예시약국,234-56-78901,경기도 성남시 분당구 판교역로 45\r\n", new UTF8Encoding(true));
            s.CustomerFile = csv;

            var f = new MainForm(false, s);
            Place(f);
            f.Show(); Pump();
            f.DemoLog();
            string[] names = { "1_홈", "2_제품관리", "3_거래처관리", "4_설정" };
            for (int i = 0; i < names.Length; i++)
            {
                f.ShowPage(i); Pump();
                Capture(f, Path.Combine(outDir, names[i] + ".png"));
            }
            f.ShowPage(1); f.ShowToast("제품 목록을 저장했어요"); Pump();
            Capture(f, Path.Combine(outDir, "5_토스트.png"));

            var r = new ConversionResult();
            r.Lines.Add("프로바이오틱스: 1건, 출고 1개");
            r.Lines.Add("비타민C_LSF: 5건, 출고 14개 (실제 사업자번호 1건: 예시상사)");
            r.Lines.Add("현금영수증: 5건, 합계 754,560원");
            r.Warnings.Add("판매현황내역_예시.xlsx: 등록되지 않은 품목 '예시 제품'이 있어 건너뛰었어요.");
            r.TraceFolder = outDir; r.CashFile = csv; r.CashCount = 5; r.CashTotal = 754560;
            r.TraceFiles.Add(csv);
            var rf = new ResultForm(r, s, f); Place(rf); rf.Show(); Pump();
            Capture(rf, Path.Combine(outDir, "6_결과.png")); rf.Close();

            var cd = new CustomerDialog("나눔밸리주식회사-의사전용몰", 10, 10); Place(cd); cd.Show(); Pump();
            Capture(cd, Path.Combine(outDir, "7_거래처입력.png")); cd.Close();

            var al = new AlertForm("새 판매현황이 없어요", "감시 폴더에 아직 변환하지 않은 판매현황 엑셀이 없어요.\n이미 변환한 파일을 다시 변환하려면 [파일 직접 선택해서 변환]을 눌러 주세요.", "확인", null);
            Place(al); al.Show(); Pump();
            Capture(al, Path.Combine(outDir, "8_알림.png")); al.Close();

            f.ForceClose();
            return 0;
        }

        static void Place(Form f) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-6000, 100); f.ShowInTaskbar = false; }

        static void Pump() { for (int i = 0; i < 25; i++) { Application.DoEvents(); Thread.Sleep(15); } }

        static void Capture(Form f, string path)
        {
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(f.Handle, hdc, 2);
                    g.ReleaseHdc(hdc);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }

    // 이미 처리한(또는 처음 실행 때 있던) 판매현황 파일 기록
    static class SeenFiles
    {
        static string FilePath { get { return Path.Combine(AppPaths.DataDir, "처리한파일.txt"); } }

        public static bool Exists() { return File.Exists(FilePath); }

        public static string Key(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                return fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            }
            catch { return path.ToLowerInvariant(); }
        }

        public static HashSet<string> Load()
        {
            var set = new HashSet<string>();
            if (File.Exists(FilePath))
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8)) if (l.Trim().Length > 0) set.Add(l.Trim());
            return set;
        }

        public static void Add(IEnumerable<string> paths)
        {
            var lines = paths.Select(Key).ToList();
            File.AppendAllText(FilePath, lines.Count == 0 ? "" : string.Join(Environment.NewLine, lines) + Environment.NewLine, new UTF8Encoding(true));
        }
    }

    // ───────────────────────── 디자인 ─────────────────────────
    static class Theme
    {
        public static readonly Color Bg = Hex(0xF2F4F6);
        public static readonly Color Grey50 = Hex(0xF9FAFB);
        public static readonly Color Grey100 = Hex(0xF2F4F6);
        public static readonly Color Grey200 = Hex(0xE5E8EB);
        public static readonly Color Grey300 = Hex(0xD1D6DB);
        public static readonly Color Grey400 = Hex(0xB0B8C1);
        public static readonly Color Grey500 = Hex(0x8B95A1);
        public static readonly Color Grey600 = Hex(0x6B7684);
        public static readonly Color Grey700 = Hex(0x4E5968);
        public static readonly Color Grey800 = Hex(0x333D4B);
        public static readonly Color Grey900 = Hex(0x191F28);
        public static readonly Color Blue = Hex(0x3182F6);
        public static readonly Color BlueHover = Hex(0x1B64DA);
        public static readonly Color BluePressed = Hex(0x1957C2);
        public static readonly Color BlueLight = Hex(0xE8F3FF);
        public static readonly Color BlueLightHover = Hex(0xD6E9FF);
        public static readonly Color BlueDisabled = Hex(0x90C2FF);
        public static readonly Color Green = Hex(0x03B26C);
        public static readonly Color Orange = Hex(0xFE9800);
        public static readonly Color OrangeDark = Hex(0xE67700);
        public static readonly Color OrangeLight = Hex(0xFFF3E0);
        public static readonly Color Red = Hex(0xF04452);

        static Color Hex(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        static float scale;
        public static int S(int v)
        {
            if (scale == 0) { using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f; }
            return (int)Math.Round(v * scale);
        }

        static string family;
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font F(float size, bool bold)
        {
            if (family == null)
            {
                family = "맑은 고딕";
                try
                {
                    using (var fc = new InstalledFontCollection())
                        foreach (var ff in fc.Families)
                            if (ff.Name == "Pretendard" || ff.Name == "Pretendard Variable") { family = ff.Name; break; }
                }
                catch { }
            }
            string key = size + (bold ? "b" : "r");
            Font f;
            if (!fonts.TryGetValue(key, out f)) { f = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular); fonts[key] = f; }
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Rectangle r, int radius, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(color))
            using (var p = Round(new RectangleF(r.X, r.Y, r.Width, r.Height), radius)) g.FillPath(b, p);
        }

        public static Color ParentBack(Control c) { return c.Parent != null ? c.Parent.BackColor : Bg; }

        public static int TextHeight(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        }

        public static Label Text(string text, float size, bool bold, Color color)
        {
            return new Label { Text = text, Font = F(size, bold), ForeColor = color, AutoSize = true, UseMnemonic = false };
        }

        // 고정 크기, 줄바꿈 라벨
        public static Label Para(string text, float size, bool bold, Color color, int width)
        {
            var f = F(size, bold);
            return new Label { Text = text, Font = f, ForeColor = color, AutoSize = false, UseMnemonic = false, Size = new Size(width, TextHeight(text, f, width) + 2) };
        }

        public static Panel Spacer(int h) { return new Panel { Dock = DockStyle.Top, Height = S(h) }; }

        // 위에서부터 순서대로 쌓기 (fill은 남은 공간)
        public static void Stack(Control parent, Control fill, params Control[] tops)
        {
            if (fill != null) parent.Controls.Add(fill);
            for (int i = tops.Length - 1; i >= 0; i--) parent.Controls.Add(tops[i]);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // Windows 11: 제목 표시줄을 흰색으로
        public static void StyleWindow(Form f)
        {
            try
            {
                int caption = 0x00FFFFFF; DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
                int text = 0x00281F19; DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                int border = 0x00EBE8E5; DwmSetWindowAttribute(f.Handle, 34, ref border, 4);
            }
            catch { }
        }

        public static void StyleGrid(DataGridView g)
        {
            g.BorderStyle = BorderStyle.None;
            g.BackgroundColor = Color.White;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersDefaultCellStyle.BackColor = Color.White;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Grey500;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.White;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Grey500;
            g.ColumnHeadersDefaultCellStyle.Font = F(9.5f, true);
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(S(8), 0, S(8), 0);
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = S(44);
            g.RowHeadersVisible = false;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.GridColor = Grey100;
            g.DefaultCellStyle.Font = F(10.5f, false);
            g.DefaultCellStyle.ForeColor = Grey900;
            g.DefaultCellStyle.BackColor = Color.White;
            g.DefaultCellStyle.SelectionBackColor = BlueLight;
            g.DefaultCellStyle.SelectionForeColor = Grey900;
            g.DefaultCellStyle.Padding = new Padding(S(8), 0, S(8), 0);
            g.RowTemplate.Height = S(46);
            g.AllowUserToResizeRows = false;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = true;
            g.SelectionMode = DataGridViewSelectionMode.CellSelect;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            g.ShowCellToolTips = true;
            g.DataBindingComplete += (s, e) => g.ClearSelection();
            g.VisibleChanged += (s, e) => { if (g.Visible) g.ClearSelection(); };
        }
    }

    static class Ui
    {
        public static void OpenFolder(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
            else if (Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
        }

        public static void OpenUrl(string url)
        {
            try { Process.Start(url); }
            catch (Exception ex) { Alert(null, "브라우저를 열지 못했어요", ex.Message); }
        }

        public static void Alert(Form owner, string title, string message)
        {
            using (var a = new AlertForm(title, message, "확인", null))
            {
                if (owner != null && owner.Visible) a.ShowDialog(owner);
                else { a.StartPosition = FormStartPosition.CenterScreen; a.ShowDialog(); }
            }
        }
    }

    // ── 공통 컨트롤
    class TossForm : Form
    {
        public TossForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            Font = Theme.F(10f, false);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.StyleWindow(this);
        }
    }

    // 둥근 흰 카드
    class Card : Panel
    {
        public int Radius;

        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Radius = Theme.S(20);
            Padding = new Padding(Theme.S(24));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.ParentBack(this));
            Theme.FillRound(e.Graphics, new Rectangle(0, 0, Width, Height), Radius, BackColor);
        }
    }

    enum BtnKind { Primary, Secondary, Grey, White }

    class TossButton : Control, IButtonControl
    {
        public BtnKind Kind;
        bool hover, down;
        DialogResult dialogResult = DialogResult.None;

        public TossButton(string text, BtnKind kind, EventHandler onClick) : this(text, kind, onClick, false) { }

        public TossButton(string text, BtnKind kind, EventHandler onClick, bool large)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Kind = kind;
            Text = text;
            Font = Theme.F(large ? 11.5f : 10.5f, true);
            Cursor = Cursors.Hand;
            Height = Theme.S(large ? 54 : 44);
            Width = TextRenderer.MeasureText(text, Font).Width + Theme.S(large ? 48 : 36);
            Margin = new Padding(0, 0, Theme.S(8), 0);
            if (onClick != null) Click += onClick;
        }

        public DialogResult DialogResult { get { return dialogResult; } set { dialogResult = value; } }
        public void NotifyDefault(bool value) { }
        public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (dialogResult != DialogResult.None) { var f = FindForm(); if (f != null) f.DialogResult = dialogResult; }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) PerformClick();
            base.OnKeyUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color bg, fg;
            switch (Kind)
            {
                case BtnKind.Primary:
                    bg = !Enabled ? Theme.BlueDisabled : down ? Theme.BluePressed : hover ? Theme.BlueHover : Theme.Blue; fg = Color.White; break;
                case BtnKind.Secondary:
                    bg = down ? Theme.BlueLightHover : hover ? Theme.BlueLightHover : Theme.BlueLight; fg = Enabled ? Theme.BlueHover : Theme.BlueDisabled; break;
                case BtnKind.White:
                    bg = down ? Theme.Grey200 : hover ? Theme.Grey50 : Color.White; fg = Enabled ? Theme.Grey700 : Theme.Grey400; break;
                default:
                    bg = down ? Theme.Grey300 : hover ? Theme.Grey200 : Theme.Grey100; fg = Enabled ? Theme.Grey700 : Theme.Grey400; break;
            }
            var g = e.Graphics;
            g.Clear(Theme.ParentBack(this));
            Theme.FillRound(g, ClientRectangle, Theme.S(14), bg);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Color.FromArgb(120, Theme.Blue), Theme.S(2)))
                using (var p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), Theme.S(13))) g.DrawPath(pen, p);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, bg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    // 켜기/끄기 스위치
    class Toggle : Control
    {
        bool isChecked;
        public event EventHandler CheckedChanged;

        public Toggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(Theme.S(48), Theme.S(28));
            Cursor = Cursors.Hand;
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.ParentBack(this));
            Theme.FillRound(g, ClientRectangle, Height / 2, isChecked ? Theme.Blue : Theme.Grey300);
            int pad = Theme.S(3), d = Height - pad * 2;
            int x = isChecked ? Width - pad - d : pad;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, pad, d, d);
        }
    }

    // 회색 둥근 입력칸
    class InputBox : Panel
    {
        public readonly TextBox Box;
        bool focused;

        public InputBox(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Theme.S(46);
            Cursor = Cursors.IBeam;
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Grey100, ForeColor = Theme.Grey900, Font = Theme.F(10.5f, false), Text = text ?? "" };
            Controls.Add(Box);
            Box.GotFocus += (s, e) => { focused = true; Invalidate(); };
            Box.LostFocus += (s, e) => { focused = false; Invalidate(); };
            Click += (s, e) => Box.Focus();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Box == null) return;
            int pad = Theme.S(14);
            Box.SetBounds(pad, (Height - Box.Height) / 2, Math.Max(10, Width - pad * 2), Box.Height);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.ParentBack(this));
            Theme.FillRound(g, ClientRectangle, Theme.S(12), Theme.Grey100);
            if (focused)
            {
                float w = Theme.S(2);
                using (var pen = new Pen(Theme.Blue, w))
                using (var p = Theme.Round(new RectangleF(w / 2, w / 2, Width - w, Height - w), Theme.S(12) - w / 2)) g.DrawPath(pen, p);
            }
        }
    }

    // 상태 점
    class Dot : Control
    {
        Color color = Theme.Grey400;

        public Dot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Theme.S(20), Theme.S(20));
        }

        public Color DotColor { get { return color; } set { color = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.ParentBack(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var halo = new SolidBrush(Color.FromArgb(45, color))) g.FillEllipse(halo, 0, 0, Width - 1, Height - 1);
            int d = Width / 2, o = (Width - d) / 2;
            using (var b = new SolidBrush(color)) g.FillEllipse(b, o, o, d, d);
        }
    }

    // 왼쪽 메뉴 항목
    class NavItem : Control
    {
        bool selected, hover;

        public NavItem(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            Height = Theme.S(46);
            Dock = DockStyle.Top;
            Cursor = Cursors.Hand;
        }

        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Theme.ParentBack(this);
            g.Clear(back);
            Color fill = back;
            if (selected) fill = Theme.Grey100; else if (hover) fill = Theme.Grey50;
            if (fill != back) Theme.FillRound(g, ClientRectangle, Theme.S(12), fill);
            TextRenderer.DrawText(g, Text, Theme.F(11f, selected), new Rectangle(Theme.S(16), 0, Width - Theme.S(16), Height),
                selected ? Theme.Grey900 : Theme.Grey600, fill,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    // 눌러서 바로 가는 카드
    class ActionCard : Card
    {
        readonly string title, desc, glyph;
        readonly Color accent;
        bool hover;

        public ActionCard(string title, string desc, string glyph, Color accent, EventHandler onClick)
        {
            this.title = title; this.desc = desc; this.glyph = glyph; this.accent = accent;
            Cursor = Cursors.Hand;
            Click += onClick;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; BackColor = Theme.Grey50; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; BackColor = Color.White; base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            int icon = Theme.S(40), x = Theme.S(20), cy = Height / 2;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color iconBg = Color.FromArgb(30, accent);
            using (var b = new SolidBrush(iconBg)) g.FillEllipse(b, x, cy - icon / 2, icon, icon);
            Color mixed = Blend(BackColor, accent, 30);
            TextRenderer.DrawText(g, glyph, Theme.F(12f, true), new Rectangle(x, cy - icon / 2, icon, icon), accent, mixed,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int tx = x + icon + Theme.S(14), tw = Width - tx - Theme.S(36);
            TextRenderer.DrawText(g, title, Theme.F(11.5f, true), new Rectangle(tx, cy - Theme.S(24), tw, Theme.S(24)), Theme.Grey900, BackColor,
                TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, desc, Theme.F(9.5f, false), new Rectangle(tx, cy + Theme.S(2), tw, Theme.S(22)), Theme.Grey500, BackColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "›", Theme.F(16f, false), new Rectangle(Width - Theme.S(34), 0, Theme.S(20), Height), hover ? Theme.Grey600 : Theme.Grey400, BackColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        static Color Blend(Color back, Color fore, int alpha)
        {
            return Color.FromArgb((fore.R * alpha + back.R * (255 - alpha)) / 255, (fore.G * alpha + back.G * (255 - alpha)) / 255, (fore.B * alpha + back.B * (255 - alpha)) / 255);
        }
    }

    // 활동 기록 목록
    class LogList : ListBox
    {
        public class Entry { public string Time; public string Text; public bool Sub; public Color Color; }
        int lastWidth;

        public LogList()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            SelectionMode = SelectionMode.None;
            Font = Theme.F(10f, false);
            BackColor = Color.White;
        }

        public void AddEntry(DateTime time, string message)
        {
            bool sub = message.StartsWith("  ");
            string text = message.Trim();
            Color c = sub ? Theme.Grey700 : Theme.Grey900;
            if (text.StartsWith("⚠")) c = Theme.OrangeDark;
            else if (text.StartsWith("오류") || text.Contains("실패")) c = Theme.Red;
            var en = new Entry { Time = sub ? "" : time.ToString("MM.dd HH:mm"), Text = text, Sub = sub, Color = c };
            Items.Add(en);
            while (Items.Count > 500) Items.RemoveAt(0);
            if (IsHandleCreated) TopIndex = Items.Count - 1;
        }

        int TextWidth { get { return Math.Max(Theme.S(120), ClientSize.Width - Theme.S(104)); } }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var en = (Entry)Items[e.Index];
            int h = Theme.TextHeight(en.Text, Font, TextWidth - (en.Sub ? Theme.S(14) : 0)) + Theme.S(en.Sub ? 8 : 14);
            e.ItemHeight = Math.Min(255, h);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var en = (Entry)Items[e.Index];
            int top = e.Bounds.Y + Theme.S(en.Sub ? 2 : 8);
            if (en.Time.Length > 0)
                TextRenderer.DrawText(g, en.Time, Theme.F(9f, false), new Point(e.Bounds.X, top + Theme.S(1)), Theme.Grey500, Color.White);
            int x = e.Bounds.X + Theme.S(96) + (en.Sub ? Theme.S(14) : 0);
            TextRenderer.DrawText(g, en.Text, Font, new Rectangle(x, top, e.Bounds.Right - x - Theme.S(8), e.Bounds.Height), en.Color, Color.White,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!IsHandleCreated || ClientSize.Width == lastWidth) return;
            lastWidth = ClientSize.Width;
            var items = Items.Cast<object>().ToArray();
            BeginUpdate();
            Items.Clear();
            Items.AddRange(items);
            if (Items.Count > 0) TopIndex = Items.Count - 1;
            EndUpdate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            lastWidth = 0;
            OnResize(EventArgs.Empty);
        }
    }

    // 잠깐 떴다 사라지는 안내
    class Toast : Control
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 2200 };

        public Toast()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Visible = false;
            Font = Theme.F(10.5f, true);
            timer.Tick += (s, e) => { timer.Stop(); Visible = false; };
        }

        public void ShowText(string text)
        {
            if (Parent == null) return;
            Text = text;
            var sz = TextRenderer.MeasureText(text, Font);
            Size = new Size(sz.Width + Theme.S(56), Theme.S(50));
            Location = new Point((Parent.ClientSize.Width - Width) / 2, Parent.ClientSize.Height - Height - Theme.S(36));
            using (var p = Theme.Round(new RectangleF(0, 0, Width, Height), Height / 2f)) Region = new Region(p);
            Visible = true;
            BringToFront();
            Invalidate();
            timer.Stop(); timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Grey800);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.White, Theme.Grey800,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    // ───────────────────────── 메인 창 ─────────────────────────
    enum StatusKind { Watching, Off, Busy, Done, Warn, Error }

    class MainForm : TossForm
    {
        Settings settings;
        readonly bool startHidden, demo;
        bool reallyClose, busy, trayTipShown, uploading;
        List<string> lastTraceFiles = new List<string>();
        DateTime lastReminder = DateTime.MinValue;
        string lastCashFile, lastTraceFolder;

        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();

        readonly List<NavItem> navs = new List<NavItem>();
        readonly List<Panel> pages = new List<Panel>();
        Panel content;
        Toast toast;

        LogList logList;
        Label statusTitle, statusDesc;
        Dot statusDot;
        Toggle watchToggle;
        TossButton runButton, pickButton;
        DataGridView productGrid, customerGrid;
        DataTable productTable, customerTable;
        Label customerTip;
        readonly Dictionary<string, InputBox> settingBoxes = new Dictionary<string, InputBox>();
        Toggle deleteToggle, startupToggle, autoSendToggle;

        static int S(int v) { return Theme.S(v); }

        public MainForm(bool startHidden, Settings demoSettings)
        {
            this.startHidden = startHidden;
            demo = demoSettings != null;
            bool firstRun = false;
            if (demo) settings = demoSettings;
            else
            {
                firstRun = !Settings.Exists();
                settings = Settings.Load();
                if (firstRun)
                {
                    settings.Save();
                    SetStartup(true);
                }
            }

            Text = Program.AppTitle;
            BackColor = Theme.Bg;
            Size = new Size(S(1200), S(780));
            MinimumSize = new Size(S(940), S(620));
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            pages.Add(BuildHomePage());
            pages.Add(BuildProductPage());
            pages.Add(BuildCustomerPage());
            pages.Add(BuildSettingsPage());
            foreach (var p in pages) content.Controls.Add(p);
            toast = new Toast();
            content.Controls.Add(toast);
            Controls.Add(content);
            Controls.Add(BuildSidebar());
            ShowPage(0);

            if (!demo)
            {
                tray.Icon = Icon ?? SystemIcons.Application;
                tray.Text = Program.AppTitle;
                tray.Visible = true;
                var menu = new ContextMenuStrip { Font = Theme.F(10f, false) };
                menu.Items.Add("열기", null, (s, e) => ShowWindow());
                menu.Items.Add("지금 판매현황 확인", null, (s, e) => RunFromWatchFolders(false));
                menu.Items.Add("식약처 올리기 (추적이력)", null, (s, e) => StartFoodtraceUpload(null));
                menu.Items.Add("홈택스 열기 (현금영수증)", null, (s, e) => OpenHometax());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("종료", null, (s, e) => ForceClose());
                tray.ContextMenuStrip = menu;
                tray.DoubleClick += (s, e) => ShowWindow();
                tray.BalloonTipClicked += (s, e) => ShowWindow();

                debounce.Tick += (s, e) => { debounce.Stop(); RunFromWatchFolders(true); };
                clock.Interval = 30000;
                clock.Tick += (s, e) => CheckReminder();
                clock.Start();

                Log("프로그램 시작" + (firstRun ? " · 처음 실행이라 기본 설정을 만들고 Windows 시작 시 자동 실행을 켰어요" : ""));
                BaselineExistingFiles();
                StartWatching();
            }
            else
            {
                SetStatus("판매현황을 기다리고 있어요", "바탕화면, 다운로드 폴더를 지켜보는 중이에요", StatusKind.Watching);
            }
        }

        public void ForceClose() { reallyClose = true; Close(); }

        public void ShowToast(string text) { toast.ShowText(text); }

        public void DemoLog()
        {
            Log("프로그램 시작");
            Log("변환 시작: 판매현황내역_20261214113233703.xlsx, 판매현황내역_20261214113245744.xlsx");
            Log("  프로바이오틱스: 1건, 출고 1개");
            Log("  비타민C_LSF: 5건, 출고 14개 (실제 사업자번호 1건: 예시상사)");
            Log("  현금영수증: 5건, 합계 754,560원");
            Log("  ⚠ 판매현황내역_예시.xlsx: 등록되지 않은 품목이 있어 건너뛰었어요.");
            Log("  원본 2개를 휴지통으로 옮겼어요.");
            Log("홈택스 열기 · 업로드 파일 경로를 복사했어요");
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (startHidden)
            {
                Hide();
                // 시작 시 이미 받아 둔 판매현황이 있으면 처리
                debounce.Interval = 5000; debounce.Start();
            }
            else if (!demo && settings.AutoWatch)
            {
                // 창을 열었을 때도, 꺼져 있던 동안 받아 둔 판매현황이 있으면 처리
                debounce.Interval = 3000; debounce.Start();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!reallyClose && !demo && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!trayTipShown)
                {
                    tray.ShowBalloonTip(4000, Program.AppTitle, "창을 닫아도 작업 표시줄 아이콘에서 판매현황을 계속 지켜봐요. 완전히 끄려면 아이콘을 오른쪽 클릭 → 종료를 눌러 주세요.", ToolTipIcon.Info);
                    trayTipShown = true;
                }
                return;
            }
            StopWatching();
            tray.Visible = false;
            base.OnFormClosing(e);
        }

        void ShowWindow()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        // ── 왼쪽 메뉴
        Panel BuildSidebar()
        {
            var side = new Panel { Dock = DockStyle.Left, Width = S(232), BackColor = Color.White, Padding = new Padding(S(16), S(28), S(16), S(20)) };
            side.Paint += (s, e) => { using (var pen = new Pen(Theme.Grey200)) e.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height); };

            var brand = new Panel { Dock = DockStyle.Top, Height = S(78) };
            var logo = new PictureBox { Size = new Size(S(36), S(36)), Location = new Point(S(10), S(2)), SizeMode = PictureBoxSizeMode.Zoom };
            try { if (Icon != null) logo.Image = Icon.ToBitmap(); } catch { }
            var name = Theme.Text("굿밸런스", 14f, true, Theme.Grey900); name.Location = new Point(S(54), S(0));
            var sub = Theme.Text("데일리 자동화", 9.5f, false, Theme.Grey500); sub.Location = new Point(S(56), S(26));
            brand.Controls.Add(logo); brand.Controls.Add(name); brand.Controls.Add(sub);

            string[] labels = { "홈", "제품 관리", "거래처 관리", "설정" };
            var tops = new List<Control> { brand };
            for (int i = 0; i < labels.Length; i++)
            {
                var n = new NavItem(labels[i]);
                int idx = i;
                n.Click += (s, e) => ShowPage(idx);
                navs.Add(n);
                tops.Add(n);
                tops.Add(Theme.Spacer(4));
            }
            var foot = new Label
            {
                Dock = DockStyle.Bottom, AutoSize = false, Height = S(48), ForeColor = Theme.Grey500, Font = Theme.F(9f, false), Padding = new Padding(S(10), 0, 0, 0),
                Text = "창을 닫아도 작업 표시줄 아이콘에서\r\n판매현황을 계속 지켜봐요"
            };
            side.Controls.Add(foot);
            Theme.Stack(side, null, tops.ToArray());
            return side;
        }

        public void ShowPage(int index)
        {
            for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == index;
            for (int i = 0; i < navs.Count; i++) navs[i].Selected = i == index;
        }

        static Panel NewPage()
        {
            return new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(S(40), S(34), S(40), S(32)), Visible = false };
        }

        static Panel PageHeader(string title, string subtitle, params Control[] buttons)
        {
            var head = new Panel { Dock = DockStyle.Top, Height = S(92) };
            var t = Theme.Text(title, 20f, true, Theme.Grey900); t.Location = new Point(0, 0);
            var st = Theme.Text(subtitle, 10.5f, false, Theme.Grey600); st.Location = new Point(S(2), S(46));
            if (buttons.Length > 0)
            {
                var btns = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new Padding(0, S(4), 0, 0) };
                foreach (var b in buttons) btns.Controls.Add(b);
                if (buttons.Length > 0) buttons[buttons.Length - 1].Margin = new Padding(0);
                head.Controls.Add(btns);
            }
            head.Controls.Add(t);
            head.Controls.Add(st);
            return head;
        }

        static Card TipCard(string text, out Label label)
        {
            var card = new Card { Dock = DockStyle.Top, Padding = new Padding(S(24), S(18), S(24), S(14)) };
            label = new Label { Dock = DockStyle.Fill, Text = text, Font = Theme.F(10f, false), ForeColor = Theme.Grey700, UseMnemonic = false };
            card.Controls.Add(label);
            return card;
        }

        // ── 홈
        Panel BuildHomePage()
        {
            var page = NewPage();
            var header = PageHeader("판매현황 변환", "이카운트 판매현황을 바탕화면이나 다운로드에 저장하면 알아서 변환해요");

            int cw = S(900);
            var status = new Card { Dock = DockStyle.Top, Height = S(96), Width = cw };
            statusDot = new Dot { Location = new Point(S(24), S(25)) };
            statusTitle = new Label { AutoSize = false, Location = new Point(S(54), S(20)), Size = new Size(cw - S(54) - S(200), S(30)), Font = Theme.F(13f, true), ForeColor = Theme.Grey900, AutoEllipsis = true, UseMnemonic = false };
            statusDesc = new Label { AutoSize = false, Location = new Point(S(55), S(54)), Size = new Size(cw - S(55) - S(200), S(24)), Font = Theme.F(10f, false), ForeColor = Theme.Grey600, AutoEllipsis = true, UseMnemonic = false };
            watchToggle = new Toggle { Checked = settings.AutoWatch };
            var watchLabel = Theme.Text("자동 감시", 10.5f, true, Theme.Grey700);
            int watchLabelW = TextRenderer.MeasureText("자동 감시", watchLabel.Font).Width;
            status.Resize += (s, e) =>
            {
                int w = status.Width;
                watchToggle.Location = new Point(w - S(28) - watchToggle.Width, S(34));
                watchLabel.Location = new Point(watchToggle.Left - S(10) - watchLabelW, S(37));
                statusTitle.Width = Math.Max(S(100), watchLabel.Left - S(20) - statusTitle.Left);
                statusDesc.Width = statusTitle.Width;
            };
            watchToggle.CheckedChanged += (s, e) =>
            {
                settings.AutoWatch = watchToggle.Checked;
                if (demo) return;
                settings.Save(); StartWatching();
                ShowToast(settings.AutoWatch ? "자동 감시를 켰어요" : "자동 감시를 껐어요");
            };
            status.Controls.AddRange(new Control[] { statusDot, statusTitle, statusDesc, watchLabel, watchToggle });

            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(58), WrapContents = false };
            runButton = new TossButton("지금 확인하고 변환하기", BtnKind.Primary, (s, e) => RunFromWatchFolders(false), true);
            pickButton = new TossButton("파일 직접 선택해서 변환", BtnKind.White, (s, e) => PickAndRun(), true);
            actions.Controls.Add(runButton);
            actions.Controls.Add(pickButton);

            var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = S(92), ColumnCount = 3, RowCount = 1 };
            for (int i = 0; i < 3; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var c1 = new ActionCard("홈택스 열기", "현금영수증 일괄발급", "₩", Theme.Blue, (s, e) => OpenHometax()) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, S(8), 0) };
            var c2 = new ActionCard("식약처 올리기", "추적이력 자동 업로드", "식", Theme.Green, (s, e) => StartFoodtraceUpload(null)) { Dock = DockStyle.Fill, Margin = new Padding(S(4), 0, S(4), 0) };
            var c3 = new ActionCard("현금영수증 폴더", "홈택스 업로드 파일", "영", Theme.Orange, (s, e) => Ui.OpenFolder(lastCashFile ?? settings.OutputRoot)) { Dock = DockStyle.Fill, Margin = new Padding(S(8), 0, 0, 0) };
            cards.Controls.Add(c1, 0, 0); cards.Controls.Add(c2, 1, 0); cards.Controls.Add(c3, 2, 0);

            var logCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(26), S(22), S(16), S(14)) };
            var logHead = new Panel { Dock = DockStyle.Top, Height = S(40) };
            logHead.Controls.Add(Theme.Text("최근 활동", 12.5f, true, Theme.Grey900));
            logList = new LogList { Dock = DockStyle.Fill };
            Theme.Stack(logCard, logList, logHead);

            Theme.Stack(page, logCard, header, status, Theme.Spacer(16), actions, Theme.Spacer(14), cards, Theme.Spacer(16));
            return page;
        }

        void Log(string message)
        {
            Logger.Write(message);
            if (logList != null) logList.AddEntry(DateTime.Now, message);
        }

        void SetStatus(string title, string desc, StatusKind kind)
        {
            if (statusTitle == null) return;
            statusTitle.Text = title;
            statusDesc.Text = desc ?? "";
            Color c;
            switch (kind)
            {
                case StatusKind.Watching: c = Theme.Green; break;
                case StatusKind.Busy: c = Theme.Blue; break;
                case StatusKind.Done: c = Theme.Blue; break;
                case StatusKind.Warn: c = Theme.Orange; break;
                case StatusKind.Error: c = Theme.Red; break;
                default: c = Theme.Grey400; break;
            }
            statusDot.DotColor = c;
        }

        string WatchDescription()
        {
            if (!settings.AutoWatch) return "자동 감시가 꺼져 있어요. 오른쪽 스위치로 켤 수 있어요";
            if (watchers.Count == 0) return "감시할 폴더를 찾지 못했어요. [설정]에서 확인해 주세요";
            return string.Join(", ", watchers.Select(w => FolderLabel(w.Path))) + " 폴더를 지켜보는 중이에요";
        }

        static string FolderLabel(string path)
        {
            string n = Path.GetFileName(path.TrimEnd('\\'));
            if (string.Equals(n, "Desktop", StringComparison.OrdinalIgnoreCase)) return "바탕화면";
            if (string.Equals(n, "Downloads", StringComparison.OrdinalIgnoreCase)) return "다운로드";
            return n;
        }

        // ── 제품 관리
        Panel BuildProductPage()
        {
            var page = NewPage();
            var header = PageHeader("제품 관리", "이카운트 품목명을 식약처 제품명과 추적관리번호로 바꿔 넣어요",
                new TossButton("되돌리기", BtnKind.White, (s, e) => { LoadProducts(); ShowToast("저장하기 전 상태로 되돌렸어요"); }),
                new TossButton("저장하기", BtnKind.Primary, (s, e) => SaveProducts()));

            Label tipLabel;
            var tip = TipCard(
                "인식 키워드 · 이카운트 품목명에 이 글자가 있으면 그 제품으로 봐요. 띄어쓰기는 무시하고, 여러 개가 맞으면 긴 키워드가 먼저예요.\r\n" +
                "식약처 제품명 · 식품이력추적관리번호 · 추적이력 파일에 그대로 들어가요. 번호가 바뀌면 여기서 고치고 [저장하기]를 눌러 주세요.\r\n" +
                "파일 이름 · 결과 파일 이름 앞부분이에요. 예) 비타민C_LSF → 비타민C_LSF_추적이력_날짜.xlsx", out tipLabel);
            tip.Height = S(98);

            productTable = new DataTable();
            productTable.Columns.Add(Product.Header[0], typeof(bool));
            for (int i = 1; i < Product.Header.Length; i++) productTable.Columns.Add(Product.Header[i], typeof(string));
            productGrid = MakeGrid(productTable);
            productGrid.DataBindingComplete += (s, e) =>
            {
                if (productGrid.Columns.Count < 5) return;
                productGrid.Columns[0].FillWeight = 8;
                productGrid.Columns[1].FillWeight = 62;
                productGrid.Columns[2].FillWeight = 110;
                productGrid.Columns[3].FillWeight = 64;
                productGrid.Columns[4].FillWeight = 44;
                productGrid.Columns[0].AutoSizeMode = DataGridViewAutoSizeColumnMode.None; productGrid.Columns[0].Width = S(64);
                productGrid.Columns[3].AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
                productGrid.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
            };
            LoadProducts();

            var gridCard = GridCard(productGrid,
                new TossButton("+ 제품 추가", BtnKind.Secondary, (s, e) => AddGridRow(productGrid, productTable, new object[] { true, "", "", "", "" }, 1)),
                new TossButton("선택한 줄 삭제", BtnKind.Grey, (s, e) => DeleteGridRows(productGrid)));

            Theme.Stack(page, gridCard, header, tip, Theme.Spacer(16));
            return page;
        }

        static DataGridView MakeGrid(DataTable table)
        {
            var g = new DataGridView { Dock = DockStyle.Fill };
            Theme.StyleGrid(g);
            g.DataSource = table;
            return g;
        }

        static Card GridCard(DataGridView grid, params Control[] buttons)
        {
            var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(S(16), S(12), S(16), S(14)) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = S(58), WrapContents = false, Padding = new Padding(S(4), S(12), 0, 0) };
            foreach (var b in buttons) bar.Controls.Add(b);
            card.Controls.Add(grid);
            card.Controls.Add(bar);
            return card;
        }

        static void AddGridRow(DataGridView grid, DataTable table, object[] values, int focusColumn)
        {
            grid.EndEdit();
            table.Rows.Add(values);
            int r = grid.Rows.Count - 1;
            if (r < 0) return;
            grid.CurrentCell = grid.Rows[r].Cells[focusColumn];
            grid.FirstDisplayedScrollingRowIndex = r;
            grid.Focus();
            grid.BeginEdit(true);
        }

        static void DeleteGridRows(DataGridView grid)
        {
            grid.EndEdit();
            var rows = grid.SelectedCells.Cast<DataGridViewCell>().Select(c => c.RowIndex).Distinct().OrderByDescending(i => i).ToList();
            foreach (int i in rows)
            {
                var view = grid.Rows[i].DataBoundItem as DataRowView;
                if (view != null) view.Delete();
            }
        }

        void LoadProducts()
        {
            productTable.Rows.Clear();
            foreach (var p in Product.Load())
                productTable.Rows.Add(p.Enabled, p.Keyword, p.ReportName, p.TraceNo, p.FilePrefix);
            productTable.AcceptChanges();
        }

        void SaveProducts()
        {
            productGrid.EndEdit();
            var list = new List<Product>();
            foreach (DataRow r in productTable.Rows)
            {
                if (r.RowState == DataRowState.Deleted) continue;
                var p = new Product
                {
                    Enabled = r[0] is bool ? (bool)r[0] : true,
                    Keyword = Convert.ToString(r[1]).Trim(),
                    ReportName = Convert.ToString(r[2]).Trim(),
                    TraceNo = Convert.ToString(r[3]).Trim(),
                    FilePrefix = Convert.ToString(r[4]).Trim()
                };
                if (p.Keyword.Length == 0 && p.ReportName.Length == 0 && p.TraceNo.Length == 0 && p.FilePrefix.Length == 0) continue;
                string err = Product.Validate(p);
                if (err != null) { Ui.Alert(this, "확인해 주세요", (p.Keyword.Length > 0 ? p.Keyword : "새 제품") + "\n" + err); return; }
                list.Add(p);
            }
            var dupKey = list.GroupBy(p => p.Keyword.Replace(" ", "").ToUpperInvariant()).FirstOrDefault(g => g.Count() > 1);
            if (dupKey != null) { Ui.Alert(this, "인식 키워드가 겹쳐요", dupKey.First().Keyword); return; }
            var dupFile = list.GroupBy(p => p.FilePrefix).FirstOrDefault(g => g.Count() > 1);
            if (dupFile != null) { Ui.Alert(this, "파일 이름이 겹쳐요", dupFile.Key); return; }
            Product.Save(list);
            LoadProducts();
            Log("제품 목록 저장 (" + list.Count + "개)");
            ShowToast("제품 " + list.Count + "개를 저장했어요");
        }

        // ── 거래처 관리
        Panel BuildCustomerPage()
        {
            var page = NewPage();
            var header = PageHeader("거래처 관리", "기준 수량 이상 나간 거래처는 실제 사업자등록번호와 주소를 넣어요",
                new TossButton("되돌리기", BtnKind.White, (s, e) => { LoadCustomers(); ShowToast("저장하기 전 상태로 되돌렸어요"); }),
                new TossButton("저장하기", BtnKind.Primary, (s, e) => SaveCustomers()));

            var tip = TipCard("", out customerTip);
            tip.Height = S(96);

            customerTable = new DataTable();
            customerTable.Columns.Add("거래처명", typeof(string));
            customerTable.Columns.Add("사업자등록번호", typeof(string));
            customerTable.Columns.Add("주소", typeof(string));
            customerGrid = MakeGrid(customerTable);
            customerGrid.DataBindingComplete += (s, e) =>
            {
                if (customerGrid.Columns.Count < 3) return;
                customerGrid.Columns[0].FillWeight = 45; customerGrid.Columns[1].FillWeight = 26; customerGrid.Columns[2].FillWeight = 90;
            };
            LoadCustomers();

            var gridCard = GridCard(customerGrid,
                new TossButton("+ 거래처 추가", BtnKind.Secondary, (s, e) => AddGridRow(customerGrid, customerTable, new object[] { "", "", "" }, 0)),
                new TossButton("선택한 줄 삭제", BtnKind.Grey, (s, e) => DeleteGridRows(customerGrid)));

            Theme.Stack(page, gridCard, header, tip, Theme.Spacer(16));
            return page;
        }

        void LoadCustomers()
        {
            customerTable.Rows.Clear();
            var store = new CustomerStore(settings.CustomerFile);
            foreach (var c in store.Items) customerTable.Rows.Add(c.Name, c.BizNo, c.Address);
            customerTable.AcceptChanges();
            customerTip.Text = "같은 날 같은 거래처에 한 제품이 " + settings.Threshold + "개 이상(묶음 EA 반영) 나가면 여기 있는 실제 사업자등록번호와 주소를 넣어요. " +
                               "처음 보는 거래처면 변환할 때 입력 창이 떠요.\r\n파일  " + settings.CustomerFile;
        }

        void SaveCustomers()
        {
            customerGrid.EndEdit();
            var store = new CustomerStore(settings.CustomerFile);
            store.Items.Clear();
            foreach (DataRow r in customerTable.Rows)
            {
                if (r.RowState == DataRowState.Deleted) continue;
                var c = new CustomerInfo { Name = Convert.ToString(r[0]).Trim(), BizNo = Convert.ToString(r[1]).Trim(), Address = Convert.ToString(r[2]).Trim() };
                if (c.Name.Length == 0 && c.BizNo.Length == 0 && c.Address.Length == 0) continue;
                string err = CustomerStore.Validate(c);
                if (err != null) { Ui.Alert(this, "확인해 주세요", err); return; }
                c.BizNo = CustomerStore.FormatBizNo(c.BizNo);
                store.Items.Add(c);
            }
            store.Save();
            LoadCustomers();
            Log("거래처 목록 저장 (" + store.Items.Count + "곳)");
            ShowToast("거래처 " + store.Items.Count + "곳을 저장했어요");
        }

        // ── 설정
        Panel BuildSettingsPage()
        {
            var page = NewPage();
            var header = PageHeader("설정", "감시 폴더, 변환 규칙, 자동 실행을 바꿀 수 있어요",
                new TossButton("데이터 폴더 열기", BtnKind.White, (s, e) => Ui.OpenFolder(AppPaths.DataDir)),
                new TossButton("저장하기", BtnKind.Primary, (s, e) => SaveSettings()));

            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(0, 0, S(12), 0) };

            int y;
            var c1 = NewSection("파일 위치", out y);
            AddInputRow(c1, ref y, "감시폴더", "판매현황 감시 폴더", "원본을 가져오는 곳 · ; 로 구분", settings.WatchFolders, "add-folder");
            AddInputRow(c1, ref y, "저장위치", "결과 저장 위치", "변환 파일을 넣어 주는 곳", settings.OutputRoot, "folder");
            AddInputRow(c1, ref y, "거래처파일", "거래처 정보 파일", "csv 파일", settings.CustomerFile, "file");
            c1.Height = y + S(12);

            var c2 = NewSection("변환 규칙", out y);
            AddInputRow(c2, ref y, "현금영수증판별문구", "현금영수증 판별 문구", "판매현황 1행에 있으면 현금영수증", settings.CashKeyword);
            AddInputRow(c2, ref y, "실제사업자번호기준수량", "실제 사업자번호 기준 수량", "이 수량 이상이면 실제 번호", settings.Threshold.ToString());
            AddInputRow(c2, ref y, "기본사업자번호", "기준 미만 사업자번호", "000-00-00000", settings.DefaultBizNo);
            AddInputRow(c2, ref y, "현금영수증발급수단번호", "현금영수증 발급수단번호", null, settings.CashIssueNo);
            c2.Height = y + S(12);

            var c3 = NewSection("자동화", out y);
            AddInputRow(c3, ref y, "홈택스주소", "홈택스 주소", null, settings.HometaxUrl);
            AddInputRow(c3, ref y, "감지후대기초", "파일 감지 후 대기 (초)", "3초 이상", settings.WaitSeconds.ToString());
            AddInputRow(c3, ref y, "평일알림시각", "평일 알림 시각", "예) 09:30 · 빈칸이면 꺼요", settings.ReminderTime);
            deleteToggle = new Toggle { Checked = settings.DeleteOriginals };
            AddToggleRow(c3, ref y, "변환 후 원본을 휴지통으로 옮기기", deleteToggle);
            startupToggle = new Toggle { Checked = demo ? true : IsStartupEnabled() };
            AddToggleRow(c3, ref y, "Windows 시작 시 자동 실행", startupToggle);
            c3.Height = y + S(16);

            var c4 = NewSection("식약처 자동 올리기", out y);
            AddInputRow(c4, ref y, "식약처아이디", "식약처 아이디", "식품이력관리시스템 사용자ID", settings.FoodtraceId);
            bool hasPw = !string.IsNullOrEmpty(Secret.Unprotect(settings.FoodtracePw));
            AddInputRow(c4, ref y, "식약처비밀번호", "식약처 비밀번호", hasPw ? "저장되어 있어요 · 바꿀 때만 입력" : "이 PC에만 암호화해서 저장해요", "");
            settingBoxes["식약처비밀번호"].Box.UseSystemPasswordChar = true;
            AddInputRow(c4, ref y, "식약처주소", "식약처 사이트 주소", null, settings.FoodtraceUrl);
            autoSendToggle = new Toggle { Checked = settings.FoodtraceAutoSend };
            AddToggleRow(c4, ref y, "검증 통과하면 바로 전송 (확인 창 없이)", autoSendToggle);
            var note = Theme.Text("같은 내용은 두 번 보내지 않아요 · 검증 오류가 있으면 보내지 않아요", 9f, false, Theme.Grey500);
            note.Location = new Point(S(28), y - S(14));
            c4.Controls.Add(note);
            y += S(16);
            c4.Height = y + S(12);

            Theme.Stack(body, null, c1, Theme.Spacer(16), c2, Theme.Spacer(16), c3, Theme.Spacer(16), c4, Theme.Spacer(8));
            Theme.Stack(page, body, header);
            return page;
        }

        static Card NewSection(string title, out int y)
        {
            var c = new Card { Dock = DockStyle.Top, Width = S(900) };
            var t = Theme.Text(title, 12.5f, true, Theme.Grey900);
            t.Location = new Point(S(28), S(24));
            c.Controls.Add(t);
            y = S(70);
            return c;
        }

        // browse: "add-folder"(폴더 추가), "folder"(폴더 바꾸기), "file"(파일 고르기), null(없음)
        void AddInputRow(Card c, ref int y, string key, string label, string hint, string value, string browse = null)
        {
            int btnW = browse == null ? 0 : S(108);
            var l = Theme.Text(label, 10.5f, false, Theme.Grey800);
            l.Location = new Point(S(28), y + (hint == null ? S(12) : S(3)));
            c.Controls.Add(l);
            if (hint != null)
            {
                var h = Theme.Text(hint, 9f, false, Theme.Grey500);
                h.Location = new Point(S(28), y + S(25));
                c.Controls.Add(h);
            }
            var box = new InputBox(value) { Location = new Point(S(290), y) };
            box.Width = c.Width - S(290) - S(28) - btnW;
            c.Controls.Add(box);
            TossButton btn = null;
            if (browse != null)
            {
                btn = new TossButton(browse == "add-folder" ? "폴더 추가" : browse == "folder" ? "폴더 고르기" : "파일 고르기", BtnKind.Grey, (s, e) => Browse(box, browse));
                btn.Width = btnW - S(8);
                btn.Height = box.Height;
                btn.Location = new Point(box.Right + S(8), y);
                c.Controls.Add(btn);
            }
            c.Resize += (s, e) =>
            {
                box.Width = Math.Max(S(120), c.Width - S(290) - S(28) - btnW);
                if (btn != null) btn.Left = box.Right + S(8);
            };
            settingBoxes[key] = box;
            y += S(60);
        }

        void Browse(InputBox box, string mode)
        {
            if (mode == "file")
            {
                using (var dlg = new OpenFileDialog { Filter = "거래처 정보 (*.csv)|*.csv", Title = "거래처 정보 파일을 골라 주세요" })
                {
                    try { string cur = Settings.ResolveFolder(box.Box.Text); if (File.Exists(cur)) dlg.InitialDirectory = Path.GetDirectoryName(cur); } catch { }
                    if (dlg.ShowDialog(this) == DialogResult.OK) box.Box.Text = dlg.FileName;
                }
                return;
            }
            using (var dlg = new FolderBrowserDialog { Description = mode == "add-folder" ? "판매현황을 저장하는 폴더를 골라 주세요" : "결과를 저장할 폴더를 골라 주세요", ShowNewFolderButton = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (mode == "add-folder")
                {
                    var list = new Settings { WatchFolders = box.Box.Text }.WatchFolderList().ToList();
                    if (!list.Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase)) list.Add(dlg.SelectedPath);
                    box.Box.Text = string.Join(";", list);
                }
                else box.Box.Text = dlg.SelectedPath;
            }
        }

        static void AddToggleRow(Card c, ref int y, string label, Toggle t)
        {
            var l = Theme.Text(label, 10.5f, false, Theme.Grey800);
            l.Location = new Point(S(28), y + S(12));
            t.Location = new Point(S(290), y + S(9));
            c.Controls.Add(l);
            c.Controls.Add(t);
            y += S(50);
        }

        void SaveSettings()
        {
            int threshold, wait;
            if (!int.TryParse(settingBoxes["실제사업자번호기준수량"].Box.Text.Trim(), out threshold) || threshold < 1)
            { Ui.Alert(this, "확인해 주세요", "기준 수량은 1 이상의 숫자로 넣어 주세요."); return; }
            if (!int.TryParse(settingBoxes["감지후대기초"].Box.Text.Trim(), out wait) || wait < 3)
            { Ui.Alert(this, "확인해 주세요", "대기 시간은 3초 이상으로 넣어 주세요."); return; }
            string remind = settingBoxes["평일알림시각"].Box.Text.Trim();
            TimeSpan ts;
            if (remind.Length > 0 && !TimeSpan.TryParse(remind, out ts))
            { Ui.Alert(this, "확인해 주세요", "알림 시각은 09:30 처럼 넣어 주세요. 빈칸이면 알림을 꺼요."); return; }
            string bizDefault = CustomerStore.FormatBizNo(settingBoxes["기본사업자번호"].Box.Text);
            if (bizDefault == null) { Ui.Alert(this, "확인해 주세요", "기본 사업자번호는 000-00-00000 형식으로 넣어 주세요."); return; }

            var watchList = new Settings { WatchFolders = settingBoxes["감시폴더"].Box.Text }.WatchFolderList();
            if (watchList.Length == 0) { Ui.Alert(this, "확인해 주세요", "감시 폴더를 하나 이상 넣어 주세요. [폴더 추가]로 고를 수 있어요."); return; }
            var missing = watchList.Where(p => !Directory.Exists(p)).ToList();
            if (missing.Count > 0) { Ui.Alert(this, "폴더를 찾지 못했어요", string.Join("\n", missing) + "\n\n[폴더 추가]로 골라 주세요. '바탕화면', '다운로드'라고만 써도 돼요."); return; }
            string outRoot = Settings.ResolveFolder(settingBoxes["저장위치"].Box.Text);
            if (outRoot.Length == 0) { Ui.Alert(this, "확인해 주세요", "결과 저장 위치를 넣어 주세요."); return; }

            settings.WatchFolders = string.Join(";", watchList);
            settings.OutputRoot = outRoot;
            settingBoxes["감시폴더"].Box.Text = settings.WatchFolders;
            settingBoxes["저장위치"].Box.Text = settings.OutputRoot;
            settings.CustomerFile = settingBoxes["거래처파일"].Box.Text.Trim();
            settings.CashKeyword = settingBoxes["현금영수증판별문구"].Box.Text.Trim();
            settings.Threshold = threshold;
            settings.DefaultBizNo = bizDefault;
            settings.CashIssueNo = settingBoxes["현금영수증발급수단번호"].Box.Text.Trim();
            settings.HometaxUrl = settingBoxes["홈택스주소"].Box.Text.Trim();
            settings.WaitSeconds = wait;
            settings.ReminderTime = remind;
            settings.DeleteOriginals = deleteToggle.Checked;
            settings.FoodtraceId = settingBoxes["식약처아이디"].Box.Text.Trim();
            settings.FoodtraceAutoSend = autoSendToggle.Checked;
            string ftUrl = settingBoxes["식약처주소"].Box.Text.Trim();
            settings.FoodtraceUrl = ftUrl.Length > 0 ? ftUrl : FoodtraceUploader.DefaultUrl;
            string newPw = settingBoxes["식약처비밀번호"].Box.Text;
            if (newPw.Length > 0)
            {
                settings.FoodtracePw = Secret.Protect(newPw);
                settingBoxes["식약처비밀번호"].Box.Text = "";
            }
            if (demo) return;
            settings.Save();
            SetStartup(startupToggle.Checked);
            LoadCustomers();
            StartWatching();
            Log("설정 저장");
            ShowToast("설정을 저장했어요");
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "GoodBalanceDailyAutomation";

        static bool IsStartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null;
        }

        static void SetStartup(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --startup");
                    else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
                }
            }
            catch (Exception ex) { Logger.Write("시작프로그램 설정 실패: " + ex.Message); }
        }

        // ── 감시
        void StartWatching()
        {
            StopWatching();
            if (!settings.AutoWatch) { SetStatus("자동 감시가 꺼져 있어요", WatchDescription(), StatusKind.Off); return; }
            foreach (var folder in settings.WatchFolderList())
            {
                if (!Directory.Exists(folder)) { Log("감시 폴더 없음: " + folder); continue; }
                var w = new FileSystemWatcher(folder, "*.xlsx") { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                w.Created += OnFileEvent;
                w.Changed += OnFileEvent;
                w.Renamed += OnFileEvent;
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
            if (watchers.Count > 0) SetStatus("판매현황을 기다리고 있어요", WatchDescription(), StatusKind.Watching);
            else SetStatus("감시할 폴더가 없어요", WatchDescription(), StatusKind.Warn);
        }

        void StopWatching()
        {
            foreach (var w in watchers) { w.EnableRaisingEvents = false; w.Dispose(); }
            watchers.Clear();
        }

        static bool IsSalesFile(string path)
        {
            string n = Path.GetFileName(path);
            return n.StartsWith("판매현황") && n.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("~$");
        }

        void OnFileEvent(object sender, FileSystemEventArgs e)
        {
            if (!IsSalesFile(e.FullPath)) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    debounce.Stop();
                    debounce.Interval = Math.Max(3, settings.WaitSeconds) * 1000;
                    debounce.Start();
                    SetStatus("판매현황 파일을 찾았어요", settings.WaitSeconds + "초 뒤에 변환해요. 다른 파일도 받는 중이면 조금 더 기다려요", StatusKind.Busy);
                }));
            }
            catch { }
        }

        List<string> AllSalesFiles()
        {
            var list = new List<string>();
            foreach (var folder in settings.WatchFolderList())
            {
                if (!Directory.Exists(folder)) continue;
                list.AddRange(Directory.GetFiles(folder, "판매현황*.xlsx").Where(IsSalesFile));
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(File.GetLastWriteTime).ToList();
        }

        // 아직 처리하지 않은 판매현황 (같은 파일명이 바탕화면·다운로드에 함께 있으면 하나만 변환)
        List<string> FindSalesFiles(out List<string> duplicates)
        {
            var seen = SeenFiles.Load();
            var result = new List<string>();
            duplicates = new List<string>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in AllSalesFiles())
            {
                if (seen.Contains(SeenFiles.Key(f))) continue;
                if (names.Add(Path.GetFileName(f))) result.Add(f); else duplicates.Add(f);
            }
            return result;
        }

        void BaselineExistingFiles()
        {
            if (SeenFiles.Exists()) return;
            var existing = AllSalesFiles();
            SeenFiles.Add(existing);
            if (existing.Count > 0)
                Log("처음 실행: 이미 있던 판매현황 " + existing.Count + "개는 지난 파일로 보고 변환하지 않아요. 필요하면 [파일 직접 선택해서 변환]을 눌러 주세요.");
        }

        static bool IsReady(string path)
        {
            try { using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; }
            catch { return false; }
        }

        void RunFromWatchFolders(bool automatic)
        {
            if (busy || demo) return;
            List<string> duplicates;
            var files = FindSalesFiles(out duplicates);
            if (files.Count == 0)
            {
                if (!automatic) Ui.Alert(this, "새 판매현황이 없어요", "감시 폴더에 아직 변환하지 않은 이카운트 판매현황 엑셀(판매현황*.xlsx)이 없어요.\n이미 변환한 파일을 다시 변환하려면 [파일 직접 선택해서 변환]을 눌러 주세요.");
                StartWatching();
                return;
            }
            if (files.Any(f => !IsReady(f)))
            {
                // 다운로드가 덜 끝났거나 엑셀에서 열려 있음 → 잠시 뒤 다시
                debounce.Interval = 10000; debounce.Start();
                SetStatus("파일이 아직 열려 있어요", "10초 뒤에 다시 확인해요. 엑셀에서 열어 두셨다면 닫아 주세요", StatusKind.Warn);
                return;
            }
            RunConversion(files, automatic, duplicates);
        }

        void PickAndRun()
        {
            if (demo) return;
            using (var dlg = new OpenFileDialog { Filter = "이카운트 판매현황 엑셀 (*.xlsx)|*.xlsx", Multiselect = true, Title = "변환할 판매현황 엑셀을 모두 선택해 주세요" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                RunConversion(dlg.FileNames.ToList(), false, new List<string>());
            }
        }

        void RunConversion(List<string> files, bool automatic, List<string> duplicates)
        {
            if (busy) return;
            busy = true;
            debounce.Stop();
            Cursor = Cursors.WaitCursor;
            runButton.Enabled = pickButton.Enabled = false;
            StatusKind endKind = StatusKind.Done;
            string endTitle = null, endDesc = null;
            try
            {
                if (automatic) ShowWindow();
                ShowPage(0);
                SetStatus("변환하고 있어요", files.Count + "개 파일을 확인하는 중이에요", StatusKind.Busy);
                Update();
                Log("변환 시작: " + string.Join(", ", files.Select(Path.GetFileName)));
                settings = Settings.Load();
                var store = new CustomerStore(settings.CustomerFile);
                var conv = new Converter(settings, Product.Load(), store, AskCustomer);
                var result = conv.Run(files, DateTime.Now);

                foreach (var l in result.Lines) Log("  " + l);
                foreach (var w in result.Warnings) Log("  ⚠ " + w);

                // 다시 변환하지 않도록 기록 (경고로 건너뛴 파일도 기록해서 같은 경고가 반복되지 않게 함)
                var usedNames = new HashSet<string>(result.UsedSources.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
                var usedDuplicates = duplicates.Where(d => usedNames.Contains(Path.GetFileName(d))).ToList();
                SeenFiles.Add(files.Concat(duplicates));

                var deleted = new List<string>();
                if (!result.NothingToDo && settings.DeleteOriginals)
                {
                    foreach (var f in result.UsedSources.Concat(usedDuplicates))
                    {
                        try
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                            deleted.Add(f);
                        }
                        catch (Exception ex) { Log("  원본 삭제 실패: " + Path.GetFileName(f) + " - " + ex.Message); }
                    }
                    if (deleted.Count > 0) Log("  원본 " + deleted.Count + "개를 휴지통으로 옮겼어요.");
                }
                if (result.TraceFolder != null) { lastTraceFolder = result.TraceFolder; lastTraceFiles = result.TraceFiles.ToList(); Log("  저장: " + result.TraceFolder); }
                if (result.CashFile != null) { lastCashFile = result.CashFile; Log("  저장: " + result.CashFile); }
                if (result.NothingToDo) Log("  변환할 내용이 없었어요." + (result.Warnings.Count > 0 ? " 위 ⚠ 내용을 확인해 주세요." : ""));
                LoadCustomers();

                if (result.NothingToDo) { endKind = StatusKind.Warn; endTitle = "변환할 내용이 없었어요"; }
                else { endKind = result.Warnings.Count > 0 ? StatusKind.Warn : StatusKind.Done; endTitle = "변환을 마쳤어요 · " + DateTime.Now.ToString("HH:mm"); }
                tray.ShowBalloonTip(5000, Program.AppTitle, result.NothingToDo ? "변환할 내용이 없었어요." : string.Join("\n", result.Lines), result.Warnings.Count > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
                SetStatus(endTitle, "", endKind);
                using (var rf = new ResultForm(result, settings, this)) rf.ShowDialog(this);
            }
            catch (OperationCanceledException ex)
            {
                Log("중단: " + ex.Message);
                endKind = StatusKind.Warn; endTitle = "변환을 멈췄어요"; endDesc = "원본 파일은 그대로 있어요";
                Ui.Alert(this, "변환을 멈췄어요", ex.Message);
            }
            catch (Exception ex)
            {
                Log("오류: " + ex.Message);
                Logger.Write(ex.ToString());
                endKind = StatusKind.Error; endTitle = "변환하지 못했어요"; endDesc = "원본 파일은 그대로 있어요";
                SetStatus(endTitle, endDesc, endKind);
                Ui.Alert(this, "변환하지 못했어요", "원본 파일은 그대로 있어요.\n\n" + ex.Message);
            }
            finally
            {
                Cursor = Cursors.Default;
                runButton.Enabled = pickButton.Enabled = true;
                busy = false;
                if (settings.AutoWatch && watchers.Count == 0) StartWatching();
                if (endTitle != null) SetStatus(endTitle, endDesc ?? WatchDescription(), endKind);
            }
        }

        CustomerInfo AskCustomer(string name, long qty)
        {
            ShowWindow();
            using (var dlg = new CustomerDialog(name, qty, settings.Threshold))
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.Result : null;
        }

        public void OpenHometax()
        {
            string file = lastCashFile;
            if (file != null && File.Exists(file))
            {
                try { Clipboard.SetText(file); } catch { }
                Ui.OpenFolder(file);
                Log("홈택스 열기 · 업로드 파일 경로를 복사했어요: " + file);
                ShowToast("업로드 파일 경로를 복사했어요");
            }
            Ui.OpenUrl(settings.HometaxUrl);
        }

        // ── 식약처 자동 올리기: 로그인 → 출고관리 → 엑셀업로드 → 검증까지 자동, 전송은 확인 후
        public void StartFoodtraceUpload(List<string> files)
        {
            if (demo) return;
            ShowWindow();
            if (uploading) { ShowToast("식약처에 올리는 중이에요. Edge 창을 확인해 주세요"); return; }
            settings = Settings.Load();
            string pw = Secret.Unprotect(settings.FoodtracePw);
            if (string.IsNullOrEmpty(settings.FoodtraceId) || string.IsNullOrEmpty(pw))
            {
                ShowPage(3);
                Ui.Alert(this, "식약처 아이디가 필요해요", "[설정] 아래쪽 '식약처 자동 올리기'에 아이디와 비밀번호를 넣고 [저장하기]를 눌러 주세요.");
                return;
            }
            if (FoodtraceUploader.FindEdge() == null) { Ui.Alert(this, "Edge가 필요해요", "Microsoft Edge를 찾지 못했어요."); return; }
            if (files == null || files.Count == 0)
            {
                var recent = lastTraceFiles.Where(File.Exists).ToList();
                files = recent.Count > 0 && ConfirmRecent(recent) ? recent : PickTraceFiles();
                if (files == null || files.Count == 0) return;
            }

            // 이미 보낸 내용은 Edge를 열기 전에 걸러요
            var skipped = new List<FoodtraceFileResult>();
            var todo = new List<string>();
            foreach (var f in files)
            {
                string key = null, before = null;
                try { key = SentLog.Key(f); before = SentLog.Find(key); } catch { }
                if (before != null) skipped.Add(new FoodtraceFileResult { File = f, Skipped = true, Message = "이미 전송한 내용이라 건너뛰었어요 (" + before + ")" });
                else todo.Add(f);
            }
            if (todo.Count == 0)
            {
                foreach (var s in skipped) Log("  식약처 · " + Path.GetFileName(s.File) + ": " + s.Message);
                Ui.Alert(this, "이미 전송한 파일이에요", string.Join("\n\n", skipped.Select(s => Path.GetFileName(s.File) + "\n" + s.Message)));
                return;
            }
            files = todo;
            bool autoSend = settings.FoodtraceAutoSend;

            uploading = true;
            ShowPage(0);
            Log("식약처 올리기 시작" + (autoSend ? " (자동 전송)" : "") + ": " + string.Join(", ", files.Select(Path.GetFileName)));
            SetStatus("식약처에 올리는 중이에요", "Edge 창이 열려요. 다 끝날 때까지 닫지 말아 주세요", StatusKind.Busy);
            var up = new FoodtraceUploader(settings.FoodtraceUrl, settings.FoodtraceId, pw,
                msg => { try { BeginInvoke((Action)(() => SetStatus("식약처에 올리는 중이에요", msg, StatusKind.Busy))); } catch { } },
                (name, rows, m) => autoSend || (bool)Invoke((Func<bool>)(() => ConfirmSend(name, rows))));
            var task = System.Threading.Tasks.Task.Factory.StartNew(() => skipped.Concat(up.Run(files)).ToList(), System.Threading.Tasks.TaskCreationOptions.LongRunning);
            task.ContinueWith(t => BeginInvoke((Action)(() => FinishFoodtrace(t))));
        }

        bool ConfirmRecent(List<string> recent)
        {
            using (var a = new AlertForm("방금 만든 추적이력을 올릴까요?", string.Join("\n", recent.Select(Path.GetFileName)), "이 파일 올리기", "다른 파일 고르기"))
                return a.ShowDialog(this) == DialogResult.OK;
        }

        List<string> PickTraceFiles()
        {
            using (var dlg = new OpenFileDialog { Filter = "추적이력 엑셀 (*.xlsx)|*.xlsx", Multiselect = true, Title = "식약처에 올릴 추적이력 파일을 골라 주세요" })
            {
                string dir = lastTraceFolder ?? settings.OutputRoot;
                if (Directory.Exists(dir)) dlg.InitialDirectory = dir;
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileNames.ToList() : null;
            }
        }

        bool ConfirmSend(string fileName, int rows)
        {
            ShowWindow();
            using (var a = new AlertForm("검증을 통과했어요. 전송할까요?",
                fileName + "\n" + rows + "건을 식약처에 전송해요. 전송하면 출고 신고가 끝나요.\nEdge 창에서 올라간 내용을 먼저 확인할 수 있어요.",
                "전송하기", "전송 안 함"))
            {
                a.TopMost = true;
                return a.ShowDialog(this) == DialogResult.OK;
            }
        }

        void FinishFoodtrace(System.Threading.Tasks.Task<List<FoodtraceFileResult>> t)
        {
            uploading = false;
            if (t.IsFaulted)
            {
                var ex = t.Exception.GetBaseException();
                Log("식약처 올리기 실패: " + ex.Message);
                SetStatus("식약처에 올리지 못했어요", ex.Message.Split('\n')[0], StatusKind.Error);
                Ui.Alert(this, "식약처에 올리지 못했어요", ex.Message);
                return;
            }
            var res = t.Result;
            foreach (var r in res) Log("  식약처 · " + Path.GetFileName(r.File) + ": " + (r.Message ?? "확인 필요").Replace("\n", " / "));
            int sent = res.Count(r => r.Sent);
            bool all = res.All(r => r.Sent || r.Skipped);
            SetStatus(all ? "식약처 전송을 마쳤어요 · " + DateTime.Now.ToString("HH:mm") : "식약처 올리기를 확인해 주세요",
                sent + "/" + res.Count + "개 파일 전송", all ? StatusKind.Done : StatusKind.Warn);
            string text = string.Join("\n\n", res.Select(r => (r.Sent ? "✔ " : "• ") + Path.GetFileName(r.File) + "\n" + (r.Message ?? "확인 필요")));
            if (all) { ShowToast("식약처에 " + sent + "개 파일을 전송했어요"); tray.ShowBalloonTip(5000, "식약처 전송을 마쳤어요", text, ToolTipIcon.Info); }
            Ui.Alert(this, all ? "식약처 전송을 마쳤어요" : "확인이 필요한 파일이 있어요", text);
        }

        void CheckReminder()
        {
            string t = (settings.ReminderTime ?? "").Trim();
            TimeSpan at;
            if (t.Length == 0 || !TimeSpan.TryParse(t, out at)) return;
            var now = DateTime.Now;
            if (now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday) return;
            if (lastReminder.Date == now.Date || now.TimeOfDay < at) return;
            if (now.TimeOfDay > at.Add(TimeSpan.FromHours(4))) { lastReminder = now; return; } // 너무 늦게 켜진 날은 생략
            lastReminder = now;
            tray.ShowBalloonTip(10000, "판매현황 받을 시간이에요",
                "이카운트에서 전 영업일 판매현황(제품별 · 현금영수증)을 엑셀로 내려받아 주세요. 바탕화면이나 다운로드에 저장하면 알아서 변환해요.", ToolTipIcon.Info);
        }
    }

    // ── 큰 동그라미 아이콘 (완료/주의)
    class StatusIcon : Control
    {
        readonly bool ok;

        public StatusIcon(bool ok)
        {
            this.ok = ok;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Theme.S(56), Theme.S(56));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.ParentBack(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(ok ? Theme.Blue : Theme.Orange)) g.FillEllipse(b, 0, 0, Width - 1, Height - 1);
            using (var pen = new Pen(Color.White, Theme.S(5)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                float w = Width;
                if (ok) g.DrawLines(pen, new[] { new PointF(w * 0.29f, w * 0.52f), new PointF(w * 0.44f, w * 0.66f), new PointF(w * 0.72f, w * 0.37f) });
                else
                {
                    g.DrawLine(pen, w / 2, w * 0.27f, w / 2, w * 0.56f);
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, w / 2 - Theme.S(3), w * 0.68f, Theme.S(6), Theme.S(6));
                }
            }
        }
    }

    // ── 번호 단계 한 줄
    class StepRow : Control
    {
        readonly string number;

        public StepRow(string number, string text, int width)
        {
            this.number = number;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = text;
            Font = Theme.F(10.5f, false);
            Width = width;
            Height = Math.Max(Theme.S(30), Theme.TextHeight(text, Font, width - Theme.S(40)) + Theme.S(10));
            Margin = new Padding(0, 0, 0, Theme.S(6));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Theme.ParentBack(this);
            g.Clear(back);
            int d = Theme.S(24);
            Theme.FillRound(g, new Rectangle(0, Theme.S(1), d, d), d / 2, Theme.BlueLight);
            TextRenderer.DrawText(g, number, Theme.F(9f, true), new Rectangle(0, Theme.S(1), d, d), Theme.BlueHover, Theme.BlueLight,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.S(36), Theme.S(3), Width - Theme.S(40), Height), Theme.Grey800, back,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
        }
    }

    // ── 변환 결과 창
    class ResultForm : TossForm
    {
        public ResultForm(ConversionResult r, Settings settings, MainForm owner)
        {
            Text = "변환 결과";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            try { Icon = owner.Icon; } catch { }

            int S28 = Theme.S(32), W = Theme.S(600), inner = W - S28 * 2;
            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(S28, Theme.S(32)), BackColor = Color.White };

            bool ok = !r.NothingToDo;
            flow.Controls.Add(new StatusIcon(ok) { Margin = new Padding(0, 0, 0, Theme.S(18)) });
            var title = Theme.Para(ok ? "변환을 마쳤어요" : "변환할 내용이 없었어요", 18f, true, Theme.Grey900, inner);
            title.Margin = new Padding(0, 0, 0, Theme.S(6));
            flow.Controls.Add(title);
            string sub = ok
                ? "추적이력 " + r.TraceFiles.Count + "개" + (r.CashFile != null ? string.Format(" · 현금영수증 {0}건 {1:N0}원", r.CashCount, r.CashTotal) : "") + "을 만들었어요"
                : "아래 내용을 확인해 주세요";
            var subLabel = Theme.Para(sub, 10.5f, false, Theme.Grey600, inner);
            subLabel.Margin = new Padding(0, 0, 0, Theme.S(22));
            flow.Controls.Add(subLabel);

            if (r.Lines.Count > 0) flow.Controls.Add(ListBlock(null, r.Lines, Theme.Grey50, Theme.Grey900, Theme.Grey800, inner));
            if (r.Warnings.Count > 0) flow.Controls.Add(ListBlock("확인이 필요해요", r.Warnings, Theme.OrangeLight, Theme.OrangeDark, Theme.Grey800, inner));

            if (r.TraceFiles.Count > 0)
            {
                var h = Theme.Para("식약처에는 이렇게 올려요", 12f, true, Theme.Grey900, inner);
                h.Margin = new Padding(0, Theme.S(6), 0, Theme.S(12));
                flow.Controls.Add(h);
                flow.Controls.Add(new StepRow("1", "아래 [식약처 올리기]를 누르면 Edge가 열리고 자동으로 로그인해요.", inner));
                flow.Controls.Add(new StepRow("2", "출고관리 → 엑셀업로드 → 검증까지 프로그램이 해요. 창을 닫지 말아 주세요.", inner));
                flow.Controls.Add(new StepRow("3", settings.FoodtraceAutoSend
                    ? "검증을 통과하면 바로 전송해요. 오류가 있거나 이미 보낸 내용이면 보내지 않아요."
                    : "검증을 통과하면 확인 창이 떠요. [전송하기]를 눌러야 신고돼요.", inner));
            }
            if (r.CashFile != null)
            {
                var h = Theme.Para("홈택스에는 이렇게 올려 주세요", 12f, true, Theme.Grey900, inner);
                h.Margin = new Padding(0, Theme.S(6), 0, Theme.S(12));
                flow.Controls.Add(h);
                flow.Controls.Add(new StepRow("1", "아래 [홈택스 열기]를 누르면 홈택스가 열리고 업로드 파일 경로가 복사돼요.", inner));
                flow.Controls.Add(new StepRow("2", "공동인증서로 로그인한 뒤 현금영수증 일괄발급 화면으로 가요.", inner));
                flow.Controls.Add(new StepRow("3", "[파일 선택] 창의 파일 이름 칸에 Ctrl+V를 누르고 [열기]를 눌러요.", inner));
                flow.Controls.Add(new StepRow("4", string.Format("[파일검증] 결과가 {0}건, {1:N0}원인지 확인하고 [일괄발급]을 눌러요.", r.CashCount, r.CashTotal), inner));
            }
            flow.Controls.Add(new Panel { Size = new Size(inner, Theme.S(8)), Margin = new Padding(0) });
            body.Controls.Add(flow);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(92), BackColor = Color.White };
            bar.Paint += (s, e) => { using (var pen = new Pen(Theme.Grey100)) e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0); };
            var buttons = new FlowLayoutPanel { Location = new Point(S28, Theme.S(20)), AutoSize = true, WrapContents = false, BackColor = Color.White };
            TossButton primary = null;
            if (r.TraceFiles.Count > 0)
            {
                var files = r.TraceFiles.ToList();
                primary = new TossButton("식약처 올리기", BtnKind.Primary, (s, e) => { Close(); owner.BeginInvoke((Action)(() => owner.StartFoodtraceUpload(files))); });
                buttons.Controls.Add(primary);
            }
            if (r.CashFile != null)
            {
                var hb = new TossButton("홈택스 열기", primary == null ? BtnKind.Primary : BtnKind.Secondary, (s, e) => owner.OpenHometax());
                if (primary == null) primary = hb;
                buttons.Controls.Add(hb);
            }
            if (r.TraceFolder != null) buttons.Controls.Add(new TossButton("추적이력 폴더", BtnKind.Grey, (s, e) => Ui.OpenFolder(r.TraceFolder)));
            if (r.CashFile != null && r.TraceFiles.Count == 0) buttons.Controls.Add(new TossButton("현금영수증 폴더", BtnKind.Grey, (s, e) => Ui.OpenFolder(r.CashFile)));
            var close = new TossButton("닫기", primary == null ? BtnKind.Primary : BtnKind.Grey, (s, e) => Close()) { DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(close);
            bar.Controls.Add(buttons);
            CancelButton = close;

            Controls.Add(body);
            Controls.Add(bar);

            flow.PerformLayout();
            int contentH = flow.PreferredSize.Height + Theme.S(32) + Theme.S(16);
            ClientSize = new Size(W, Math.Min(contentH, Theme.S(620)) + bar.Height);
        }

        static Card ListBlock(string title, List<string> lines, Color bg, Color titleColor, Color textColor, int width)
        {
            var card = new Card { BackColor = bg, Radius = Theme.S(16), Width = width, Margin = new Padding(0, 0, 0, Theme.S(16)) };
            int pad = Theme.S(20), y = Theme.S(16), tw = width - pad * 2 - Theme.S(16);
            if (title != null)
            {
                var t = Theme.Text(title, 10.5f, true, titleColor);
                t.Location = new Point(pad, y);
                card.Controls.Add(t);
                y += Theme.S(30);
            }
            foreach (var line in lines)
            {
                var dot = Theme.Text("•", 10.5f, true, titleColor == Theme.Grey900 ? Theme.Blue : titleColor);
                dot.Location = new Point(pad, y);
                var l = Theme.Para(line, 10.5f, false, textColor, tw);
                l.Location = new Point(pad + Theme.S(16), y);
                card.Controls.Add(dot);
                card.Controls.Add(l);
                y += l.Height + Theme.S(8);
            }
            card.Height = y + Theme.S(8);
            return card;
        }
    }

    // ── 간단한 안내 창
    class AlertForm : TossForm
    {
        public AlertForm(string title, string message, string okText, string cancelText)
        {
            Text = Program.AppTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;

            int pad = Theme.S(28), W = Theme.S(420), inner = W - pad * 2, y = Theme.S(28);
            var t = Theme.Para(title, 15f, true, Theme.Grey900, inner);
            t.Location = new Point(pad, y); y += t.Height + Theme.S(10);
            Controls.Add(t);
            if (!string.IsNullOrEmpty(message))
            {
                var m = Theme.Para(message, 10.5f, false, Theme.Grey700, inner);
                m.Location = new Point(pad, y); y += m.Height;
                Controls.Add(m);
            }
            y += Theme.S(26);
            var ok = new TossButton(okText, BtnKind.Primary, null, true) { DialogResult = DialogResult.OK };
            if (cancelText != null)
            {
                var cancel = new TossButton(cancelText, BtnKind.Grey, null, true) { DialogResult = DialogResult.Cancel, Location = new Point(pad, y) };
                cancel.Width = (inner - Theme.S(8)) / 2;
                ok.Location = new Point(pad + cancel.Width + Theme.S(8), y);
                ok.Width = inner - cancel.Width - Theme.S(8);
                Controls.Add(cancel);
                CancelButton = cancel;
            }
            else
            {
                ok.Location = new Point(pad, y);
                ok.Width = inner;
                CancelButton = ok;
            }
            Controls.Add(ok);
            AcceptButton = ok;
            y += ok.Height + Theme.S(24);
            ClientSize = new Size(W, y);
        }
    }

    // ── 거래처 정보 입력 창 (기준 수량 이상인데 등록 안 된 거래처)
    class CustomerDialog : TossForm
    {
        public CustomerInfo Result;
        readonly InputBox bizBox, addrBox;
        readonly string name;

        public CustomerDialog(string name, long qty, int threshold)
        {
            this.name = name;
            Text = "거래처 정보 입력";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;

            int pad = Theme.S(28), W = Theme.S(540), inner = W - pad * 2, y = Theme.S(28);
            var title = Theme.Para("사업자 정보가 필요해요", 16f, true, Theme.Grey900, inner);
            title.Location = new Point(pad, y); y += title.Height + Theme.S(10);
            var info = Theme.Para("'" + name + "'에 " + qty.ToString("N0") + "개가 나갔어요 (기준 " + threshold + "개 이상).\n실제 사업자등록번호와 주소를 넣어야 해요.\n" +
                                  "이카운트 거래처 정보에서 확인해 주세요. 한 번 넣으면 다음부터 알아서 써요.", 10.5f, false, Theme.Grey600, inner);
            info.Location = new Point(pad, y); y += info.Height + Theme.S(24);

            var l1 = Theme.Text("사업자등록번호", 9.5f, true, Theme.Grey600); l1.Location = new Point(pad, y); y += Theme.S(26);
            bizBox = new InputBox("") { Location = new Point(pad, y), Width = inner }; y += bizBox.Height + Theme.S(18);
            var l2 = Theme.Text("주소 (10자 이상)", 9.5f, true, Theme.Grey600); l2.Location = new Point(pad, y); y += Theme.S(26);
            addrBox = new InputBox("") { Location = new Point(pad, y), Width = inner }; y += addrBox.Height + Theme.S(30);

            var cancel = new TossButton("변환 멈추기", BtnKind.Grey, null, true) { DialogResult = DialogResult.Cancel, Location = new Point(pad, y), Width = Theme.S(136) };
            var ok = new TossButton("저장하고 계속", BtnKind.Primary, (s, e) => Confirm(), true) { Location = new Point(pad + Theme.S(144), y), Width = inner - Theme.S(144) };
            y += ok.Height + Theme.S(24);

            Controls.AddRange(new Control[] { title, info, l1, bizBox, l2, addrBox, cancel, ok });
            AcceptButton = ok;
            CancelButton = cancel;
            ClientSize = new Size(W, y);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            bizBox.Box.Focus();
        }

        void Confirm()
        {
            var c = new CustomerInfo { Name = name, BizNo = bizBox.Box.Text.Trim(), Address = addrBox.Box.Text.Trim() };
            string err = CustomerStore.Validate(c);
            if (err != null) { Ui.Alert(this, "확인해 주세요", err); return; }
            c.BizNo = CustomerStore.FormatBizNo(c.BizNo);
            Result = c;
            DialogResult = DialogResult.OK;
        }
    }
}
