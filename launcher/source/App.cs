// 업무 도구 모음 실행기: 프로그램을 골라 설치하고, 실행하고, 업데이트해요.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("업무 도구 모음")]
[assembly: AssemblyProduct("업무 도구 모음")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace WorkTools
{
    static class Program
    {
        public const string Name = "업무 도구 모음";
        const string ExeName = "업무도구모음.exe";
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        public static string Self { get { return Assembly.GetExecutingAssembly().Location; } }

        [STAThread]
        static void Main(string[] args)
        {
            // 테스트용: --root <설치 폴더> --source <저장소 폴더> --shot <png>
            string root = Arg(args, "--root"), shot = Arg(args, "--shot");
            using (var mutex = new Mutex(false, root == null ? "WorkToolsLauncher" : "WorkToolsLauncherTest"))
            {
                bool mine;
                // 업데이트 직후에는 이전 실행기가 닫힐 때까지 잠깐 기다림
                try { mine = mutex.WaitOne(args.Contains("--updated") ? 10000 : 0); }
                catch (AbandonedMutexException) { mine = true; }
                if (!mine) { ShowExisting(); return; }
                try
                {
                    var store = new Store(root, Arg(args, "--source"));
                    if (root == null && InstallSelf(store))
                    {
                        mutex.ReleaseMutex();
                        mine = false;
                        Process.Start(Path.Combine(store.Root, ExeName), "--updated");
                        return;
                    }
                    try { File.Delete(Self + ".old"); } catch (Exception) { }
                    store.CleanTemp();
                    new Application().Run(new MainWindow(store, shot));
                }
                catch (Exception e) { MessageBox.Show("실행하지 못했어요.\n\n" + e.Message, Name, MessageBoxButton.OK, MessageBoxImage.Error); }
                finally { if (mine) mutex.ReleaseMutex(); }
            }
        }

        static string Arg(string[] a, string key)
        {
            int i = Array.IndexOf(a, key);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);

        static void ShowExisting()
        {
            IntPtr h = FindWindow(null, Name);
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, 9);
            SetForegroundWindow(h);
        }

        // 받은 exe를 내 PC에 설치하고 바로가기를 한 번만 만듦. 설치된 쪽을 새로 열어야 하면 true
        static bool InstallSelf(Store store)
        {
            string target = Path.Combine(store.Root, ExeName), marker = Path.Combine(store.Root, "state", "shortcuts-created");
            bool here = string.Equals(Path.GetFullPath(Self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase);
            if (!here && (!File.Exists(target) || !Store.Newer(AssemblyName.GetAssemblyName(target).Version.ToString(3), Version)))
                File.Copy(Self, target, true);
            if (!File.Exists(marker))
            {
                foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
                    Store.MakeLink(Path.Combine(Environment.GetFolderPath(f), Name + ".lnk"), target, "업무 도구를 설치하고 실행해요");
                File.WriteAllText(marker, DateTime.Now.ToString("s"));
            }
            return !here;
        }
    }

    class MainWindow : Window
    {
        readonly Store store;
        readonly Grid ui;
        readonly StackPanel list;
        readonly TextBlock sub;
        readonly Dictionary<string, CancellationTokenSource> jobs = new Dictionary<string, CancellationTokenSource>();
        Entry newLauncher;
        bool selfUpdating;

        T Find<T>(string name) where T : class { return (T)ui.FindName(name); }
        Style Css(string key) { return (Style)ui.FindResource(key); }
        static Brush Paint(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        public MainWindow(Store s, string shot)
        {
            store = s;
            Title = Program.Name;
            Width = 760; MinWidth = 600; MinHeight = 420;
            Height = Math.Min(800, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Pretendard, Malgun Gothic");
            UseLayoutRounding = true;
            using (var r = Resource("app.ico")) Icon = BitmapFrame.Create(r, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            using (var r = Resource("ui.xaml")) ui = (Grid)XamlReader.Load(r);
            Content = ui;
            list = Find<StackPanel>("List");
            sub = Find<TextBlock>("Sub");
            Find<Button>("Refresh").Click += async (o, e) => await LoadList();
            Find<Button>("BannerGo").Click += async (o, e) => await UpdateSelf();
            Loaded += async (o, e) =>
            {
                await LoadList();
                if (shot != null) { await Task.Delay(1000); Shot(shot); Close(); }
            };
            Closing += (o, e) =>
            {
                if (jobs.Count == 0 || selfUpdating) return;
                if (MessageBox.Show(this, "설치 중인 프로그램이 있어요. 멈추고 닫을까요?", Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    foreach (var j in jobs.Values.ToList()) j.Cancel();
                else e.Cancel = true;
            };
        }

        void Shot(string path)
        {
            var b = new RenderTargetBitmap((int)ui.ActualWidth, (int)ui.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(ui);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(path)) enc.Save(f);
        }

        async Task LoadList()
        {
            if (jobs.Count > 0) return;
            var refresh = Find<Button>("Refresh");
            refresh.IsEnabled = false;
            list.IsEnabled = false;
            sub.Text = "목록을 불러오는 중이에요";
            try
            {
                bool offline = false;
                var c = await Task.Run(() => store.LoadCatalog(out offline));
                list.Children.Clear();
                foreach (var p in c.programs) new Row(this, p);
                sub.Text = offline ? "인터넷에 연결되지 않아 설치된 프로그램만 쓸 수 있어요" : "필요한 프로그램만 설치해서 바로 실행하세요";
                ShowBanner(offline ? null : c.launcher);
            }
            catch (Exception e) { sub.Text = e.Message; }
            list.IsEnabled = true;
            refresh.IsEnabled = true;
        }

        // ---------- 실행기 업데이트 ----------
        void ShowBanner(Entry me)
        {
            newLauncher = me != null && !string.IsNullOrEmpty(me.url) && Store.Newer(me.version, Program.Version) ? me : null;
            Find<Border>("Banner").Visibility = newLauncher != null ? Visibility.Visible : Visibility.Collapsed;
            if (newLauncher != null) Find<TextBlock>("BannerText").Text = "실행기 새 버전(" + me.version + ")이 나왔어요";
        }

        async Task UpdateSelf()
        {
            if (jobs.Count > 0) { MessageBox.Show(this, "설치가 끝난 뒤에 눌러 주세요.", Title); return; }
            var text = Find<TextBlock>("BannerText");
            var me = newLauncher;
            string self = Program.Self, next = self + ".new", old = self + ".old";
            ui.IsEnabled = false;
            try
            {
                await Task.Run(() => store.Fetch(me, next,
                    v => Dispatcher.BeginInvoke((Action)(() => text.Text = "받는 중 " + (int)(v * 100) + "%")), CancellationToken.None));
                if (File.Exists(old)) File.Delete(old);
                File.Move(self, old);   // 켜져 있는 exe도 이름은 바꿀 수 있음
                try { File.Move(next, self); }
                catch (Exception) { File.Move(old, self); throw; }
                Process.Start(self, "--updated");
                selfUpdating = true;
                Close();
            }
            catch (Exception e) { text.Text = e.Message; ui.IsEnabled = true; }
        }

        // ---------- 프로그램 한 줄 ----------
        class Row
        {
            readonly MainWindow w;
            readonly Entry p;
            readonly TextBlock status = new TextBlock { FontSize = 13, Margin = new Thickness(0, 6, 0, 0) };
            readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0) };
            readonly ProgressBar bar;

            public Row(MainWindow window, Entry entry)
            {
                w = window; p = entry;
                var card = new Border
                {
                    Background = Brushes.White, CornerRadius = new CornerRadius(20),
                    Padding = new Thickness(20, 16, 14, 16), Margin = new Thickness(0, 0, 0, 10)
                };
                var dock = new DockPanel();
                var img = new Image { Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                DockPanel.SetDock(img, Dock.Left);
                DockPanel.SetDock(buttons, Dock.Right);
                bar = new ProgressBar { Style = w.Css("Bar"), Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = p.name, FontSize = 17, FontWeight = FontWeights.Bold });
                info.Children.Add(new TextBlock
                {
                    Text = p.desc, FontSize = 13, Foreground = Paint("#6B7684"), TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                info.Children.Add(status);
                info.Children.Add(bar);
                dock.Children.Add(img);
                dock.Children.Add(buttons);
                dock.Children.Add(info);
                card.Child = dock;
                w.list.Children.Add(card);
                Show();
                LoadIcon(img);
            }

            async void LoadIcon(Image img)
            {
                try
                {
                    var b = await Task.Run(() => w.store.Icon(p));
                    if (b != null) img.Source = BitmapFrame.Create(new MemoryStream(b), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                }
                catch (Exception) { /* 아이콘이 없어도 쓸 수 있음 */ }
            }

            static string Size(long n)
            {
                return n >= 1 << 20 ? (n / 1048576.0).ToString("0") + "MB" : Math.Max(1, n / 1024) + "KB";
            }

            Button Add(string text, string style, Action click)
            {
                var b = new Button { Content = text, Style = w.Css(style), Margin = new Thickness(4, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(b, p.name + " " + text);
                b.Click += (o, e) => click();
                buttons.Children.Add(b);
                return b;
            }

            void Show()
            {
                buttons.Children.Clear();
                bar.Visibility = Visibility.Collapsed;
                var st = w.store.GetState(p);
                if (st == null)
                {
                    Say("설치 안 됨 · " + Size(p.size), "#6B7684");
                    Add("설치", "Soft", () => Install(false));
                    return;
                }
                bool update = Store.Newer(p.version, st.version);
                Say(update ? "새 버전 " + p.version + " · " + Size(p.size) : "설치됨 · " + st.version, update ? "#1B64DA" : "#6B7684");
                if (update) Add("업데이트", "Soft", () => Install(true));
                Button run = null;
                run = Add("실행", "Primary", () => Run(run));

                var open = new MenuItem { Header = "설치 폴더 열기" };
                open.Click += (o, e) => Process.Start("explorer.exe", "\"" + w.store.AppDir(p) + "\"");
                var del = new MenuItem { Header = "삭제" };
                del.Click += (o, e) => Uninstall();
                var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                menu.Items.Add(open);
                menu.Items.Add(del);
                var more = Add("⋯", "Plain", () => menu.IsOpen = true);
                System.Windows.Automation.AutomationProperties.SetName(more, p.name + " 더보기");
                menu.PlacementTarget = more;
            }

            void Say(string text, string color) { status.Text = text; status.Foreground = Paint(color); }

            void Fail(Exception e)
            {
                MessageBox.Show(w, e is UserError ? e.Message : "문제가 생겼어요.\n\n" + e.Message, p.name, MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            async void Run(Button b)
            {
                b.IsEnabled = false;   // 프로그램 창이 뜨기 전에 두 번 누르지 않게
                b.Content = "여는 중";
                Exception error = null;
                try { w.store.Launch(p); await Task.Delay(2500); }
                catch (Exception e) { error = e; }
                if (!w.jobs.ContainsKey(p.id)) Show();
                if (error != null) Fail(error);
            }

            async void Install(bool update)
            {
                string from = update ? null : w.store.FindExistingData(p);
                if (from != null)
                {
                    var a = MessageBox.Show(w, "이미 쓰던 설정과 기록을 찾았어요. 가져올까요?\n\n" + from + "\n\n복사만 하고 원래 파일은 그대로 둬요.",
                        p.name, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                    if (a == MessageBoxResult.Cancel) return;
                    if (a == MessageBoxResult.No) from = null;
                }

                var cts = new CancellationTokenSource();
                w.jobs[p.id] = cts;
                buttons.Children.Clear();
                Add("취소", "Plain", cts.Cancel);
                bar.Value = 0;
                bar.Visibility = Visibility.Visible;
                Say("받는 중", "#1B64DA");
                int last = -1;
                bool finished = false;
                Exception error = null;
                try
                {
                    await Task.Run(() => w.store.Install(p, from, v =>
                    {
                        int pct = (int)(v * 100);
                        if (pct == last) return;
                        last = pct;
                        w.Dispatcher.BeginInvoke((Action)(() =>
                        {
                            if (finished) return;
                            bar.Value = v;
                            Say(pct >= 100 ? "설치하는 중" : "받는 중 " + pct + "%", "#1B64DA");
                        }));
                    }, cts.Token));
                }
                catch (OperationCanceledException) { }
                catch (Exception e) { error = e; }
                finished = true;
                w.jobs.Remove(p.id);
                Show();
                if (error != null && w.IsVisible) Fail(error);
            }

            async void Uninstall()
            {
                string keep = p.data.Count > 0 ? "\n\n설정과 기록은 남겨 둬서, 다시 설치하면 그대로 이어서 쓸 수 있어요." : "";
                if (MessageBox.Show(w, "이 프로그램을 삭제할까요?" + keep, p.name, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                buttons.IsEnabled = false;
                Exception error = null;
                try { await Task.Run(() => w.store.Uninstall(p)); }
                catch (Exception e) { error = e; }
                buttons.IsEnabled = true;
                Show();
                if (error != null) Fail(error);
            }
        }
    }
}
