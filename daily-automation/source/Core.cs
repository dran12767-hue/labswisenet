// 굿밸런스 데일리 자동화 - 변환 엔진
// .NET Framework 4 / C# 5 (Windows 기본 csc.exe로 빌드)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace GoodBalanceDaily
{
    static class AppPaths
    {
        public static string DataDirOverride;

        public static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        public static string DataDir
        {
            get
            {
                string d = DataDirOverride ?? Path.Combine(BaseDir, "데이터");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string TemplateDir { get { return Path.Combine(BaseDir, "양식"); } }
        public static string TraceTemplate { get { return Path.Combine(TemplateDir, "식약처_추적이력_양식.xlsx"); } }
        public static string CashTemplate { get { return Path.Combine(TemplateDir, "홈택스_현금영수증_양식.xlsx"); } }
        public static string ProductsFile { get { return Path.Combine(DataDir, "제품목록.csv"); } }
        public static string SettingsFile { get { return Path.Combine(DataDir, "설정.ini"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "작업기록.txt"); } }
        public static string CashRowLogFile { get { return Path.Combine(DataDir, "현금영수증_변환기록.txt"); } }
    }

    // 현금영수증으로 이미 만든 판매 행 기록 (순현금 파일과 전체 판매현황에 같은 행이 있어도 한 번만 발급)
    static class CashRowLog
    {
        public static HashSet<string> Load()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (!File.Exists(AppPaths.CashRowLogFile)) return set;
            foreach (var l in File.ReadAllLines(AppPaths.CashRowLogFile, Encoding.UTF8))
                if (l.Trim().Length > 0) set.Add(l);
            return set;
        }

        public static void Add(IEnumerable<string> keys)
        {
            var cutoff = DateTime.Today.AddDays(-120).ToString("yyyyMMdd");
            var keep = Load().Where(k => string.CompareOrdinal(k.Length >= 8 ? k.Substring(0, 8) : "", cutoff) >= 0);
            File.WriteAllLines(AppPaths.CashRowLogFile, keep.Concat(keys).Distinct().ToArray(), new UTF8Encoding(true));
        }
    }

    static class Logger
    {
        public static void Write(string message)
        {
            try
            {
                File.AppendAllText(AppPaths.LogFile,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine,
                    new UTF8Encoding(true));
            }
            catch { }
        }
    }

    // ───────────────────────── 설정 ─────────────────────────
    class Settings
    {
        public string WatchFolders;
        public string OutputRoot;
        public string CustomerFile;
        public string CashKeyword;
        public int Threshold;
        public string DefaultBizNo;
        public string CashIssueNo;
        public string HometaxUrl;
        public bool DeleteOriginals;
        public int WaitSeconds;
        public string ReminderTime;
        public bool AutoWatch;
        public string FoodtraceUrl;
        public string FoodtraceId;
        public string FoodtracePw;   // Secret.Protect로 암호화된 값
        public bool FoodtraceAutoSend; // 검증 통과하면 확인 없이 바로 전송

        public static Settings Defaults()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var s = new Settings();
            s.WatchFolders = desktop + ";" + downloads;
            s.OutputRoot = Path.Combine(desktop, "주요업무");
            s.CustomerFile = Path.Combine(desktop, "pro", "추적이력_거래처추가.csv");
            s.CashKeyword = "순현금";
            s.Threshold = 10;
            s.DefaultBizNo = "999-99-99902";
            s.CashIssueNo = "010-000-1234";
            s.HometaxUrl = "https://www.hometax.go.kr";
            s.DeleteOriginals = true;
            s.WaitSeconds = 20;
            s.ReminderTime = "09:30";
            s.AutoWatch = true;
            s.FoodtraceUrl = "https://app.tfood.go.kr/tfapp/ftmsApp/index.html";
            s.FoodtraceId = "";
            s.FoodtracePw = "";
            return s;
        }

        public static bool Exists() { return File.Exists(AppPaths.SettingsFile); }

        public static Settings Load()
        {
            var s = Defaults();
            if (!File.Exists(AppPaths.SettingsFile)) return s;
            foreach (string raw in File.ReadAllLines(AppPaths.SettingsFile, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                int n;
                switch (key)
                {
                    case "감시폴더": if (val.Length > 0) s.WatchFolders = string.Join(";", (new Settings { WatchFolders = val }).WatchFolderList()); break;
                    case "저장위치": if (val.Length > 0) s.OutputRoot = ResolveFolder(val); break;
                    case "거래처파일": s.CustomerFile = val; break;
                    case "현금영수증판별문구": s.CashKeyword = val; break;
                    case "실제사업자번호기준수량": if (int.TryParse(val, out n) && n > 0) s.Threshold = n; break;
                    case "기본사업자번호": s.DefaultBizNo = val; break;
                    case "현금영수증발급수단번호": s.CashIssueNo = val; break;
                    case "홈택스주소": s.HometaxUrl = val; break;
                    case "원본삭제": s.DeleteOriginals = val == "1" || val.ToLowerInvariant() == "true"; break;
                    case "감지후대기초": if (int.TryParse(val, out n) && n >= 3) s.WaitSeconds = n; break;
                    case "평일알림시각": s.ReminderTime = val; break;
                    case "자동감시": s.AutoWatch = val == "1" || val.ToLowerInvariant() == "true"; break;
                    case "식약처주소": if (val.Length > 0) s.FoodtraceUrl = val; break;
                    case "식약처아이디": s.FoodtraceId = val; break;
                    case "식약처비밀번호": s.FoodtracePw = val; break;
                    case "식약처자동전송": s.FoodtraceAutoSend = val == "1" || val.ToLowerInvariant() == "true"; break;
                }
            }
            return s;
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 굿밸런스 데일리 자동화 설정 (프로그램의 [설정] 탭에서 바꾸는 것을 권장합니다)");
            sb.AppendLine("감시폴더=" + WatchFolders);
            sb.AppendLine("저장위치=" + OutputRoot);
            sb.AppendLine("거래처파일=" + CustomerFile);
            sb.AppendLine("현금영수증판별문구=" + CashKeyword);
            sb.AppendLine("실제사업자번호기준수량=" + Threshold);
            sb.AppendLine("기본사업자번호=" + DefaultBizNo);
            sb.AppendLine("현금영수증발급수단번호=" + CashIssueNo);
            sb.AppendLine("홈택스주소=" + HometaxUrl);
            sb.AppendLine("원본삭제=" + (DeleteOriginals ? "1" : "0"));
            sb.AppendLine("감지후대기초=" + WaitSeconds);
            sb.AppendLine("평일알림시각=" + ReminderTime);
            sb.AppendLine("자동감시=" + (AutoWatch ? "1" : "0"));
            sb.AppendLine("식약처주소=" + FoodtraceUrl);
            sb.AppendLine("식약처아이디=" + FoodtraceId);
            sb.AppendLine("# 식약처 비밀번호는 이 PC의 Windows 계정으로 암호화되어 있어요");
            sb.AppendLine("식약처비밀번호=" + FoodtracePw);
            sb.AppendLine("식약처자동전송=" + (FoodtraceAutoSend ? "1" : "0"));
            File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), new UTF8Encoding(true));
        }

        public string[] WatchFolderList()
        {
            return (WatchFolders ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => ResolveFolder(x)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        // "바탕화면", "바탕 화면", "다운로드" 같은 이름도 실제 폴더 경로로 바꿔 줌
        public static string ResolveFolder(string raw)
        {
            string v = (raw ?? "").Trim().Trim('"').Trim();
            if (v.Length == 0) return "";
            string key = v.Replace(" ", "").ToLowerInvariant();
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (key == "바탕화면" || key == "desktop") return desktop;
            if (key == "다운로드" || key == "downloads" || key == "download") return Path.Combine(profile, "Downloads");
            if (key == "문서" || key == "documents" || key == "내문서") return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!Path.IsPathRooted(v))
            {
                // "주요업무"처럼 이름만 쓰면 바탕화면 안의 폴더로 봄
                if (key.StartsWith("바탕화면\\") || key.StartsWith("desktop\\")) return Path.Combine(desktop, v.Substring(v.IndexOf('\\') + 1));
                return Path.Combine(desktop, v);
            }
            return v.TrimEnd('\\');
        }
    }

    // ───────────────────────── CSV ─────────────────────────
    static class Csv
    {
        public static List<string[]> Read(string path)
        {
            var result = new List<string[]>();
            string text = File.ReadAllText(path, Encoding.UTF8);
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (c == '\r') { }
                else if (c == '\n')
                {
                    row.Add(field.ToString()); field.Clear();
                    if (row.Any(x => x.Trim().Length > 0)) result.Add(row.ToArray());
                    row = new List<string>();
                }
                else field.Append(c);
            }
            row.Add(field.ToString());
            if (row.Any(x => x.Trim().Length > 0)) result.Add(row.ToArray());
            return result;
        }

        public static void Write(string path, IEnumerable<string[]> rows)
        {
            var sb = new StringBuilder();
            foreach (var r in rows)
                sb.AppendLine(string.Join(",", r.Select(Quote)));
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
        }

        static string Quote(string v)
        {
            v = v ?? "";
            if (v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) return "\"" + v.Replace("\"", "\"\"") + "\"";
            return v;
        }
    }

    // ───────────────────────── 제품 ─────────────────────────
    class Product
    {
        public bool Enabled = true;
        public string Keyword = "";
        public string ReportName = "";
        public string TraceNo = "";
        public string FilePrefix = "";

        public static readonly string[] Header = { "사용", "인식 키워드", "식약처 제품명", "식품이력추적관리번호", "파일 이름" };

        public static List<Product> Defaults()
        {
            return new List<Product>
            {
                Make("굿밸런스 비타민C LSF", "[굿밸런스] 굿밸런스 비타민C LSF (180캡슐)", "880978320001820280519", "비타민C_LSF"),
                Make("굿밸런스 프로바이오틱스 프로", "굿밸런스 프로바이오틱스 프로 3g x 30포", "880910534178820270518", "프로바이오틱스"),
                Make("굿밸런스 프로테인 프리미엄", "[굿밸런스] 굿밸런스 프로테인 프리미엄(14포)", "880978320008720280607", "프로테인_프리미엄"),
                Make("굿밸런스 메가비타민C 3000", "[굿밸런스] 굿밸런스 메가비타민C 3000 (90포)", "880978320006320280512", "메가비타민C_3000"),
                Make("하이퍼셀 코엔자임Q10 맥스", "하이퍼셀 코엔자임Q10 맥스 (30캡슐, 30g / 랩스와이즈넷)", "1218052520280203", "코엔자임Q10_맥스"),
            };
        }

        static Product Make(string k, string n, string t, string f)
        {
            var p = new Product(); p.Keyword = k; p.ReportName = n; p.TraceNo = t; p.FilePrefix = f; return p;
        }

        public static List<Product> Load()
        {
            if (!File.Exists(AppPaths.ProductsFile))
            {
                var d = Defaults();
                Save(d);
                return d;
            }
            var list = new List<Product>();
            var rows = Csv.Read(AppPaths.ProductsFile);
            foreach (var r in rows.Skip(1))
            {
                if (r.Length < 5) continue;
                var p = new Product();
                p.Enabled = r[0].Trim() != "0" && r[0].Trim().ToLowerInvariant() != "false";
                p.Keyword = r[1].Trim(); p.ReportName = r[2].Trim(); p.TraceNo = r[3].Trim(); p.FilePrefix = r[4].Trim();
                if (p.Keyword.Length > 0) list.Add(p);
            }
            return list;
        }

        public static void Save(List<Product> list)
        {
            var rows = new List<string[]> { Header };
            rows.AddRange(list.Select(p => new[] { p.Enabled ? "1" : "0", p.Keyword, p.ReportName, p.TraceNo, p.FilePrefix }));
            Csv.Write(AppPaths.ProductsFile, rows);
        }

        public static string Validate(Product p)
        {
            if (p.Keyword.Trim().Length == 0) return "인식 키워드가 비어 있습니다.";
            if (p.ReportName.Trim().Length == 0) return "식약처 제품명이 비어 있습니다.";
            if (!Regex.IsMatch(p.TraceNo.Trim(), @"^\d{10,30}$")) return "식품이력추적관리번호는 숫자만 10~30자리로 입력해 주세요.";
            if (p.FilePrefix.Trim().Length == 0) return "파일 이름이 비어 있습니다.";
            if (p.FilePrefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "파일 이름에 쓸 수 없는 문자가 있습니다.";
            return null;
        }
    }

    // ───────────────────────── 거래처 ─────────────────────────
    class CustomerInfo
    {
        public string Name;
        public string BizNo;
        public string Address;
    }

    class CustomerStore
    {
        public readonly string Path;
        public readonly List<CustomerInfo> Items = new List<CustomerInfo>();

        public CustomerStore(string path)
        {
            Path = path;
            if (!File.Exists(path)) return;
            var rows = Csv.Read(path);
            foreach (var r in rows.Skip(1))
            {
                if (r.Length < 2 || r[0].Trim().Length == 0) continue;
                var c = new CustomerInfo();
                c.Name = r[0].Trim(); c.BizNo = r[1].Trim(); c.Address = r.Length > 2 ? r[2].Trim() : "";
                Items.Add(c);
            }
        }

        public CustomerInfo Find(string name)
        {
            string key = Norm(name);
            return Items.LastOrDefault(c => Norm(c.Name) == key);
        }

        public void Upsert(CustomerInfo info)
        {
            var old = Find(info.Name);
            if (old != null) Items.Remove(old);
            Items.Add(info);
        }

        public void Save()
        {
            var rows = new List<string[]> { new[] { "거래처명", "사업자등록번호", "주소" } };
            rows.AddRange(Items.Select(c => new[] { c.Name, c.BizNo, c.Address }));
            Csv.Write(Path, rows);
        }

        static string Norm(string s) { return Regex.Replace(s ?? "", @"\s+", "").ToUpperInvariant(); }

        public static string FormatBizNo(string raw)
        {
            string digits = Regex.Replace(raw ?? "", @"\D", "");
            if (digits.Length != 10) return null;
            return digits.Substring(0, 3) + "-" + digits.Substring(3, 2) + "-" + digits.Substring(5);
        }

        public static string Validate(CustomerInfo c)
        {
            if (string.IsNullOrWhiteSpace(c.Name)) return "거래처명이 비어 있습니다.";
            if (FormatBizNo(c.BizNo) == null) return c.Name + ": 사업자등록번호는 숫자 10자리(000-00-00000)로 입력해 주세요.";
            if ((c.Address ?? "").Trim().Length < 10) return c.Name + ": 주소는 10자 이상 상세히 입력해 주세요.";
            return null;
        }
    }

    // ───────────────────────── XLSX 공통 ─────────────────────────
    static class Xlsx
    {
        public const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        public const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        public static XmlDocument LoadXml(ZipArchive z, string entryName)
        {
            var e = z.GetEntry(entryName);
            if (e == null) return null;
            var doc = new XmlDocument();
            doc.PreserveWhitespace = true;
            using (var s = e.Open()) doc.Load(s);
            return doc;
        }

        public static void SaveXml(ZipArchive z, string entryName, XmlDocument doc)
        {
            var old = z.GetEntry(entryName);
            if (old != null) old.Delete();
            var e = z.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var s = e.Open())
            {
                var ws = new XmlWriterSettings();
                ws.Encoding = new UTF8Encoding(false);
                using (var w = XmlWriter.Create(s, ws)) doc.Save(w);
            }
        }

        public static string ResolveSheet(ZipArchive z, string sheetName)
        {
            var wb = LoadXml(z, "xl/workbook.xml");
            var ns = new XmlNamespaceManager(wb.NameTable);
            ns.AddNamespace("m", MainNs);
            XmlElement sheet = null;
            foreach (XmlElement s in wb.SelectNodes("//m:sheets/m:sheet", ns))
            {
                if (sheetName == null || s.GetAttribute("name") == sheetName) { sheet = s; break; }
            }
            if (sheet == null) throw new InvalidDataException("엑셀 양식에서 '" + (sheetName ?? "첫 번째") + "' 시트를 찾지 못했습니다.");
            string rid = sheet.GetAttribute("id", RelNs);
            var rels = LoadXml(z, "xl/_rels/workbook.xml.rels");
            foreach (XmlElement rel in rels.DocumentElement.SelectNodes("*"))
            {
                if (rel.GetAttribute("Id") != rid) continue;
                string t = rel.GetAttribute("Target").Replace('\\', '/');
                if (t.StartsWith("/")) return t.TrimStart('/');
                return "xl/" + t;
            }
            throw new InvalidDataException("엑셀 시트 연결 정보를 찾지 못했습니다.");
        }

        public static int ColumnIndex(string cellRef)
        {
            int n = 0;
            foreach (char ch in cellRef)
            {
                if (ch >= 'A' && ch <= 'Z') n = n * 26 + (ch - 'A' + 1);
                else if (ch >= 'a' && ch <= 'z') n = n * 26 + (ch - 'a' + 1);
                else break;
            }
            return n - 1;
        }

        public static int RowIndex(string cellRef)
        {
            var m = Regex.Match(cellRef, @"\d+");
            return m.Success ? int.Parse(m.Value) : 0;
        }

        // 첫 번째 시트의 값을 [행번호 → (열번호 → 값)] 형태로 읽음
        public static SortedDictionary<int, Dictionary<int, string>> ReadFirstSheet(string path)
        {
            var result = new SortedDictionary<int, Dictionary<int, string>>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var shared = new List<string>();
                var sst = LoadXml(z, "xl/sharedStrings.xml");
                if (sst != null)
                {
                    var nsS = new XmlNamespaceManager(sst.NameTable); nsS.AddNamespace("m", MainNs);
                    foreach (XmlElement si in sst.SelectNodes("/m:sst/m:si", nsS))
                    {
                        var sb = new StringBuilder();
                        foreach (XmlNode t in si.SelectNodes(".//m:t", nsS))
                        {
                            // 윗주(rPh) 안의 텍스트는 제외
                            if (t.ParentNode != null && t.ParentNode.LocalName == "rPh") continue;
                            sb.Append(t.InnerText);
                        }
                        shared.Add(sb.ToString());
                    }
                }
                string sheetPath = ResolveSheet(z, null);
                var doc = LoadXml(z, sheetPath);
                var ns = new XmlNamespaceManager(doc.NameTable); ns.AddNamespace("m", MainNs);
                foreach (XmlElement row in doc.SelectNodes("/m:worksheet/m:sheetData/m:row", ns))
                {
                    int r = int.Parse(row.GetAttribute("r"));
                    var cells = new Dictionary<int, string>();
                    foreach (XmlElement c in row.SelectNodes("m:c", ns))
                    {
                        string t = c.GetAttribute("t");
                        string val;
                        if (t == "inlineStr")
                        {
                            var isNode = c.SelectSingleNode("m:is", ns);
                            val = isNode == null ? "" : isNode.InnerText;
                        }
                        else
                        {
                            var v = c.SelectSingleNode("m:v", ns);
                            val = v == null ? "" : v.InnerText;
                            if (t == "s" && val.Length > 0)
                            {
                                int idx = int.Parse(val, CultureInfo.InvariantCulture);
                                val = idx < shared.Count ? shared[idx] : "";
                            }
                        }
                        cells[ColumnIndex(c.GetAttribute("r"))] = val;
                    }
                    result[r] = cells;
                }
            }
            return result;
        }
    }

    // 양식 시트의 값만 바꾸고 서식(스타일)은 그대로 유지하는 편집기
    class SheetEditor
    {
        readonly XmlDocument doc;
        readonly XmlNamespaceManager ns;
        readonly XmlElement sheetData;
        readonly SortedDictionary<int, XmlElement> rows = new SortedDictionary<int, XmlElement>();
        readonly Dictionary<int, string> columnStyle = new Dictionary<int, string>();
        readonly XmlElement protoRow;

        public SheetEditor(XmlDocument doc, int firstDataRow)
        {
            this.doc = doc;
            ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("m", Xlsx.MainNs);
            sheetData = (XmlElement)doc.SelectSingleNode("/m:worksheet/m:sheetData", ns);
            foreach (XmlElement row in sheetData.SelectNodes("m:row", ns))
                rows[int.Parse(row.GetAttribute("r"))] = row;
            rows.TryGetValue(firstDataRow, out protoRow);
            if (protoRow != null)
            {
                foreach (XmlElement c in protoRow.SelectNodes("m:c", ns))
                    if (c.HasAttribute("s")) columnStyle[Xlsx.ColumnIndex(c.GetAttribute("r"))] = c.GetAttribute("s");
            }
            // 기존 데이터 지우기 (서식은 유지)
            foreach (var kv in rows)
            {
                if (kv.Key < firstDataRow) continue;
                foreach (XmlElement c in kv.Value.SelectNodes("m:c", ns))
                {
                    c.RemoveAttribute("t");
                    while (c.HasChildNodes) c.RemoveChild(c.FirstChild);
                }
            }
        }

        XmlElement GetRow(int r)
        {
            XmlElement row;
            if (rows.TryGetValue(r, out row)) return row;
            if (protoRow != null)
            {
                row = (XmlElement)protoRow.CloneNode(false);
                row.RemoveAttribute("spans");
            }
            else row = doc.CreateElement("row", Xlsx.MainNs);
            row.SetAttribute("r", r.ToString(CultureInfo.InvariantCulture));
            XmlElement after = null;
            foreach (var kv in rows) { if (kv.Key > r) { after = kv.Value; break; } }
            if (after != null) sheetData.InsertBefore(row, after); else sheetData.AppendChild(row);
            rows[r] = row;
            return row;
        }

        static string ColumnName(int index)
        {
            string s = "";
            index++;
            while (index > 0) { int m = (index - 1) % 26; s = (char)('A' + m) + s; index = (index - 1) / 26; }
            return s;
        }

        XmlElement GetCell(int r, int col)
        {
            var row = GetRow(r);
            string reference = ColumnName(col) + r.ToString(CultureInfo.InvariantCulture);
            XmlElement before = null;
            foreach (XmlElement c in row.SelectNodes("m:c", ns))
            {
                int ci = Xlsx.ColumnIndex(c.GetAttribute("r"));
                if (ci == col) return c;
                if (ci > col) { before = c; break; }
            }
            var cell = doc.CreateElement("c", Xlsx.MainNs);
            cell.SetAttribute("r", reference);
            string style;
            if (columnStyle.TryGetValue(col, out style)) cell.SetAttribute("s", style);
            if (before != null) row.InsertBefore(cell, before); else row.AppendChild(cell);
            return cell;
        }

        static void ClearCell(XmlElement c)
        {
            c.RemoveAttribute("t");
            while (c.HasChildNodes) c.RemoveChild(c.FirstChild);
        }

        public void SetNumber(int r, int col, decimal value)
        {
            var c = GetCell(r, col);
            ClearCell(c);
            var v = doc.CreateElement("v", Xlsx.MainNs);
            v.InnerText = value.ToString(CultureInfo.InvariantCulture);
            c.AppendChild(v);
        }

        public void SetText(int r, int col, string value)
        {
            var c = GetCell(r, col);
            ClearCell(c);
            if (string.IsNullOrEmpty(value)) return;
            c.SetAttribute("t", "inlineStr");
            var isEl = doc.CreateElement("is", Xlsx.MainNs);
            var t = doc.CreateElement("t", Xlsx.MainNs);
            t.InnerText = value;
            if (value.Trim() != value) t.SetAttribute("xml:space", "preserve");
            isEl.AppendChild(t);
            c.AppendChild(isEl);
        }

        public void Clear(int r, int col) { ClearCell(GetCell(r, col)); }
    }

    // ───────────────────────── 이카운트 판매현황 ─────────────────────────
    class SaleRow
    {
        public DateTime Date;
        public int SlipNo;
        public string Customer;
        public string Item;
        public decimal Qty;
        public decimal Total;
        public string Memo;      // 적요 (결제방법/주문자)
        public int SourceRow;
    }

    class SalesFile
    {
        public string Path;
        public string Title;
        public bool HasTotal;
        public List<SaleRow> Rows = new List<SaleRow>();
    }

    static class Ecount
    {
        static readonly Regex DateNo = new Regex(@"^\s*(\d{4})/(\d{1,2})/(\d{1,2})\s*-\s*(\d+)\s*$");

        public static SalesFile Parse(string path)
        {
            var sheet = Xlsx.ReadFirstSheet(path);
            var f = new SalesFile();
            f.Path = path;
            if (sheet.Count == 0) throw new InvalidDataException("엑셀에 내용이 없습니다.");
            var first = sheet.First().Value;
            string title;
            f.Title = first.TryGetValue(0, out title) ? title : "";

            int headerRow = -1;
            Dictionary<int, string> header = null;
            foreach (var kv in sheet)
            {
                if (kv.Value.Values.Any(v => v.Trim() == "일자-No."))
                {
                    headerRow = kv.Key; header = kv.Value; break;
                }
            }
            if (header == null) throw new InvalidDataException("이카운트 판매현황의 열 제목(일자-No.)을 찾지 못했습니다.");
            Func<string, int> col = name =>
            {
                foreach (var h in header) if (h.Value.Trim() == name) return h.Key;
                return -1;
            };
            int cDate = col("일자-No."), cCust = col("거래처명"), cItem = col("품목명"), cQty = col("수량"), cTotal = col("합계"), cMemo = col("적요");
            if (cCust < 0 || cItem < 0 || cQty < 0)
                throw new InvalidDataException("이카운트 판매현황의 열 제목(거래처명, 품목명, 수량)을 찾지 못했습니다.");
            f.HasTotal = cTotal >= 0;

            foreach (var kv in sheet)
            {
                if (kv.Key <= headerRow) continue;
                Func<int, string> get = c =>
                {
                    string v;
                    return c >= 0 && kv.Value.TryGetValue(c, out v) ? v.Trim() : "";
                };
                var m = DateNo.Match(get(cDate));
                if (!m.Success) continue; // 월계, 총합계, 출력시각 행 등
                var r = new SaleRow();
                r.Date = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
                r.SlipNo = int.Parse(m.Groups[4].Value);
                r.Customer = get(cCust);
                r.Item = get(cItem);
                r.Qty = ParseNumber(get(cQty), kv.Key, "수량");
                r.Total = cTotal >= 0 ? ParseNumber(get(cTotal), kv.Key, "합계") : 0m;
                r.Memo = get(cMemo);
                r.SourceRow = kv.Key;
                f.Rows.Add(r);
            }
            return f;
        }

        static readonly Regex PayWord = new Regex(@"^(현|현금|.*(무통장|가상계좌|계좌이체|수기|카드).*)$");

        // 적요에서 주문자 이름 뽑기: "무통장/현/홍길동", "가상계좌/홍길동", "수기주문(무통장)/홍길동/묶음상품" → 홍길동
        // 결제방법으로 시작하지 않으면 적요 전체를 그대로 구분값으로 써요.
        public static string Person(string memo)
        {
            string m = (memo ?? "").Trim();
            if (m.Length == 0) return "";
            var parts = m.Split('/').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0 || !PayWord.IsMatch(parts[0])) return m;
            return parts.FirstOrDefault(p => !PayWord.IsMatch(p)) ?? "";
        }

        static decimal ParseNumber(string s, int row, string what)
        {
            if (s.Length == 0) return 0m;
            decimal d;
            if (decimal.TryParse(s.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            throw new InvalidDataException(row + "행의 " + what + "(" + s + ")을 숫자로 읽을 수 없습니다.");
        }
    }

    // ───────────────────────── 변환 ─────────────────────────
    class TraceLine
    {
        public DateTime Date;
        public string Customer;
        public Product Product;
        public long Qty;
        public bool NeedsRealInfo;
        public CustomerInfo Info;
    }

    class CashLine
    {
        public DateTime Date;
        public string Customer;
        public string Person;    // 적요의 주문자
        public string Who { get { return Customer + (string.IsNullOrEmpty(Person) ? "" : " " + Person); } }
        public decimal Total;
        public decimal Supply;
        public decimal Vat;
    }

    class ConversionResult
    {
        public string TraceFolder;
        public string CashFolder;
        public string CashFile;
        public readonly List<string> TraceFiles = new List<string>();
        public readonly List<string> UsedSources = new List<string>();
        public readonly List<string> Lines = new List<string>();      // 요약
        public readonly List<string> Warnings = new List<string>();   // 확인 필요
        public int CashCount;
        public decimal CashTotal;
        public bool NothingToDo { get { return TraceFiles.Count == 0 && CashFile == null; } }
    }

    class Converter
    {
        readonly Settings settings;
        readonly List<Product> products;
        readonly CustomerStore customers;
        readonly Func<string, long, CustomerInfo> askCustomer;

        static readonly Regex Bundle = new Regex(@"(\d+)\s*EA\s*$", RegexOptions.IgnoreCase);
        static readonly Regex AllSalesTitle = new Regex(@"^\s*회사명\s*:[^/]*/\s*\d{4}/\d{1,2}/\d{1,2}\s*~");

        public Converter(Settings settings, List<Product> products, CustomerStore customers, Func<string, long, CustomerInfo> askCustomer)
        {
            this.settings = settings;
            this.products = products;
            this.customers = customers;
            this.askCustomer = askCustomer;
        }

        static string Norm(string s) { return Regex.Replace(s ?? "", @"\s+", "").ToUpperInvariant(); }

        Product Match(string item)
        {
            string n = Norm(item);
            return products.Where(p => p.Enabled && p.Keyword.Trim().Length > 0 && n.Contains(Norm(p.Keyword)))
                           .OrderByDescending(p => Norm(p.Keyword).Length).FirstOrDefault();
        }

        public static long BundleSize(string item)
        {
            var m = Bundle.Match((item ?? "").Trim());
            if (!m.Success) return 1;
            long n = long.Parse(m.Groups[1].Value);
            return n <= 0 ? 1 : n;
        }

        public ConversionResult Run(IList<string> files, DateTime now)
        {
            var result = new ConversionResult();
            var cashFiles = new List<SalesFile>();
            var productFiles = new List<SalesFile>();

            foreach (var path in files)
            {
                string name = Path.GetFileName(path);
                SalesFile f;
                try { f = Ecount.Parse(path); }
                catch (Exception ex) { result.Warnings.Add(name + ": 읽지 못함 - " + ex.Message); continue; }

                // 품목 조건 없이 받은 전체 판매현황("회사명 : ... / 2026/12/18 ~ ...")도 현금영수증으로 만들어요 (사용자 결정 2026-12-22)
                bool allSales = AllSalesTitle.IsMatch(f.Title);
                if (allSales || (settings.CashKeyword.Trim().Length > 0 && f.Title.Contains(settings.CashKeyword.Trim())))
                {
                    if (!f.HasTotal) { result.Warnings.Add(name + ": 현금영수증 파일인데 '합계' 열이 없습니다."); continue; }
                    cashFiles.Add(f);
                }
                else productFiles.Add(f);
            }

            // ── 제품 → 식약처 추적이력
            var traceByProduct = new Dictionary<Product, List<TraceLine>>();
            var productOrder = new List<Product>();
            foreach (var f in productFiles)
            {
                string name = Path.GetFileName(f.Path);
                var unknown = f.Rows.Where(r => Match(r.Item) == null).Select(r => r.Item).Distinct().ToList();
                if (unknown.Count > 0)
                {
                    result.Warnings.Add(name + ": [제품 관리]에 없는 품목이 있어 변환하지 않았습니다 → " + string.Join(", ", unknown));
                    continue;
                }
                var lines = new List<TraceLine>();
                bool bad = false;
                foreach (var r in f.Rows)
                {
                    if (r.Qty != decimal.Truncate(r.Qty))
                    {
                        result.Warnings.Add(name + " " + r.SourceRow + "행: 수량(" + r.Qty + ")이 정수가 아니어서 파일을 변환하지 않았습니다.");
                        bad = true; break;
                    }
                    long qty = (long)r.Qty * BundleSize(r.Item);
                    if (qty == 0) continue;
                    var t = new TraceLine();
                    t.Date = r.Date; t.Customer = r.Customer; t.Product = Match(r.Item); t.Qty = qty;
                    lines.Add(t);
                }
                if (bad) continue;
                foreach (var t in lines)
                {
                    if (!traceByProduct.ContainsKey(t.Product)) { traceByProduct[t.Product] = new List<TraceLine>(); productOrder.Add(t.Product); }
                    traceByProduct[t.Product].Add(t);
                }
                result.UsedSources.Add(f.Path);
            }

            // 기준 수량 이상(같은 날·같은 거래처·같은 제품 합계)이면 실제 사업자번호/주소
            foreach (var p in productOrder)
            {
                var groups = traceByProduct[p].GroupBy(t => t.Date.ToString("yyyyMMdd") + "|" + t.Customer);
                foreach (var g in groups)
                {
                    long sum = g.Sum(t => t.Qty);
                    if (Math.Abs(sum) < settings.Threshold) continue;
                    var info = customers.Find(g.First().Customer);
                    if (info == null || CustomerStore.Validate(info) != null)
                    {
                        if (askCustomer == null)
                            throw new InvalidOperationException("'" + g.First().Customer + "' 거래처의 사업자등록번호/주소가 등록되어 있지 않습니다.");
                        info = askCustomer(g.First().Customer, sum);
                        if (info == null) throw new OperationCanceledException("거래처 정보 입력을 취소해서 변환을 중단했습니다. 원본 파일은 그대로 있습니다.");
                        customers.Upsert(info);
                        customers.Save();
                    }
                    foreach (var t in g) { t.NeedsRealInfo = true; t.Info = info; }
                }
            }

            // ── 현금영수증
            var cashLines = new List<CashLine>();
            var cashIndex = new Dictionary<string, CashLine>();
            // 같은 날·같은 거래처·같은 주문자(적요)끼리만 합쳐요. 적립금·쿠폰 할인도 그 주문자 금액에서 빠져요.
            // 같은 판매 행(날짜·전표·거래처·품목·수량·합계·적요)은 다른 파일이나 지난 변환에 있었으면 빼요
            var doneRows = CashRowLog.Load();
            var newRowKeys = new List<string>();
            int skippedRows = 0;
            foreach (var f in cashFiles)
            {
                var nth = new Dictionary<string, int>();
                var fileKeys = new List<string>();
                var rows = new List<SaleRow>();
                foreach (var r in f.Rows)
                {
                    if (r.Total == 0) { rows.Add(r); continue; }
                    string baseKey = string.Join("|", r.Date.ToString("yyyyMMdd"), r.SlipNo, r.Customer, r.Item, r.Qty.ToString(CultureInfo.InvariantCulture), r.Total.ToString(CultureInfo.InvariantCulture), r.Memo);
                    int n; nth.TryGetValue(baseKey, out n); nth[baseKey] = ++n;
                    string rowKey = baseKey + "#" + n;
                    if (doneRows.Contains(rowKey)) { skippedRows++; continue; }
                    fileKeys.Add(rowKey);
                    rows.Add(r);
                }
                foreach (var k in fileKeys) doneRows.Add(k);
                newRowKeys.AddRange(fileKeys);
                foreach (var r in rows)
                {
                    string person = Ecount.Person(r.Memo);
                    if (person.Length == 0)
                    {
                        if (r.Total == 0) continue; // 적립금 상계 행 (금액·이름 없음)
                        if (r.Total < 0)
                        {
                            // 이름 없는 할인은 그날 그 거래처의 주문자가 한 명일 때만 그 사람에게서 빼요
                            var names = f.Rows.Where(x => x.Date == r.Date && x.Customer == r.Customer && x.Total > 0).Select(x => Ecount.Person(x.Memo)).Distinct().ToList();
                            if (names.Count == 1) person = names[0];
                        }
                    }
                    string key = r.Date.ToString("yyyyMMdd") + "|" + r.Customer + "|" + person;
                    CashLine c;
                    if (!cashIndex.TryGetValue(key, out c))
                    {
                        c = new CashLine(); c.Date = r.Date; c.Customer = r.Customer; c.Person = person;
                        cashIndex[key] = c; cashLines.Add(c);
                    }
                    c.Total += r.Total;
                }
                result.UsedSources.Add(f.Path);
            }
            var issueLines = new List<CashLine>();
            foreach (var c in cashLines)
            {
                if (c.Total != decimal.Truncate(c.Total))
                {
                    result.Warnings.Add(string.Format("현금영수증 {0:M/d} {1}: 합계({2})가 원 단위가 아니어서 제외했습니다.", c.Date, c.Who, c.Total));
                    continue;
                }
                if (c.Total <= 0)
                {
                    result.Warnings.Add(string.Format("현금영수증 {0:M/d} {1}: 합계가 {2:N0}원(0원 이하)이라 발급 목록에서 제외했습니다.", c.Date, c.Who, c.Total));
                    continue;
                }
                c.Vat = decimal.Floor(c.Total / 11m);
                c.Supply = c.Total - c.Vat;
                issueLines.Add(c);
            }
            if (issueLines.Count > 1000) throw new InvalidDataException("현금영수증은 한 번에 1,000건까지만 올릴 수 있습니다. (" + issueLines.Count + "건)");

            // ── 저장
            string stamp = now.ToString("yyyyMMdd_HHmmss");
            string yearRoot = Path.Combine(settings.OutputRoot, now.Year + " 추적파일 & 현금영수증");

            if (productOrder.Count > 0)
            {
                if (!File.Exists(AppPaths.TraceTemplate)) throw new FileNotFoundException("식약처 추적이력 양식 파일이 없습니다.", AppPaths.TraceTemplate);
                result.TraceFolder = Path.Combine(yearRoot, "★굿밸런스 추적파일", now.ToString("yy.MM"), "식약처_변환완료_" + stamp);
                Directory.CreateDirectory(result.TraceFolder);
                foreach (var p in productOrder)
                {
                    var lines = traceByProduct[p];
                    string outPath = Path.Combine(result.TraceFolder, p.FilePrefix + "_추적이력_" + stamp + ".xlsx");
                    WriteTrace(outPath, lines);
                    result.TraceFiles.Add(outPath);
                    int real = lines.Count(l => l.NeedsRealInfo);
                    result.Lines.Add(string.Format("식약처 {0}: {1}건, 출고 {2:N0}개{3}", p.FilePrefix, lines.Count, lines.Sum(l => l.Qty),
                        real > 0 ? " (실제 사업자번호 " + real + "건: " + string.Join(", ", lines.Where(l => l.NeedsRealInfo).Select(l => l.Customer).Distinct()) + ")" : ""));
                }
            }

            if (issueLines.Count > 0)
            {
                if (!File.Exists(AppPaths.CashTemplate)) throw new FileNotFoundException("홈택스 현금영수증 양식 파일이 없습니다.", AppPaths.CashTemplate);
                result.CashFolder = Path.Combine(yearRoot, "★현금영수증", now.Month + "월", "홈택스_현금영수증_변환완료_" + stamp);
                Directory.CreateDirectory(result.CashFolder);
                result.CashFile = Path.Combine(result.CashFolder, "현금영수증_일괄발급_" + stamp + ".xlsx");
                WriteCash(result.CashFile, issueLines);
                result.CashCount = issueLines.Count;
                result.CashTotal = issueLines.Sum(c => c.Total);
                result.Lines.Add(string.Format("현금영수증: {0}건, 합계 {1:N0}원", result.CashCount, result.CashTotal));
            }
            else if (cashFiles.Count > 0)
            {
                result.Lines.Add("현금영수증: 발급할 건이 없습니다.");
            }
            if (skippedRows > 0)
                result.Lines.Add("현금영수증: 다른 파일이나 지난 변환에서 이미 만든 판매 줄 " + skippedRows + "개는 두 번 넣지 않았어요.");
            if (newRowKeys.Count > 0) CashRowLog.Add(newRowKeys);
            return result;
        }

        void WriteTrace(string outPath, List<TraceLine> lines)
        {
            File.Copy(AppPaths.TraceTemplate, outPath, true);
            File.SetAttributes(outPath, FileAttributes.Normal);
            using (var fs = new FileStream(outPath, FileMode.Open, FileAccess.ReadWrite))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Update))
            {
                string sheetPath = Xlsx.ResolveSheet(z, null);
                var doc = Xlsx.LoadXml(z, sheetPath);
                var ed = new SheetEditor(doc, 2);
                int r = 2;
                var epoch = new DateTime(1899, 12, 30);
                foreach (var l in lines)
                {
                    ed.SetNumber(r, 1, (decimal)(l.Date - epoch).TotalDays);             // B 출고일자
                    ed.SetText(r, 2, l.Product.TraceNo.Trim());                           // C 추적관리번호
                    ed.SetText(r, 3, l.Product.ReportName.Trim());                        // D 제품명
                    ed.SetText(r, 4, l.Customer);                                         // E 출고지명
                    if (l.NeedsRealInfo)
                    {
                        ed.SetText(r, 5, CustomerStore.FormatBizNo(l.Info.BizNo));        // F 사업자번호
                        ed.SetText(r, 6, l.Info.Address);                                 // G 주소
                    }
                    else
                    {
                        ed.SetText(r, 5, settings.DefaultBizNo);
                        ed.Clear(r, 6);
                    }
                    ed.SetNumber(r, 7, l.Qty);                                            // H 출고수량
                    r++;
                }
                Xlsx.SaveXml(z, sheetPath, doc);
            }
        }

        void WriteCash(string outPath, List<CashLine> lines)
        {
            File.Copy(AppPaths.CashTemplate, outPath, true);
            File.SetAttributes(outPath, FileAttributes.Normal);
            using (var fs = new FileStream(outPath, FileMode.Open, FileAccess.ReadWrite))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Update))
            {
                string sheetPath = Xlsx.ResolveSheet(z, "엑셀업로드양식");
                var doc = Xlsx.LoadXml(z, sheetPath);
                var ed = new SheetEditor(doc, 7);
                int r = 7;
                foreach (var c in lines)
                {
                    ed.SetText(r, 0, "0");                                   // 용도구분 (소득공제)
                    ed.SetText(r, 1, settings.CashIssueNo);                  // 발급수단번호 (자진발급)
                    ed.SetNumber(r, 2, c.Total);
                    ed.SetNumber(r, 3, c.Supply);
                    ed.SetNumber(r, 4, c.Vat);
                    ed.SetText(r, 5, c.Date.Month + "/" + c.Date.Day + "매출");
                    r++;
                }
                Xlsx.SaveXml(z, sheetPath, doc);
            }
        }
    }
}
