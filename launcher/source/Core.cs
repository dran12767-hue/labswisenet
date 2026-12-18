// 설치·업데이트·삭제·실행. 화면 코드는 App.cs에 있어요.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace WorkTools
{
    public class UserError : Exception { public UserError(string m) : base(m) { } }

    public class Seed { public string at { get; set; } public string path { get; set; } public string text { get; set; } }

    public class Entry
    {
        public string id { get; set; }
        public string name { get; set; }
        public string desc { get; set; }
        public string version { get; set; }
        public string file { get; set; }
        public string exe { get; set; }
        public string args { get; set; }
        public string url { get; set; }
        public long size { get; set; }
        public string sha256 { get; set; }
        public List<string> data { get; set; }   // 사용자 설정·기록: 업데이트와 삭제 때 건드리지 않음
        public List<Seed> seed { get; set; }     // 프로그램이 자기 바로가기를 만들지 않게 미리 두는 표시 파일
        public Entry() { data = new List<string>(); seed = new List<Seed>(); }
    }

    public class Catalog { public Entry launcher { get; set; } public List<Entry> programs { get; set; } }

    public class State { public string version { get; set; } public string exe { get; set; } public List<string> files { get; set; } }

    public class Store
    {
        public const string Repo = "dran12767-hue/labswisenet";
        const string Raw = "https://raw.githubusercontent.com/" + Repo + "/main/";
        const string Download = "https://github.com/" + Repo + "/releases/download/";

        public readonly string Root;
        readonly string programsDir;
        readonly string source;   // 테스트용 로컬 폴더 (평소에는 null)
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public Store(string root, string localSource)
        {
            programsDir = root != null ? Path.Combine(root, "Programs")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            Root = Path.Combine(programsDir, "WorkTools");
            source = localSource;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Directory.CreateDirectory(Path.Combine(Root, "state"));
        }

        public string AppDir(Entry p) { return Path.Combine(Root, "apps", p.id); }
        string StatePath(Entry p) { return Path.Combine(Root, "state", p.id + ".json"); }

        // ---------- 목록 ----------
        public Catalog LoadCatalog(out bool offline)
        {
            string cache = Path.Combine(Root, "programs.json");
            offline = false;
            try
            {
                string text = source != null ? File.ReadAllText(Path.Combine(source, "programs.json"), Encoding.UTF8)
                    : Encoding.UTF8.GetString(Get(Raw + "programs.json"));
                var fresh = Parse(text);
                File.WriteAllText(cache, text, new UTF8Encoding(false));
                return fresh;
            }
            catch (WebException)
            {
                if (!File.Exists(cache)) throw new UserError("프로그램 목록을 불러오지 못했어요. 인터넷 연결을 확인해 주세요.");
                offline = true;
                return Parse(File.ReadAllText(cache, Encoding.UTF8));
            }
        }

        public static Catalog Parse(string text)
        {
            Catalog c;
            try { c = Json.Deserialize<Catalog>(text); }
            catch (Exception) { throw new UserError("프로그램 목록을 읽지 못했어요."); }
            if (c == null || c.programs == null) throw new UserError("프로그램 목록이 비어 있어요.");
            foreach (var p in c.programs)
            {
                if (!Regex.IsMatch(p.id ?? "", "^[a-z0-9-]+$") || !SafeRelative(p.exe)
                    || p.data.Any(d => !SafeRelative(d)) || p.seed.Any(s => !SafeRelative(s.path)))
                    throw new UserError("프로그램 목록에 잘못된 항목이 있어요.");
            }
            return c;
        }

        static bool SafeRelative(string p)
        {
            return !string.IsNullOrWhiteSpace(p) && !Path.IsPathRooted(p) && p.IndexOf(':') < 0
                && !p.Split('/', '\\').Any(x => x == ".." || x == "." || x == "");
        }

        static byte[] Get(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "WorkTools";
            req.Timeout = req.ReadWriteTimeout = 15000;
            using (var res = req.GetResponse())
            using (var s = res.GetResponseStream())
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        public byte[] Icon(Entry p)
        {
            string cache = Path.Combine(Root, "state", p.id + ".png");
            try
            {
                if (source != null) return File.ReadAllBytes(Path.Combine(source, p.id, "icon.png"));
                var b = Get(Raw + p.id + "/icon.png");
                File.WriteAllBytes(cache, b);
                return b;
            }
            catch (Exception) { return File.Exists(cache) ? File.ReadAllBytes(cache) : null; }
        }

        // ---------- 상태 ----------
        public State GetState(Entry p)
        {
            try
            {
                var s = Json.Deserialize<State>(File.ReadAllText(StatePath(p), Encoding.UTF8));
                return s != null && s.files != null && File.Exists(Path.Combine(AppDir(p), s.exe)) ? s : null;
            }
            catch (Exception) { return null; }
        }

        public static bool Newer(string a, string b)
        {
            Version x, y;
            return Version.TryParse(a, out x) && Version.TryParse(b, out y) && x > y;
        }

        public bool IsRunning(Entry p)
        {
            string dir = AppDir(p) + Path.DirectorySeparatorChar;
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try { if (proc.MainModule.FileName.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return true; }
                    catch (Exception) { /* 권한이 없는 시스템 프로세스 */ }
                }
            }
            return false;
        }

        void RequireClosed(Entry p)
        {
            if (IsRunning(p))
                throw new UserError("프로그램이 켜져 있어요. 닫고 다시 눌러 주세요.\n작업 표시줄 오른쪽 아래에 숨어 있을 수도 있어요.");
        }

        // ---------- 받기 ----------
        public void Fetch(Entry p, string dest, Action<double> progress, CancellationToken cancel)
        {
            if (p.url == null || !p.url.StartsWith(Download, StringComparison.Ordinal)) throw new UserError("다운로드 주소가 올바르지 않아요.");
            cancel.ThrowIfCancellationRequested();
            var req = (HttpWebRequest)WebRequest.Create(p.url);
            req.UserAgent = "WorkTools";
            req.Timeout = req.ReadWriteTimeout = 30000;
            string hash;
            try
            {
                using (cancel.Register(req.Abort))
                using (var res = req.GetResponse())
                using (var input = res.GetResponseStream())
                using (var output = File.Create(dest))
                using (var sha = SHA256.Create())
                {
                    var buf = new byte[1 << 16];
                    long done = 0;
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        output.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                        done += n;
                        if (done > p.size) break;   // 목록에 적힌 크기보다 큼: 아래 해시 검사에서 걸림
                        progress((double)done / p.size);
                    }
                    sha.TransformFinalBlock(buf, 0, 0);
                    hash = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
            }
            catch (Exception e)
            {
                cancel.ThrowIfCancellationRequested();
                if (e is WebException || (e is IOException && e.InnerException is System.Net.Sockets.SocketException))
                    throw new UserError("내려받지 못했어요. 인터넷 연결을 확인하고 다시 눌러 주세요.");
                throw;
            }
            cancel.ThrowIfCancellationRequested();
            if (hash != p.sha256) throw new UserError("받은 파일이 원본과 달라서 설치하지 않았어요. 잠시 뒤 다시 눌러 주세요.");
        }

        static void Extract(string zip, string dest)
        {
            using (var a = ZipFile.OpenRead(zip))
            {
                var files = a.Entries.Select(e => new { e, n = e.FullName.Replace('\\', '/') }).Where(x => !x.n.EndsWith("/")).ToList();
                // 압축 안에 폴더 하나로 묶여 있으면 그 폴더는 벗겨 냄
                string top = files.Count > 0 && files[0].n.Contains("/") ? files[0].n.Substring(0, files[0].n.IndexOf('/') + 1) : "";
                if (!files.All(x => x.n.StartsWith(top, StringComparison.Ordinal))) top = "";
                foreach (var f in files)
                {
                    string rel = f.n.Substring(top.Length);
                    if (!SafeRelative(rel)) throw new UserError("압축 파일에 잘못된 경로가 있어요.");
                    string path = Path.Combine(dest, rel.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    f.e.ExtractToFile(path);
                }
            }
        }

        // ---------- 설치·업데이트 ----------
        public void Install(Entry p, string importFrom, Action<double> progress, CancellationToken cancel)
        {
            RequireClosed(p);
            string work = Path.Combine(Root, "tmp", Guid.NewGuid().ToString("N")), fresh = Path.Combine(work, "new");
            Directory.CreateDirectory(fresh);
            try
            {
                string dl = Path.Combine(work, "download");
                Fetch(p, dl, progress, cancel);
                if (p.file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Extract(dl, fresh);
                else File.Move(dl, Path.Combine(fresh, p.exe));
                if (!File.Exists(Path.Combine(fresh, p.exe))) throw new UserError("받은 파일에 실행 파일이 없어요.");
                cancel.ThrowIfCancellationRequested();
                RequireClosed(p);
                if (importFrom != null) Import(p, importFrom, Path.Combine(work, "import"));
                Apply(p, fresh, Path.Combine(work, "old"));
            }
            finally { TryDeleteDir(work); }
        }

        void Apply(Entry p, string fresh, string backup)
        {
            string app = AppDir(p);
            Directory.CreateDirectory(app);
            var old = ReadManifest(p);
            var files = Directory.GetFiles(fresh, "*", SearchOption.AllDirectories).Select(f => f.Substring(fresh.Length + 1)).ToList();
            var moved = new List<string>();
            var added = new List<string>();
            try
            {
                // 이전 버전 파일과 겹치는 파일을 옆으로 치워 두고(실패하면 되돌림) 새 파일을 넣음
                foreach (var rel in old.Union(files, StringComparer.OrdinalIgnoreCase))
                {
                    string cur = Path.Combine(app, rel);
                    if (IsData(p, rel) || !File.Exists(cur)) continue;
                    MoveFile(cur, Path.Combine(backup, rel));
                    moved.Add(rel);
                }
                foreach (var rel in files)
                {
                    string dst = Path.Combine(app, rel);
                    if (File.Exists(dst)) continue;   // 사용자 설정은 그대로 둠
                    MoveFile(Path.Combine(fresh, rel), dst);
                    added.Add(rel);
                }
                string tmp = StatePath(p) + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(new State { version = p.version, exe = p.exe, files = files }), new UTF8Encoding(false));
                if (File.Exists(StatePath(p))) File.Replace(tmp, StatePath(p), null);
                else File.Move(tmp, StatePath(p));
            }
            catch (Exception e)
            {
                foreach (var rel in added) try { File.Delete(Path.Combine(app, rel)); } catch (Exception) { }
                foreach (var rel in moved) try { MoveFile(Path.Combine(backup, rel), Path.Combine(app, rel)); } catch (Exception) { }
                if (e is IOException || e is UnauthorizedAccessException)
                    throw new UserError("파일을 바꾸지 못했어요. 프로그램을 닫고 다시 눌러 주세요.\n\n" + e.Message);
                throw;
            }
            RemoveEmptyDirs(app);
        }

        List<string> ReadManifest(Entry p)
        {
            try { return Json.Deserialize<State>(File.ReadAllText(StatePath(p), Encoding.UTF8)).files.Where(SafeRelative).ToList(); }
            catch (Exception) { return new List<string>(); }
        }

        static bool IsData(Entry p, string rel)
        {
            rel = rel.Replace('/', '\\');
            return p.data.Any(d => rel.Equals(d.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith(d.Replace('/', '\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }

        static void MoveFile(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Move(from, to);
        }

        // ---------- 이미 쓰던 설정 ----------
        public string FindExistingData(Entry p)
        {
            if (p.data.Any(d => Exists(Path.Combine(AppDir(p), d)))) return null;
            foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
            {
                string dir = DataNextTo(p, Path.Combine(Environment.GetFolderPath(f), p.name + ".lnk"));
                if (dir != null) return dir;
            }
            return null;
        }

        public static string DataNextTo(Entry p, string lnk)
        {
            if (!File.Exists(lnk)) return null;
            try
            {
                dynamic s = OpenLink(lnk);
                foreach (string dir in new[] { (string)s.WorkingDirectory, Path.GetDirectoryName((string)s.TargetPath) })
                    if (!string.IsNullOrEmpty(dir) && p.data.Any(d => Exists(Path.Combine(dir, d)))) return dir;
            }
            catch (Exception) { /* 깨진 바로가기 */ }
            return null;
        }

        static bool Exists(string path) { return File.Exists(path) || Directory.Exists(path); }

        // 모두 복사된 다음에 옮겨서, 중간에 실패해도 반쪽짜리 설정이 남지 않게 함
        void Import(Entry p, string from, string temp)
        {
            var copied = new List<string>();
            foreach (var d in p.data)
            {
                string src = Path.Combine(from, d);
                var files = File.Exists(src) ? new[] { src }
                    : Directory.Exists(src) ? Directory.GetFiles(src, "*", SearchOption.AllDirectories) : new string[0];
                foreach (var f in files)
                {
                    string rel = d + f.Substring(src.Length), to = Path.Combine(temp, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    try { File.Copy(f, to); }
                    catch (IOException) { throw new UserError("쓰던 설정을 복사하지 못했어요. 기존 프로그램을 닫고 다시 눌러 주세요."); }
                    copied.Add(rel);
                }
            }
            foreach (var rel in copied)
                if (!File.Exists(Path.Combine(AppDir(p), rel))) MoveFile(Path.Combine(temp, rel), Path.Combine(AppDir(p), rel));
        }

        // ---------- 실행·삭제 ----------
        public void Launch(Entry p)
        {
            string exe = Path.Combine(AppDir(p), GetState(p).exe);
            WriteSeeds(p, exe);
            Process.Start(new ProcessStartInfo(exe, p.args ?? "") { WorkingDirectory = AppDir(p), UseShellExecute = true });
        }

        public void WriteSeeds(Entry p, string exe)
        {
            foreach (var s in p.seed)
            {
                string path = Path.Combine(s.at == "programs" ? programsDir : AppDir(p), s.path.Replace('/', '\\'));
                string text = (s.text ?? "").Replace("{exe}", Json.Serialize(exe));
                if (File.Exists(path) && (s.at == "programs" || File.ReadAllText(path) == text)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
        }

        public void Uninstall(Entry p)
        {
            RequireClosed(p);
            foreach (var rel in ReadManifest(p))
            {
                string f = Path.Combine(AppDir(p), rel);
                if (IsData(p, rel) || !File.Exists(f)) continue;
                try { File.Delete(f); }
                catch (Exception e) { throw new UserError("지우지 못한 파일이 있어요. 프로그램을 닫고 다시 눌러 주세요.\n\n" + e.Message); }
            }
            File.Delete(StatePath(p));
            RemoveEmptyDirs(AppDir(p));
        }

        static void RemoveEmptyDirs(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var d in Directory.GetDirectories(dir)) RemoveEmptyDirs(d);
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (IOException) { }
        }

        static void TryDeleteDir(string dir) { try { Directory.Delete(dir, true); } catch (Exception) { } }

        public void CleanTemp() { TryDeleteDir(Path.Combine(Root, "tmp")); }

        // ---------- 바로가기 ----------
        static dynamic OpenLink(string path)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            return shell.CreateShortcut(path);
        }

        public static void MakeLink(string path, string exe, string desc)
        {
            dynamic s = OpenLink(path);
            s.TargetPath = exe;
            s.WorkingDirectory = Path.GetDirectoryName(exe);
            s.IconLocation = exe + ",0";
            s.Description = desc;
            s.Save();
        }
    }
}
