// QR 포스터 만들기 - 윈도우 실행 파일
// 화면(HTML)을 실행 파일 안에 넣어두고, 실행하면 Edge 앱 창으로 엽니다.
// 처음 실행하면 내 PC(AppData\Local\Programs)에 설치하고 바탕화면·시작 메뉴 바로가기를 만듭니다.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("QR 포스터 만들기")]
[assembly: AssemblyProduct("QR 포스터 만들기")]
[assembly: AssemblyVersion("1.1.0.0")]

static class Launcher
{
    const string AppName = "QR 포스터 만들기";
    const string ExeName = "QR포스터만들기.exe";

    [STAThread]
    static void Main()
    {
        try
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string installDir = Path.Combine(local, @"Programs\QRPosterMaker");
            string dataDir = Path.Combine(local, "QRPosterMaker");
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(dataDir);

            string installedExe = Install(installDir);
            MakeShortcutsOnce(installDir, installedExe);

            string html = Path.Combine(dataDir, "index.html");
            Extract("index.html", html);
            Extract("icon.png", Path.Combine(dataDir, "icon.png"));

            string edge = FindEdge();
            if (edge == null)
            {
                MessageBox.Show("Microsoft Edge를 찾을 수 없어요.\nEdge를 설치한 뒤 다시 실행해 주세요.", AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string args = string.Format(
                "--app=\"{0}\" --user-data-dir=\"{1}\" --window-size=1080,860 --no-first-run --no-default-browser-check --disable-features=Translate",
                new Uri(html).AbsoluteUri, Path.Combine(dataDir, "profile"));
            Process.Start(new ProcessStartInfo(edge, args) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            MessageBox.Show("실행하지 못했어요.\n\n" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // 지금 실행한 exe를 설치 폴더로 복사 (이미 거기서 실행 중이면 그대로)
    static string Install(string installDir)
    {
        string self = Assembly.GetExecutingAssembly().Location;
        string target = Path.Combine(installDir, ExeName);
        if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            try { File.Copy(self, target, true); }
            catch (IOException) { /* 설치된 프로그램이 열려 있으면 다음에 덮어씀 */ }
        }
        return File.Exists(target) ? target : self;
    }

    // 바로가기는 처음 한 번만 만들기 (지워도 다시 생기지 않게)
    static void MakeShortcutsOnce(string installDir, string exe)
    {
        string marker = Path.Combine(installDir, "shortcuts-created");
        if (File.Exists(marker)) return;

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        CreateShortcut(Path.Combine(desktop, AppName + ".lnk"), exe);
        CreateShortcut(Path.Combine(startMenu, AppName + ".lnk"), exe);
        File.WriteAllText(marker, DateTime.Now.ToString("s"));
    }

    static void CreateShortcut(string lnkPath, string exe)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
        Type lt = lnk.GetType();
        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exe });
        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(exe) });
        lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { exe + ",0" });
        lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "QR 이미지를 넣어 포스터 PNG를 만들어요" });
        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
    }

    static void Extract(string resource, string path)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
        using (FileStream f = File.Create(path))
        {
            s.CopyTo(f);
        }
    }

    static string FindEdge()
    {
        string[] roots = {
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        foreach (string r in roots)
        {
            if (string.IsNullOrEmpty(r)) continue;
            string p = Path.Combine(r, @"Microsoft\Edge\Application\msedge.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
