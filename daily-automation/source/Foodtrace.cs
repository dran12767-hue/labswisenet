// 굿밸런스 데일리 자동화 - 식약처(식품이력관리시스템) 출고정보 자동 업로드
// Edge를 원격 디버깅(CDP)으로 열어 로그인 → 출고관리 → 엑셀업로드 → 검증까지 하고,
// 마지막 "전송"은 사람이 확인해야 진행해요.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace GoodBalanceDaily
{
    // 비밀번호는 Windows 계정으로 암호화(DPAPI)해서 이 PC의 이 사용자만 풀 수 있어요.
    static class Secret
    {
        static readonly byte[] Salt = Encoding.UTF8.GetBytes("GoodBalanceDaily.Foodtrace");

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Salt, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            try
            {
                var data = ProtectedData.Unprotect(Convert.FromBase64String(stored), Salt, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch { return ""; }
        }
    }

    // ── 식약처 전송 기록: 같은 내용(출고 행)을 두 번 보내지 않도록
    // 파일 자체가 아니라 엑셀 안의 데이터 행으로 지문을 만들어서, 같은 판매현황을 다시 변환한 파일도 알아봐요.
    static class SentLog
    {
        static string FilePath { get { return Path.Combine(AppPaths.DataDir, "식약처_전송기록.txt"); } }

        public static string Key(string xlsx)
        {
            var rows = Xlsx.ReadFirstSheet(xlsx);
            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                if (row.Key < 2) continue; // 1행 = 머리글
                string line = string.Join("|", row.Value.OrderBy(c => c.Key).Select(c => c.Key + "=" + (c.Value ?? "").Trim()));
                if (line.Replace("|", "").Length == 0) continue;
                sb.Append(line).Append('\n');
            }
            if (sb.Length == 0) return null;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "");
        }

        // 이미 보낸 기록이면 그때 정보(날짜, 파일 이름)를 돌려줘요
        public static string Find(string key)
        {
            if (key == null || !File.Exists(FilePath)) return null;
            foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var p = line.Split('\t');
                if (p.Length >= 3 && p[0] == key) return p[1] + " · " + p[2];
            }
            return null;
        }

        public static void Add(string key, string file, int rows)
        {
            if (key == null) return;
            File.AppendAllText(FilePath, key + "\t" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\t" + Path.GetFileName(file) + "\t" + rows + "건" + Environment.NewLine, new UTF8Encoding(true));
        }
    }

    // ── Chrome DevTools Protocol 최소 클라이언트
    class Cdp : IDisposable
    {
        readonly ClientWebSocket ws = new ClientWebSocket();
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        readonly ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>> pending = new ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>>();
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        int nextId;
        public event Action<string, Dictionary<string, object>> Event;
        public bool Closed { get; private set; }

        public Cdp(string wsUrl)
        {
            ws.ConnectAsync(new Uri(wsUrl), CancellationToken.None).Wait(10000);
            if (ws.State != WebSocketState.Open) throw new Exception("Edge에 연결하지 못했어요.");
            Task.Factory.StartNew(ReceiveLoop, TaskCreationOptions.LongRunning);
        }

        void ReceiveLoop()
        {
            var buf = new byte[1 << 16];
            var ms = new MemoryStream();
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).Result;
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(ms.ToArray());
                    ms.SetLength(0);
                    Dictionary<string, object> msg;
                    try { msg = json.Deserialize<Dictionary<string, object>>(text); } catch { continue; }
                    if (msg.ContainsKey("id"))
                    {
                        TaskCompletionSource<Dictionary<string, object>> tcs;
                        if (pending.TryRemove(Convert.ToInt32(msg["id"]), out tcs)) tcs.TrySetResult(msg);
                    }
                    else if (msg.ContainsKey("method"))
                    {
                        var h = Event;
                        var p = msg.ContainsKey("params") ? msg["params"] as Dictionary<string, object> : null;
                        if (h != null) try { h((string)msg["method"], p ?? new Dictionary<string, object>()); } catch { }
                    }
                }
            }
            catch { }
            Closed = true;
            foreach (var kv in pending) kv.Value.TrySetException(new Exception("Edge 창이 닫혔어요."));
        }

        public Dictionary<string, object> Call(string method, object prms = null, int timeoutMs = 30000)
        {
            if (Closed) throw new Exception("Edge 창이 닫혔어요.");
            int id = Interlocked.Increment(ref nextId);
            var tcs = new TaskCompletionSource<Dictionary<string, object>>();
            pending[id] = tcs;
            var req = new Dictionary<string, object> { { "id", id }, { "method", method }, { "params", prms ?? new Dictionary<string, object>() } };
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(req));
            sendLock.Wait();
            try { ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).Wait(); }
            finally { sendLock.Release(); }
            if (!tcs.Task.Wait(timeoutMs)) { pending.TryRemove(id, out tcs); throw new TimeoutException("Edge 응답이 없어요: " + method); }
            var res = tcs.Task.Result;
            if (res.ContainsKey("error"))
            {
                var err = res["error"] as Dictionary<string, object>;
                throw new Exception(method + " 실패: " + (err != null && err.ContainsKey("message") ? err["message"] : "알 수 없는 오류"));
            }
            return res.ContainsKey("result") ? res["result"] as Dictionary<string, object> : new Dictionary<string, object>();
        }

        // 페이지에서 JS 실행 후 값 반환 (예외는 C# 예외로)
        public object Eval(string expr, bool userGesture = false, int timeoutMs = 30000)
        {
            var r = Call("Runtime.evaluate", new Dictionary<string, object> {
                { "expression", expr }, { "returnByValue", true }, { "awaitPromise", true }, { "userGesture", userGesture } }, timeoutMs);
            if (r.ContainsKey("exceptionDetails"))
            {
                var d = r["exceptionDetails"] as Dictionary<string, object>;
                string m = "스크립트 오류";
                if (d != null)
                {
                    var ex = d.ContainsKey("exception") ? d["exception"] as Dictionary<string, object> : null;
                    m = ex != null && ex.ContainsKey("description") ? Convert.ToString(ex["description"]) : Convert.ToString(d.ContainsKey("text") ? d["text"] : m);
                }
                throw new Exception(m);
            }
            var res = r.ContainsKey("result") ? r["result"] as Dictionary<string, object> : null;
            return res != null && res.ContainsKey("value") ? res["value"] : null;
        }

        public void Dispose()
        {
            try { cts.Cancel(); } catch { }
            try { if (ws.State == WebSocketState.Open) ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(2000); } catch { }
            ws.Dispose();
        }
    }

    class FoodtraceFileResult
    {
        public string File;
        public bool Sent;
        public bool Skipped;   // 이미 보낸 내용이라 건너뜀
        public string Message;
    }

    // ── 식약처 업로드 진행
    class FoodtraceUploader
    {
        public const string DefaultUrl = "https://app.tfood.go.kr/tfapp/ftmsApp/index.html";

        readonly string url, id, pw;
        readonly Action<string> progress;
        // 검증 통과 후 전송 여부를 사람에게 물어요 (파일 이름, 건수, 사이트 메시지) → true면 전송
        readonly Func<string, int, string, bool> askSend;
        readonly BlockingCollection<Dictionary<string, object>> dialogs = new BlockingCollection<Dictionary<string, object>>();
        readonly BlockingCollection<Dictionary<string, object>> choosers = new BlockingCollection<Dictionary<string, object>>();
        Cdp cdp;

        public FoodtraceUploader(string url, string id, string pw, Action<string> progress, Func<string, int, string, bool> askSend)
        {
            this.url = string.IsNullOrEmpty(url) ? DefaultUrl : url;
            this.id = id; this.pw = pw;
            this.progress = progress; this.askSend = askSend;
        }

        void Say(string s) { if (progress != null) progress(s); }

        public static string ProfileDir { get { return Path.Combine(AppPaths.DataDir, "식약처_브라우저"); } }

        public static string FindEdge()
        {
            var cands = new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Edge\Application\msedge.exe") };
            return cands.FirstOrDefault(File.Exists);
        }

        public List<FoodtraceFileResult> Run(List<string> files)
        {
            var results = new List<FoodtraceFileResult>();
            Connect();
            try
            {
                cdp.Event += OnEvent;
                cdp.Call("Page.enable");
                cdp.Call("Runtime.enable");
                cdp.Call("Page.setInterceptFileChooserDialog", new Dictionary<string, object> { { "enabled", true } });

                Say("식약처 사이트를 여는 중이에요");
                WaitFor(() => Js("typeof nexacro!=='undefined' && !!nexacro.getApplication && !!nexacro.getApplication() && !!nexacro.getApplication().gvLoginFrame"), 60, "식약처 사이트가 열리지 않았어요.");
                Inject();
                WaitFor(() => Js("__gb.ready()"), 60, "식약처 로그인 화면이 열리지 않았어요.");

                if (!Js("__gb.loggedIn()"))
                {
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(pw)) throw new Exception("설정에 식약처 아이디와 비밀번호를 넣어 주세요.");
                    Say("로그인하는 중이에요");
                    cdp.Eval("__gb.login(" + Q(id) + "," + Q(pw) + ")");
                    WaitFor(() => Js("__gb.loggedIn()"), 40, "로그인하지 못했어요. 아이디와 비밀번호를 확인해 주세요.", true);
                }

                Say("출고관리 화면을 여는 중이에요");
                var open = Convert.ToString(cdp.Eval("__gb.openMenu()"));
                if (open == "nomenu") throw new Exception("왼쪽 메뉴에서 '출고관리'를 찾지 못했어요.");
                WaitFor(() => Js("!!__gb.work()"), 30, "출고관리 화면이 열리지 않았어요.", true);
                Thread.Sleep(1500);

                foreach (var f in files)
                {
                    var r = new FoodtraceFileResult { File = f };
                    results.Add(r);
                    try { UploadOne(f, r); }
                    catch (Exception ex) { r.Message = ex.Message; }
                    try { if (Js("!!__gb.pop()")) { cdp.Eval("__gb.closePop()"); Thread.Sleep(800); } } catch { }
                    if (cdp.Closed) break;
                }
            }
            finally
            {
                // Edge 창은 그대로 둬요 (결과 확인용). 연결만 끊어요.
                cdp.Dispose();
            }
            return results;
        }

        // 점검용: 연결하고 화면이 준비되는지만 확인
        public string CheckOnly()
        {
            Connect();
            try
            {
                cdp.Event += OnEvent;
                cdp.Call("Page.enable");
                cdp.Call("Page.setInterceptFileChooserDialog", new Dictionary<string, object> { { "enabled", true } });
                Say("connected");
                WaitFor(() => Js("typeof nexacro!=='undefined' && !!nexacro.getApplication && !!nexacro.getApplication() && !!nexacro.getApplication().gvLoginFrame"), 60, "nexacro not ready");
                Inject();
                WaitFor(() => Js("__gb.ready()"), 60, "login frame not ready");
                return "ready loggedIn=" + Js("__gb.loggedIn()");
            }
            finally { cdp.Dispose(); }
        }

        void UploadOne(string file, FoodtraceFileResult r)
        {
            string name = Path.GetFileName(file);
            string key = SentLog.Key(file);
            if (key == null) throw new Exception("파일에 출고 정보가 없어요.");
            string before = SentLog.Find(key);
            if (before != null) { r.Skipped = true; r.Message = "이미 전송한 내용이라 건너뛰었어요 (" + before + ")"; return; }
            Say(name + " · 엑셀업로드 창을 여는 중이에요");
            while (dialogs.Count > 0) { Dictionary<string, object> d; dialogs.TryTake(out d); }
            while (choosers.Count > 0) { Dictionary<string, object> d; choosers.TryTake(out d); }

            cdp.Eval("__gb.openPop()");
            WaitFor(() => Js("!!__gb.pop()"), 30, "엑셀업로드 창이 열리지 않았어요.", true);
            Thread.Sleep(1000);

            Say(name + " · 파일을 올리는 중이에요");
            cdp.Eval("__gb.pickFile()", true);
            Dictionary<string, object> ch;
            if (!choosers.TryTake(out ch, 15000)) throw new Exception("파일 선택 창을 열지 못했어요.");
            cdp.Call("DOM.setFileInputFiles", new Dictionary<string, object> {
                { "files", new[] { file } }, { "backendNodeId", ch["backendNodeId"] } });

            int rows = 0;
            var until = DateTime.Now.AddSeconds(90);
            while (DateTime.Now < until)
            {
                Thread.Sleep(700);
                var d = TakeDialog(0);
                if (d != null) { Answer(true); throw new Exception("파일을 읽지 못했어요: " + Msg(d)); }
                rows = Convert.ToInt32(cdp.Eval("__gb.rows()"));
                if (rows > 0) { Thread.Sleep(1500); rows = Convert.ToInt32(cdp.Eval("__gb.rows()")); break; }
            }
            if (rows <= 0) throw new Exception("파일에서 출고 정보를 읽지 못했어요. 추적관리번호 칸을 확인해 주세요.");

            Say(name + " · " + rows + "건 검증하는 중이에요");
            cdp.Eval("__gb.verify()");
            var start = DateTime.Now;
            while (true)
            {
                var d = TakeDialog(1000);
                if (d == null)
                {
                    if (cdp.Closed) throw new Exception("Edge 창이 닫혔어요.");
                    if ((DateTime.Now - start).TotalMinutes > 10) throw new Exception("검증이 끝나지 않았어요. Edge 창에서 확인해 주세요.");
                    continue;
                }
                string type = Convert.ToString(d["type"]);
                string m = Msg(d);
                if (type == "confirm" && m.Contains("검증을 진행"))
                {
                    Answer(true); // 검증만 진행 (전송 아님)
                    start = DateTime.Now;
                }
                else if (type == "confirm" && m.Contains("전송"))
                {
                    bool go = askSend(name, rows, m);
                    Answer(go);
                    if (!go) { r.Message = "전송하지 않았어요 (검증 통과 " + rows + "건)"; return; }
                    Say(name + " · 전송하는 중이에요");
                    var done = TakeDialog(120000);
                    if (done == null) { r.Message = "전송 결과를 확인하지 못했어요. 사이트에서 확인해 주세요."; return; }
                    Answer(true);
                    string dm = Msg(done);
                    r.Sent = dm.Contains("전송하였습니다") || dm.Contains("전송했");
                    r.Message = r.Sent ? rows + "건 전송했어요" : "사이트 메시지: " + dm;
                    if (r.Sent) try { SentLog.Add(key, file, rows); } catch { }
                    return;
                }
                else
                {
                    Answer(true);
                    if (m.Contains("에러"))
                    {
                        Thread.Sleep(800);
                        var errs = cdp.Eval("__gb.results()") as object[];
                        var lines = errs == null ? new List<string>() : errs.Select(Convert.ToString).Take(8).ToList();
                        r.Message = "검증 오류가 있어서 전송하지 않았어요" + (lines.Count > 0 ? "\n" + string.Join("\n", lines) : "");
                    }
                    else r.Message = "사이트 메시지: " + m;
                    return;
                }
            }
        }

        // ── 내부 도우미
        void OnEvent(string method, Dictionary<string, object> p)
        {
            if (method == "Page.javascriptDialogOpening") dialogs.Add(p);
            else if (method == "Page.fileChooserOpened") choosers.Add(p);
        }

        Dictionary<string, object> TakeDialog(int ms)
        {
            Dictionary<string, object> d;
            return dialogs.TryTake(out d, ms) ? d : null;
        }

        void Answer(bool accept)
        {
            try { cdp.Call("Page.handleJavaScriptDialog", new Dictionary<string, object> { { "accept", accept } }); } catch { }
        }

        static string Msg(Dictionary<string, object> d) { return d != null && d.ContainsKey("message") ? Convert.ToString(d["message"]) : ""; }

        bool Js(string expr)
        {
            try { return Convert.ToBoolean(cdp.Eval(expr) ?? false); }
            catch { return false; }
        }

        // 조건이 될 때까지 기다리기. failOnDialog면 그 사이 뜬 알림창 내용을 오류로 보여요.
        void WaitFor(Func<bool> cond, int seconds, string fail, bool failOnDialog = false)
        {
            var until = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < until)
            {
                if (cdp.Closed) throw new Exception("Edge 창이 닫혔어요.");
                if (cond()) return;
                if (failOnDialog)
                {
                    var d = TakeDialog(0);
                    if (d != null) { Answer(true); throw new Exception(fail + "\n사이트 메시지: " + Msg(d)); }
                }
                Thread.Sleep(500);
            }
            throw new Exception(fail);
        }

        void Inject()
        {
            string script;
            using (var s = typeof(FoodtraceUploader).Assembly.GetManifestResourceStream("foodtrace.js"))
            using (var rd = new StreamReader(s, Encoding.UTF8)) script = rd.ReadToEnd();
            cdp.Eval(script);
            // 새로고침해도 다시 넣어지도록
            cdp.Call("Page.addScriptToEvaluateOnNewDocument", new Dictionary<string, object> { { "source", script } });
        }

        static string Q(string s) { return new JavaScriptSerializer().Serialize(s ?? ""); }

        // Edge를 전용 프로필 + 원격 디버깅으로 열고 식약처 탭에 연결
        void Connect()
        {
            string edge = FindEdge();
            if (edge == null) throw new Exception("Microsoft Edge를 찾지 못했어요.");
            Directory.CreateDirectory(ProfileDir);
            string portFile = Path.Combine(ProfileDir, "DevToolsActivePort");

            int port = ReadPort(portFile);
            if (port > 0 && !Alive(port)) port = 0;
            if (port == 0)
            {
                try { File.Delete(portFile); } catch { }
                Process.Start(new ProcessStartInfo(edge,
                    "--remote-debugging-port=0 --user-data-dir=\"" + ProfileDir + "\" --no-first-run --no-default-browser-check --disable-sync --disable-features=msImplicitSignin,msEdgeSyncConsent --new-window \"" + url + "\"") { UseShellExecute = false });
                var until = DateTime.Now.AddSeconds(30);
                while (DateTime.Now < until && (port = ReadPort(portFile)) == 0) Thread.Sleep(300);
                if (port == 0) throw new Exception("Edge를 열지 못했어요.");
                Thread.Sleep(1500);
            }

            string wsUrl = null;
            var until2 = DateTime.Now.AddSeconds(20);
            while (wsUrl == null && DateTime.Now < until2)
            {
                wsUrl = FindTab(port);
                if (wsUrl == null)
                {
                    // 이미 열린 Edge면 새 탭으로 열기
                    try { Http("PUT", "http://127.0.0.1:" + port + "/json/new?" + url); } catch { }
                    Thread.Sleep(1500);
                }
            }
            if (wsUrl == null) throw new Exception("식약처 탭을 찾지 못했어요.");
            cdp = new Cdp(wsUrl);
        }

        static int ReadPort(string file)
        {
            try
            {
                if (!File.Exists(file)) return 0;
                string first;
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var rd = new StreamReader(fs)) first = rd.ReadLine();
                int p; return int.TryParse((first ?? "").Trim(), out p) ? p : 0;
            }
            catch { return 0; }
        }

        static bool Alive(int port)
        {
            try { Http("GET", "http://127.0.0.1:" + port + "/json/version"); return true; } catch { return false; }
        }

        static string FindTab(int port)
        {
            var list = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(Http("GET", "http://127.0.0.1:" + port + "/json/list"));
            var tab = list.FirstOrDefault(t => Convert.ToString(t["type"]) == "page" && Convert.ToString(t["url"]).Contains("tfood.go.kr"));
            return tab != null && tab.ContainsKey("webSocketDebuggerUrl") ? Convert.ToString(tab["webSocketDebuggerUrl"]) : null;
        }

        static string Http(string method, string u)
        {
            var req = (HttpWebRequest)WebRequest.Create(u);
            req.Method = method; req.Timeout = 5000; req.Proxy = null;
            using (var res = req.GetResponse())
            using (var rd = new StreamReader(res.GetResponseStream(), Encoding.UTF8)) return rd.ReadToEnd();
        }
    }
}
