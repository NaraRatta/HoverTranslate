// 마우스 번역기: 커서 아래 글자를 Windows 내장 OCR로 읽어 번역해 보여준다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(Point p, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);

    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);

    // 지금 커서 자리를 한 번 누른다. 좌우 버튼을 바꿔 쓰는 설정도 따른다.
    public static void Click(bool right)
    {
        if (SystemInformation.MouseButtonsSwapped) right = !right;
        mouse_event(right ? 0x8u : 0x2u, 0, 0, 0, IntPtr.Zero);
        mouse_event(right ? 0x10u : 0x4u, 0, 0, 0, IntPtr.Zero);
    }

    static readonly string[] BarClasses = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    public static bool OnTaskbar(Point p)
    {
        var sb = new StringBuilder(64);
        GetClassName(GetAncestor(WindowFromPoint(p), 2), sb, 64);
        return BarClasses.Contains(sb.ToString());
    }

    // 이 화면 아래쪽에 실제로 보이는 작업 표시줄의 위치. 없으면 빈 사각형.
    public static Rectangle TaskbarOn(Rectangle screen)
    {
        foreach (var cls in BarClasses)
            for (var h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, cls, null))
            {
                RECT w;
                if (!GetWindowRect(h, out w)) continue;
                var r = Rectangle.FromLTRB(w.L, w.T, w.R, w.B);
                if (screen.Contains(r) && r.Bottom == screen.Bottom && r.Width == screen.Width && r.Height > 8
                    && OnTaskbar(new Point(r.Left + 4, r.Top + r.Height / 2))) return r;
            }
        return Rectangle.Empty;
    }

    public static float ScaleAt(Point p)
    {
        uint x, y;
        try { if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out x, out y) == 0) return x / 96f; }
        catch (Exception) { }
        return 1f;
    }
}

// ---------- 설정 ----------
class Settings
{
    public string Target = "ko";
    public bool CtrlOnly = false;
    public string Mode = "bar";      // bar: 화면 아래, bubble: 마우스 옆, pinned: 상시 창
    public string ModelDir = "";     // 비어 있으면 아직 처음 설치 전
    public int BarDelay = 8;         // 화면 아래 방식에서 기다리는 시간(0.1초 단위)
    public Rectangle Pinned;         // 상시 창 자리
    public bool KeepHistory = true;
    public bool Suggest = true;      // 읽는 글의 분야를 알아보고 번역보조 묶음을 추천할지
    public Dictionary<string, Hotkey> Keys = new Dictionary<string, Hotkey> { { "compose", new Hotkey { Mods = Hotkey.RightCtrl, Key = 0xBF } }, { "second", new Hotkey { Key = 0x13 } } };   // 없는 것은 단축키 없음
    public Dictionary<string, Color> Colors = new Dictionary<string, Color>();   // 섞인 글의 번역본에서 언어별 색(바꾼 것만)
    static readonly int[] Palette = { 0x8AB4F8, 0xF48FB1, 0xFDD663, 0xFCAD70, 0x81C995, 0xC58AF9, 0x78D9EC, 0xFF8A80, 0xAED581, 0x9FA8DA };
    public Color ColorOf(string lang) { Color c; if (Colors.TryGetValue(lang, out c)) return c; int i = Array.FindIndex(Languages.All, l => l.Code == lang); return Color.FromArgb(255, Color.FromArgb(Palette[Math.Max(0, i) % Palette.Length])); }
    public bool InCapture = true;   // 번역 창을 녹화·화면 공유에 보일지
    public bool AsAdmin;         // [시작]을 누르면 관리자 권한으로 켤지
    public DateTime UpdateAt;   // 새 버전을 마지막으로 확인한 때
    public string ComposeFrom = "ko", ComposeTo = "en";   // 입력 번역 창의 두 언어
    public HashSet<string> Skip = new HashSet<string>();   // 번역하지 않을 앱의 실행 파일 이름
    public Dictionary<string, bool> On = new Dictionary<string, bool>();
    public Dictionary<string, string> Models = new Dictionary<string, string>();

    public static string DefaultDir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine"); } }
    public static string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");

    public string Read = "auto";     // auto: 자동으로 알아보기, 아니면 이 언어만 읽는다
    public HashSet<string> NotAuto = new HashSet<string>();   // 켜 두었지만 자동일 때는 알아보지 않을 언어
    public string ReadMode { get { return Read != Target && IsOn(Read) ? Read : "auto"; } }
    public bool IsOn(string lang) { bool v; return On.TryGetValue(lang, out v) && v; }
    public bool Reads(string lang) { return lang != Target && IsOn(lang) && (ReadMode == "auto" ? !NotAuto.Contains(lang) : ReadMode == lang); }   // 번역할 언어 자신은 읽지 않는다
    public string Model(string lang) { string m; return Models.TryGetValue(lang, out m) ? m : "hy"; }

    // 아직 정하지 않은 언어는 글자 인식이 깔려 있을 때만 켠다.
    public void FillDefaults()
    {
        foreach (var l in Languages.All) if (!On.ContainsKey(l.Code)) On[l.Code] = l.InWindows || (l.Installed && (l.Code == "en" || l.Code == "ja" || l.Code == "zh-CN"));
    }

    public Settings Copy()
    {
        var c = (Settings)MemberwiseClone();
        c.On = new Dictionary<string, bool>(On); c.Models = new Dictionary<string, string>(Models); c.NotAuto = new HashSet<string>(NotAuto); c.Skip = new HashSet<string>(Skip); c.Keys = new Dictionary<string, Hotkey>(Keys); c.Colors = new Dictionary<string, Color>(Colors);
        return c;
    }

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            foreach (var line in File.ReadAllLines(FilePath))
            {
                var kv = line.Split(new[] { '=' }, 2);
                if (kv.Length != 2) continue;
                if (kv[0] == "target") s.Target = kv[1];
                if (kv[0] == "read") s.Read = kv[1];
                if (kv[0].StartsWith("key.") && Hotkeys.Actions.Contains(kv[0].Substring(4))) s.Keys[kv[0].Substring(4)] = Hotkey.Parse(kv[1]);
                if (kv[0] == "compose") { var c = kv[1].Split(','); if (c.Length == 2 && c[0] != c[1] && c.All(x => Languages.All.Any(l => l.Code == x))) { s.ComposeFrom = c[0]; s.ComposeTo = c[1]; } }
                long at; if (kv[0] == "updateAt" && long.TryParse(kv[1], out at) && at > 0 && at < DateTime.MaxValue.Ticks) s.UpdateAt = new DateTime(at);
                int rgb;
                if (kv[0].StartsWith("color.") && kv[1].Length == 7 && int.TryParse(kv[1].Substring(1), System.Globalization.NumberStyles.HexNumber, null, out rgb)) s.Colors[kv[0].Substring(6)] = Color.FromArgb(255, Color.FromArgb(rgb));
                if (kv[0] == "suggest") s.Suggest = kv[1] != "0";
                if (kv[0] == "history") s.KeepHistory = kv[1] != "0";
                if (kv[0] == "skip") s.Skip = new HashSet<string>(kv[1].Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
                if (kv[0] == "mode") s.Mode = kv[1] == "bubble" || kv[1] == "pinned" ? kv[1] : "bar";
                if (kv[0] == "inCapture") s.InCapture = kv[1] == "1";
                if (kv[0] == "asAdmin") s.AsAdmin = kv[1] == "1";
                if (kv[0] == "ctrlOnly") s.CtrlOnly = kv[1] == "1";
                int d;
                if (kv[0] == "barDelay" && int.TryParse(kv[1].Replace(".", ""), out d) && d >= 1 && d <= 99) s.BarDelay = d;
                if (kv[0] == "modelDir") s.ModelDir = kv[1];
                if (kv[0] == "pinned")
                {
                    var n = kv[1].Split(','); int x, y, w, h;
                    if (n.Length == 4 && int.TryParse(n[0], out x) && int.TryParse(n[1], out y) && int.TryParse(n[2], out w) && int.TryParse(n[3], out h)) s.Pinned = new Rectangle(x, y, w, h);
                }
                if (kv[0].StartsWith("lang."))
                {
                    var v = kv[1].Split(','); string code = kv[0].Substring(5);
                    s.On[code] = v[0] == "1";
                    if (v.Length > 2 && v[2] == "0") s.NotAuto.Add(code);
                    if (v.Length > 1) s.Models[code] = v[1] == "gemma" ? "gemma" : "hy";
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return s;
    }

    public void Save()
    {
        var lines = new List<string> { "target=" + Target, "ctrlOnly=" + (CtrlOnly ? "1" : "0"), "mode=" + Mode, "read=" + Read, "modelDir=" + ModelDir, "barDelay=" + BarDelay / 10 + "." + BarDelay % 10 };
        lines.AddRange(Hotkeys.Actions.Select(a => { Hotkey k; Keys.TryGetValue(a, out k); return "key." + a + "=" + k; })); lines.Add("compose=" + ComposeFrom + "," + ComposeTo);
        lines.AddRange(Colors.Select(c => "color." + c.Key + "=#" + (c.Value.ToArgb() & 0xFFFFFF).ToString("X6")));
        lines.Add("updateAt=" + UpdateAt.Ticks); lines.Add("inCapture=" + (InCapture ? "1" : "0")); lines.Add("asAdmin=" + (AsAdmin ? "1" : "0"));
        lines.Add("suggest=" + (Suggest ? "1" : "0")); lines.Add("history=" + (KeepHistory ? "1" : "0")); lines.Add("skip=" + string.Join("|", Skip));
        if (!Pinned.IsEmpty) lines.Add("pinned=" + Pinned.X + "," + Pinned.Y + "," + Pinned.Width + "," + Pinned.Height);
        lines.AddRange(On.Select(o => "lang." + o.Key + "=" + (o.Value ? "1" : "0") + "," + Model(o.Key) + "," + (NotAuto.Contains(o.Key) ? "0" : "1")));
        try { File.WriteAllLines(FilePath, lines); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

// ---------- 문자 인식 ----------
class Word { public string Text; public RectangleF R; }

class TextLine
{
    public List<Word> Words = new List<Word>();
    public RectangleF R;
    public float MidY { get { return R.Top + R.Height / 2; } }
    public void Add(Word w) { R = Words.Count == 0 ? w.R : RectangleF.Union(R, w.R); Words.Add(w); }
    public List<PaddleBox> Boxes;   // PP-OCR로 찾은 줄. 읽고 나면 Raw가 채워진다
    public string Raw;
    public string Text { get { return Raw ?? Script.Join(Words.Select(w => w.Text)); } }
}

class Hit { public string Solo, SoloLang;   // 한국어 글에 낀 외국어 낱말: 커서 아래의 것과 그 언어
    public List<Word> Near = new List<Word>(); public Word At; public float CursorX;   // 커서가 놓인 줄의 낱말들(화면 좌표)
    public string Word; public string Text; public string Lang, Engine, Line = ""; public Rectangle Bounds; public bool Cut; }

static class Script
{
    public static bool Hangul(char c) { return (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0x3131 && c <= 0x318E); }
    public static bool Kana(char c) { return c >= 0x3041 && c <= 0x30FF; }
    public static bool Han(char c) { return c >= 0x4E00 && c <= 0x9FFF; }
    public static bool NoSpace(char c) { return Kana(c) || Han(c) || (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF00 && c <= 0xFFEF); }

    public static double Ratio(string s, Func<char, bool> f)
    {
        int letters = s.Count(char.IsLetter);
        return letters == 0 ? 0 : (double)s.Count(f) / letters;
    }

    // 한자뿐인 글에 낀 닮은꼴 가나(ロ→口 등)를 한자로 바로잡는다.
    const string KanaLike = "ロニハカエタトチ囗", HanLike = "口二八力工夕卜千口";
    public static string FixHan(string s)
    {
        if (!s.Any(c => Han(c) && c != '囗') || s.Any(c => char.IsLetter(c) && !Han(c) && c != 'ー' && KanaLike.IndexOf(c) < 0)) return s;
        return new string(s.Select(c => { int i = KanaLike.IndexOf(c); return i < 0 ? c : HanLike[i]; }).ToArray());
    }

    // 일본어/중국어 글자 사이에는 공백을 넣지 않는다.
    public static string Join(IEnumerable<string> parts)
    {
        var sb = new StringBuilder();
        foreach (var p in parts)
        {
            if (string.IsNullOrEmpty(p)) continue;
            if (sb.Length > 0 && !(NoSpace(sb[sb.Length - 1]) && NoSpace(p[0]))) sb.Append(' ');
            sb.Append(p);
        }
        return sb.ToString();
    }

    public static string JoinLines(IEnumerable<TextLine> lines)
    {
        string acc = "";
        foreach (var l in lines)
        {
            string t = l.Text;
            if (acc.Length > 1 && acc.EndsWith("-") && char.IsLetter(acc[acc.Length - 2]) && t.Length > 0 && char.IsLower(t[0]))
                acc = acc.Substring(0, acc.Length - 1) + t;   // 줄 끝에서 잘린 단어
            else
                acc = Join(new[] { acc, t });
        }
        return acc;
    }
}

class Reader
{
    Dictionary<string, OcrEngine> engines = new Dictionary<string, OcrEngine>();   // 언어 이름(Lang.Code)별
    Func<string, bool> on = c => false;
    string target = "ko";
    bool paddle;      // PP-OCR을 쓸 수 있으면 그쪽이 기본이고, Windows는 한국어처럼 못 읽는 글자만 맡는다
    public bool Paddle { get { return paddle; } }
    public bool Known { get; private set; }   // PP-OCR이 커서 아래에서 글을 읽었는지

    // 켜 둔 언어의 엔진을 준비한다. 한중일은 꺼 두었더라도 깔려 있으면 읽어서, 다른 언어로 잘못 읽지 않게 한다.
    public void Configure(Settings cfg)
    {
        on = cfg.Reads; target = cfg.Target;
        paddle = PaddleOcr.Start();
        var next = new Dictionary<string, OcrEngine>();
        foreach (var l in OcrEngine.AvailableRecognizerLanguages)
        {
            var lang = Languages.OfTag(l.LanguageTag);
            if (lang == null || next.ContainsKey(lang.Code) || (paddle && PaddleOcr.Knows(lang.Code)) || !(cfg.Reads(lang.Code) || lang.Code == cfg.Target || (cfg.ReadMode == "auto" && IsCjk(lang.Code)))) continue;
            OcrEngine e;
            if (!engines.TryGetValue(lang.Code, out e)) e = OcrEngine.TryCreateFromLanguage(l);
            if (e != null) next[lang.Code] = e;
        }
        engines = next;
    }

    static bool IsCjk(string tag) { return tag.StartsWith("ko") || tag.StartsWith("ja") || tag.StartsWith("zh"); }

    // 커서 주변 화면 영역. 커서가 올라간 창 밖의 글자는 섞이지 않게 잘라낸다.
    public static Rectangle RegionAt(Point p, float scale, int height = 420)
    {
        int w = (int)(1300 * scale), h = (int)(height * scale);
        var r = Rectangle.Intersect(new Rectangle(p.X - w / 2, p.Y - h / 2, w, h), Screen.FromPoint(p).Bounds);
        Native.RECT wr;
        var hwnd = Native.GetAncestor(Native.WindowFromPoint(p), 2);
        if (hwnd != IntPtr.Zero && Native.GetWindowRect(hwnd, out wr))
        {
            var c = Rectangle.Intersect(r, Rectangle.FromLTRB(wr.L, wr.T, wr.R, wr.B));
            if (c.Contains(p)) r = c;
        }
        return r;
    }

    public static Bitmap Capture(Rectangle r)
    {
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
        try { using (var g = Graphics.FromImage(bmp)) { g.CopyFromScreen(r.Location, Point.Empty, r.Size); foreach (var o in Overlay.Over(r)) g.FillRectangle(Brushes.Black, o); } }
        catch { bmp.Dispose(); throw; }
        return bmp;
    }

    public async Task<Hit> ReadAsync(Bitmap shot, Rectangle region, Point cursor, string[] only = null)
    {
        if (shot.Width < 8 || shot.Height < 8) return null;
        // 작은 화면 글씨는 확대해야 인식률이 올라간다.
        float zoom = Math.Min(2f, (float)OcrEngine.MaxImageDimension / Math.Max(shot.Width, shot.Height));
        using (var sb = ToSoftwareBitmap(shot, zoom))
        {
            var local = new PointF(cursor.X - region.X, cursor.Y - region.Y);
            var hits = new Dictionary<string, Hit>();
            foreach (var tag in engines.Keys.Where(t => only == null || only.Contains(t)).ToList())
            {
                var hit = await Run(tag, sb, zoom, local, region);
                if (hit != null) hits[tag] = hit;
            }
            var h = Pick(hits);
            if (h != null && h.Lang != "ko") h.Lang = Glossary.LangOf(h.Text, h.Lang, target, on);
            return h;
        }
    }

    // 넓은 영역(wide)은 PP-OCR로, 커서 주변(near)은 Windows로 동시에 읽고 합친다.
    public async Task<Hit> ReadPaddleAsync(Bitmap near, Rectangle nearAt, Bitmap wide, Rectangle wideAt, Point cursor)
    {
        float zoom = Math.Min(2f, (float)OcrEngine.MaxImageDimension / Math.Max(near.Width, near.Height));
        // 작은 창에서는 near와 wide가 같은 그림이다. 그림은 동시에 쓸 수 없으므로 Windows용 사본을 먼저 만들고 나서 둘을 함께 돌린다.
        using (var sb = engines.Count > 0 ? ToSoftwareBitmap(near, zoom) : null)
        {
            var mine = Task.Run(() => LocatePaddle(wide, new PointF(cursor.X - wideAt.X, cursor.Y - wideAt.Y), wideAt));
            var theirs = RunAll(sb, zoom, new PointF(cursor.X - nearAt.X, cursor.Y - nearAt.Y), nearAt);
            await Task.WhenAll(mine, theirs);   // 한쪽이 실패해도 둘 다 끝난 뒤에 그림을 치운다
            var pp = mine.Result;
            Known = pp != null && pp.Line.Count(char.IsLetter) >= 2;
            return Choose(pp, theirs.Result);
        }
    }

    async Task<Dictionary<string, Hit>> RunAll(SoftwareBitmap sb, float zoom, PointF local, Rectangle at)
    {
        var found = new Dictionary<string, Hit>();
        if (sb == null) return found;
        foreach (var tag in engines.Keys.ToList())
        {
            var hit = await Run(tag, sb, zoom, local, at);
            if (hit != null) found[tag] = hit;
        }
        return found;
    }

    static bool Korean(string w) { return w.Any(Script.Hangul) && !w.Any(c => char.IsLetter(c) && !Script.Hangul(c)); }

    // 한국어 글에서 커서 아래의 외국어 낱말을 찾는다.
    // 한자와 가나는 Windows의 한국어 인식이 엉뚱하게 읽으므로, 한글 낱말 사이의 그 자리에서 PP-OCR이 읽은 글자를 쓴다.
    void FindSolo(Hit h, Hit pp)
    {
        if (h.At == null || !h.Word.Any(char.IsLetter) || Korean(h.Word) || Mixed.InLink(h.Text, h.Word)) return;
        string run = null;
        if (pp != null && pp.At != null)
        {
            var ko = h.Near.Concat(new[] { h.At }).OrderBy(w => w.R.Left).ToList();
            int a = ko.IndexOf(h.At), b = a;
            while (a > 0 && !Korean(ko[a - 1].Text)) a--;
            while (b < ko.Count - 1 && !Korean(ko[b + 1].Text)) b++;
            // "설정을"의 '을'처럼 붙은 한글은 폭만큼 뺀다.
            string first = ko[a].Text, last = ko[b].Text;
            float left = ko[a].R.Left + ko[a].R.Width * first.TakeWhile(Script.Hangul).Count() / first.Length;
            float right = ko[b].R.Right - ko[b].R.Width * last.Reverse().TakeWhile(Script.Hangul).Count() / last.Length;
            var there = pp.Near.Concat(new[] { pp.At }).OrderBy(w => w.R.Left).Where(w => { float x = w.R.Left + w.R.Width / 2; return x >= left && x <= right; }).ToList();
            var at = there.OrderBy(w => Math.Abs(w.R.Left + w.R.Width / 2 - h.CursorX)).FirstOrDefault();
            if (at != null && Asian(at.Text))
            {
                int i = there.IndexOf(at), j = i;
                while (i > 0 && Asian(there[i - 1].Text)) i--;
                while (j < there.Count - 1 && Asian(there[j + 1].Text)) j++;
                run = string.Concat(there.Skip(i).Take(j - i + 1).Select(w => w.Text));
            }
        }
        if (run == null)
        {
            run = new string(h.Word.Where(c => !Script.Hangul(c)).ToArray()).Trim(" .,:;!?\"'()[]".ToCharArray());
            if (run.Count(char.IsLetter) < 2 || (run.Any(Script.Han) && (pp != null || !run.All(Script.Han)))) return;
        }
        h.Solo = run; h.SoloLang = Glossary.LangOf(run, Languages.Detect(run, on), target, on);
    }
    static bool Asian(string w) { return w.Length > 0 && (Script.Han(w[0]) || Script.Kana(w[0]) || w[0] == '々'); }

    // PP-OCR이 읽은 것과 Windows가 읽은 것 중에서 고르고 언어를 정한다.
    Hit Choose(Hit pp, Dictionary<string, Hit> others)
    {
        int seen = pp == null ? 0 : pp.Line.Count(char.IsLetter);
        // 한자 하나를 한글로 잘못 읽는 일이 있어, 두 글자 넘게 이어지거나 글의 절반이 한글일 때만 본다.
        // 온전한 한글 낱말이 둘 넘게 있으면 한국어가 섞인 글이다.
        // PP-OCR은 한글을 빼놓고 읽는다. 줄에서 그만큼 글자가 비면 진짜 한국어이고, 비지 않으면 Windows가 다른 글을 한글로 잘못 읽은 것이다.
        Hit h;
        if (others.TryGetValue("ko", out h))
        {
            int hangul = h.Line.Count(Script.Hangul);
            if ((Mixed.HasHangul(h.Line) || (hangul > 0 && hangul * 2 >= h.Line.Count(char.IsLetter))) && (Mixed.HangulWords(h.Line) >= 2 || seen <= h.Line.Count(char.IsLetter) - hangul * 0.6))
            {
                if (pp != null) { h.Text = Mixed.Correct(h.Text, pp.Text); h.Word = Mixed.Correct(h.Word, pp.Text); }
                FindSolo(h, pp);
                return h;
            }
        }
        foreach (var code in new[] { "ru", "el" })
            if (others.TryGetValue(code, out h) && on(code) && seen * 2 < h.Line.Count(char.IsLetter) && Languages.Detect(h.Text, on) == code) return h;
        if (pp == null) return null;
        string plain = Mixed.WithoutLinks(pp.Text);
        pp.Lang = Glossary.LangOf(pp.Text, Languages.Detect(plain.Any(char.IsLetter) ? plain : pp.Text, on), target, on);
        return pp.Lang == null ? null : pp;
    }

    // 커서 아래 문단의 줄만 골라 읽는다. 화면 전체를 읽는 것보다 훨씬 빠르다.
    static Hit LocatePaddle(Bitmap shot, PointF p, Rectangle region)
    {
        // 같은 높이에서 가까이 붙은 덩어리를 한 줄로 잇는다. 멀리 떨어졌으면 다른 단(열)로 본다.
        var lines = Rows(PaddleOcr.Find(shot));
        return Locate(lines, p, region, "pp", want =>
        {
            PaddleOcr.Read(shot, want.SelectMany(l => l.Boxes));
            foreach (var l in want.Where(l => l.Raw == null)) Fill(l);
        });
    }

    static List<TextLine> Rows(List<PaddleBox> boxes)
    {
        var lines = new List<TextLine>();
        foreach (var b in boxes.OrderBy(b => b.R.Left))
        {
            var tight = b.R; tight.Inflate(0, -b.R.Height * 0.08f);
            var row = lines.FirstOrDefault(l => Math.Abs(l.MidY - (b.R.Top + b.R.Height / 2)) < Math.Min(l.R.Height, tight.Height) * 0.5f
                && Math.Max(l.R.Height, tight.Height) < Math.Min(l.R.Height, tight.Height) * 1.7f
                && b.R.Left - l.R.Right < Math.Min(l.R.Height, tight.Height) * 1.5f);
            if (row == null) lines.Add(new TextLine { R = tight, Boxes = new List<PaddleBox> { b } });
            else { row.R = RectangleF.Union(row.R, tight); row.Boxes.Add(b); }
        }
        return lines;
    }

    // 끌어서 고른 곳의 글을 모두 읽어 문단별로 돌려준다.
    public async Task<List<Hit>> ReadAreaAsync(Bitmap shot, Rectangle at)
    {
        var win = new Dictionary<string, List<TextLine>>();
        float zoom = Math.Min(2f, (float)OcrEngine.MaxImageDimension / Math.Max(shot.Width, shot.Height));
        if (engines.Count > 0)
            using (var sb = ToSoftwareBitmap(shot, zoom))
                foreach (var tag in engines.Keys.ToList()) win[tag] = (await Lines(tag, sb, zoom)).OrderBy(l => l.R.Top).ToList();
        Func<List<TextLine>, string, Hit> make = (ls, tag) => { string t = Script.FixHan(Script.JoinLines(ls).Trim()); return new Hit { Text = t, Word = "", Line = t, Lang = tag, Engine = tag, Bounds = at }; };
        if (!paddle)
        {
            var one = Pick(win.Where(w => w.Value.Count > 0).ToDictionary(w => w.Key, w => make(w.Value, w.Key)));
            if (one != null && one.Lang != "ko") one.Lang = Glossary.LangOf(one.Text, one.Lang, target, on);
            return one == null ? new List<Hit>() : new List<Hit> { one };
        }
        var blocks = await Task.Run(() =>
        {
            var boxes = PaddleOcr.Find(shot); PaddleOcr.Read(shot, boxes);
            var lines = Rows(boxes); foreach (var l in lines) Fill(l);
            return Blocks(lines.Where(l => l.Words.Count > 0).ToList());
        });
        // 한국어처럼 PP-OCR이 못 읽는 글자가 섞였는지는 문단마다, 같은 자리에서 Windows가 읽은 줄과 견주어 본다.
        var found = new List<KeyValuePair<float, Hit>>();
        foreach (var b in blocks)
        {
            var r = b.Select(l => l.R).Aggregate(RectangleF.Union); var others = new Dictionary<string, Hit>();
            foreach (var w in win)
            {
                var here = w.Value.Where(l => l.MidY > r.Top && l.MidY < r.Bottom && Math.Min(l.R.Right, r.Right) - Math.Max(l.R.Left, r.Left) > Math.Min(l.R.Width, r.Width) * 0.3f).ToList();
                if (here.Count == 0) continue;
                others[w.Key] = make(here, w.Key); w.Value.RemoveAll(here.Contains);
            }
            var h = Choose(make(b, "pp"), others);
            if (h != null) found.Add(new KeyValuePair<float, Hit>(r.Top, h));
        }
        // PP-OCR이 아예 찾지 못한 줄
        foreach (var w in win)
            foreach (var b in Blocks(w.Value))
            {
                var h = Choose(null, new Dictionary<string, Hit> { { w.Key, make(b, w.Key) } });
                if (h == null) continue;
                int i = found.FindIndex(f => f.Key > b[0].R.Top);
                found.Insert(i < 0 ? found.Count : i, new KeyValuePair<float, Hit>(b[0].R.Top, h));
            }
        return found.Select(f => f.Value).ToList();
    }

    // 줄을 문단으로 묶고 읽는 차례로 늘어놓는다. 단이 나뉘어 있으면 왼쪽 단부터 읽는다.
    static List<List<TextLine>> Blocks(List<TextLine> lines)
    {
        lines.Sort((a, b) => a.R.Top.CompareTo(b.R.Top));
        var blocks = new List<List<TextLine>>();
        for (var left = lines.ToList(); left.Count > 0;)
        {
            var block = new List<TextLine> { left[0] };
            for (var c = left[0]; ;)
            {
                var n = left.FirstOrDefault(l => !block.Contains(l) && Continues(c, l));
                if (n == null) break;
                block.Add(n); c = n;
            }
            left.RemoveAll(block.Contains);
            while (block.Count > 0) { var part = Paragraph(block, block[0], null); blocks.Add(part); block = block.Skip(part.Count).ToList(); }
        }
        var columns = new List<RectangleF>(); var inside = new List<List<List<TextLine>>>();
        foreach (var b in blocks.OrderByDescending(b => b.Max(l => l.R.Right) - b.Min(l => l.R.Left)))
        {
            var r = b.Select(l => l.R).Aggregate(RectangleF.Union);
            int i = columns.FindIndex(c => Math.Min(c.Right, r.Right) - Math.Max(c.Left, r.Left) > r.Width * 0.3f);
            if (i < 0) { columns.Add(r); inside.Add(new List<List<TextLine>> { b }); } else inside[i].Add(b);
        }
        return Enumerable.Range(0, columns.Count).OrderBy(i => columns[i].Left).SelectMany(i => inside[i].OrderBy(b => b[0].R.Top)).ToList();
    }

    // 읽은 글자를 낱말로 나눈다. 한자와 가나는 한 글자씩, 나머지는 띄어쓰기로 나눈다.
    static void Fill(TextLine line)
    {
        var raw = new StringBuilder();
        foreach (var b in line.Boxes)
        {
            string t = b.Text; float unit = b.R.Width / Math.Max(1, b.X.Length);
            for (int i = 0; i < t.Length;)
            {
                if (t[i] == ' ') { i++; continue; }
                int j = i + 1;
                if (!Script.NoSpace(t[i])) while (j < t.Length && t[j] != ' ' && !Script.NoSpace(t[j])) j++;
                line.Words.Add(new Word { Text = t.Substring(i, j - i), R = RectangleF.FromLTRB(b.X[i] - unit / 2, line.R.Top, b.X[j - 1] + unit / 2, line.R.Bottom) });
                i = j;
            }
            string piece = t.Trim();
            if (piece.Length > 0) { string all = Script.Join(new[] { raw.ToString(), piece }); raw.Clear(); raw.Append(all); }
        }
        // 링크가 한자나 가나에 붙어 있으면 번역 모델이 뒤쪽 글까지 링크로 여기므로 띄운다.
        line.Raw = Mixed.SpaceLinks(raw.ToString());
    }

    // Windows OCR은 외따로 있는 한두 글자를 무시한다. 커서 아래 글자 덩어리를 옆으로 여러 번
    // 이어 붙여 긴 줄처럼 읽히고, 조각마다 나온 결과 중 절반 넘게 일치하는 것만 믿는다.
    public async Task<Hit> ReadIsolatedAsync(Bitmap shot, Rectangle region, Point cursor, float scale)
    {
        var box = InkBox(shot, new Point(cursor.X - region.X, cursor.Y - region.Y), scale);
        if (box.IsEmpty) return null;
        int gap = Math.Max(3, box.Height / 5), stride = box.Width + gap;
        int n = Math.Max(3, Math.Min(9, 10 * box.Height / box.Width + 1)), pad = box.Height;
        using (var strip = new Bitmap(stride * n + pad * 2, box.Height + pad * 2, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(shot.GetPixel(box.Left, box.Top));
                for (int i = 0; i < n; i++) g.DrawImage(shot, new Rectangle(pad + i * stride, pad, box.Width, box.Height), box, GraphicsUnit.Pixel);
            }
            float zoom = Math.Min(box.Height < 40 ? 2f : 1f, (float)OcrEngine.MaxImageDimension / strip.Width);
            using (var sb = ToSoftwareBitmap(strip, zoom))
            {
                var hits = new Dictionary<string, Hit>();
                foreach (var tag in engines.Keys.ToList())
                {
                    var parts = new List<string>[n];
                    for (int i = 0; i < n; i++) parts[i] = new List<string>();
                    var result = await AsTask(engines[tag].RecognizeAsync(sb));
                    foreach (var w in result.Lines.SelectMany(l => l.Words))
                    {
                        int k = (int)Math.Floor(((w.BoundingRect.X + w.BoundingRect.Width / 2) / zoom - pad + gap / 2f) / stride);
                        if (k >= 0 && k < n) parts[k].Add(w.Text);
                    }
                    var best = parts.Select(x => Script.FixHan(Script.Join(x))).Where(x => x.Length > 0).GroupBy(x => x).OrderByDescending(x => x.Count()).FirstOrDefault();
                    if (best == null || best.Count() * 2 <= n) continue;
                    var at = box; at.Offset(region.Location);
                    hits[tag] = new Hit { Word = best.Key, Text = best.Key, Lang = tag, Engine = tag, Bounds = at };
                }
                return Pick(hits);
            }
        }
    }

    // 커서 자리에서 시작해, 배경과 다른 색이 이어지는 한 줄짜리 글자 덩어리의 범위를 찾는다.
    static Rectangle InkBox(Bitmap shot, Point c, float scale)
    {
        int W = shot.Width, H = shot.Height;
        if (c.X < 0 || c.Y < 0 || c.X >= W || c.Y >= H) return Rectangle.Empty;
        var px = Pixels(shot);
        // 배경색: 커서 주변에서 가장 흔한 색
        int r0 = (int)(30 * scale);
        var area = Rectangle.Intersect(new Rectangle(c.X - r0, c.Y - r0, r0 * 2, r0 * 2), new Rectangle(0, 0, W, H));
        var count = new Dictionary<int, int>();
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
            {
                int v = BitConverter.ToInt32(px, (y * W + x) * 4) & 0xF8F8F8, k;
                count.TryGetValue(v, out k); count[v] = k + 1;
            }
        int bg = count.OrderByDescending(k => k.Value).First().Key;
        Func<int, int, bool> ink = (x, y) =>
        {
            int i = (y * W + x) * 4;
            return Math.Abs(px[i] - (bg & 255)) + Math.Abs(px[i + 1] - ((bg >> 8) & 255)) + Math.Abs(px[i + 2] - ((bg >> 16) & 255)) > 120;
        };

        int seed = (int)(7 * scale), l = Math.Max(0, c.X - seed), r = Math.Min(W - 1, c.X + seed), t = Math.Max(0, c.Y - seed), b = Math.Min(H - 1, c.Y + seed);
        int maxH = (int)(90 * scale), maxW = (int)(500 * scale);
        for (bool grew = true; grew;)
        {
            grew = false;
            int gx = Math.Max(4, (b - t) * 6 / 10), gy = Math.Max(2, (b - t) / 8);
            for (int d = 1; d <= gx; d++)
            {
                if (l - d >= 0 && AnyInk(ink, l - d, l - d, t, b)) { l -= d; grew = true; break; }
                if (r + d < W && AnyInk(ink, r + d, r + d, t, b)) { r += d; grew = true; break; }
            }
            for (int d = 1; d <= gy; d++)
            {
                if (t - d >= 0 && AnyInk(ink, l, r, t - d, t - d)) { t -= d; grew = true; break; }
                if (b + d < H && AnyInk(ink, l, r, b + d, b + d)) { b += d; grew = true; break; }
            }
            if (b - t > maxH || r - l > maxW) return Rectangle.Empty;   // 그림이나 넓은 무늬
        }
        while (l < r && !AnyInk(ink, l, l, t, b)) l++;
        while (r > l && !AnyInk(ink, r, r, t, b)) r--;
        while (t < b && !AnyInk(ink, l, r, t, t)) t++;
        while (b > t && !AnyInk(ink, l, r, b, b)) b--;
        if (b - t < 6 || r - l < 4) return Rectangle.Empty;
        return Rectangle.Intersect(Rectangle.FromLTRB(l - 1, t - 1, r + 2, b + 2), new Rectangle(0, 0, W, H));
    }

    static bool AnyInk(Func<int, int, bool> ink, int x0, int x1, int y0, int y1)
    {
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (ink(x, y)) return true;
        return false;
    }

    // 엔진마다 읽은 결과의 글자 종류를 보고 가장 그럴듯한 언어를 고른다.
    // 여러 엔진의 결과 중 글자에 맞는 것을 고른다. 꺼 둔 언어의 글이면 null.
    Hit Pick(Dictionary<string, Hit> hits)
    {
        Hit h;
        // 작은 영어 글은 한중일 인식기가 엉뚱한 가나나 한자로 읽곤 한다. 알파벳 인식기가 온전히 읽었으면 그쪽을 믿는다.
        var latin = hits.Where(x => Languages.Latin(x.Key) && on(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        Hit abc = null; int words = 0;
        if (latin.Count > 0)
        {
            string first = latin.ContainsKey("en") ? "en" : latin.Keys.First(), best = Languages.DetectLatin(latin[first].Text, c => on(c) && latin.ContainsKey(c));
            abc = latin[best ?? first]; words = Mixed.ReadableWords(abc.Text);
        }
        if (hits.TryGetValue("ko", out h) && Script.Ratio(Mixed.WithoutLinks(h.Text), Script.Hangul) >= 0.3) return Spell(h, hits);
        if (words == 0 && hits.TryGetValue("ja", out h) && Script.Ratio(Mixed.WithoutLinks(h.Text), Script.Kana) >= 0.2) return on("ja") ? h : null;
        foreach (var code in new[] { "zh-CN", "zh-TW", "ja" })
        {
            if (words > 0 || !hits.TryGetValue(code, out h) || Script.Ratio(Mixed.WithoutLinks(h.Text), Script.Han) < 0.5) continue;
            string lang = Languages.DetectHan(h.Text, on);
            if (lang == null) return null;
            if (hits.TryGetValue(lang, out h) && Script.Ratio(Mixed.WithoutLinks(h.Text), Script.Han) >= 0.5) return Vote(h, hits);
        }
        foreach (var code in new[] { "ru", "el" })
            if (hits.TryGetValue(code, out h) && on(code) && Languages.Detect(h.Text, on) == code) return h;

        if (abc == null) return null;
        // 한국어가 조금 섞인 글과 링크는 한국어 인식기가 더 정확히 읽는다. 영어 단어의 철자만 바로잡아 쓴다.
        h = abc;
        Hit k;
        if (hits.TryGetValue("ko", out k))
        {
            if (Mixed.ReallyHangul(k.Text, words)) return Spell(k, hits);
            if (Mixed.HasLink(h.Text) && Mixed.HasLink(k.Text)) { Spell(k, hits); k.Lang = h.Lang; return k; }
        }
        return h;
    }

    Hit Spell(Hit h, Dictionary<string, Hit> hits)
    {
        foreach (var x in hits.Where(x => Languages.Latin(x.Key) && on(x.Key))) { h.Text = Mixed.Correct(h.Text, x.Value.Text); h.Word = Mixed.Correct(h.Word, x.Value.Text); break; }
        return h;
    }

    // 한자는 엔진마다 다르게 틀린다. 글자 수가 같으면 자리마다 두 엔진 이상이 고른 글자를 쓴다.
    static Hit Vote(Hit main, Dictionary<string, Hit> hits)
    {
        var same = hits.Values.Where(h => h.Text.Length == main.Text.Length && Script.Ratio(h.Text, Script.Han) >= 0.5).ToList();
        if (same.Count < 3) return main;
        main.Text = new string(main.Text.Select((c, i) =>
        {
            var top = same.Select(h => h.Text[i]).GroupBy(x => x).OrderByDescending(g => g.Count()).First();
            return top.Count() >= 2 ? top.Key : c;
        }).ToArray());
        return main;
    }

    async Task<Hit> Run(string tag, SoftwareBitmap sb, float zoom, PointF local, Rectangle region) { return Locate(await Lines(tag, sb, zoom), local, region, tag); }

    async Task<List<TextLine>> Lines(string tag, SoftwareBitmap sb, float zoom)
    {
        var result = await AsTask(engines[tag].RecognizeAsync(sb));
        var lines = new List<TextLine>();
        foreach (var ol in result.Lines)
        {
            var cur = new TextLine();
            foreach (var ow in ol.Words)
            {
                var b = ow.BoundingRect;
                var w = new Word { Text = ow.Text, R = new RectangleF((float)b.X / zoom, (float)b.Y / zoom, (float)b.Width / zoom, (float)b.Height / zoom) };
                // 간격이 크게 벌어지면 다른 단(열)로 본다.
                if (cur.Words.Count > 0 && w.R.Left - cur.R.Right > 2f * Math.Max(cur.R.Height, w.R.Height)) { lines.Add(cur); cur = new TextLine(); }
                cur.Add(w);
            }
            if (cur.Words.Count > 0) lines.Add(cur);
        }
        return lines;
    }

    static Hit Locate(List<TextLine> lines, PointF p, Rectangle region, string tag, Action<List<TextLine>> read = null)
    {
        TextLine at = null;
        foreach (var l in lines)
        {
            var box = l.R;
            box.Inflate(l.R.Height * 0.6f, l.R.Height * 0.35f);
            if (box.Contains(p) && (at == null || Math.Abs(l.MidY - p.Y) < Math.Abs(at.MidY - p.Y))) at = l;
        }
        if (at == null) return null;
        if (read != null)
        {
            read(new List<TextLine> { at });
            if (at.Words.Count == 0) return null;
        }

        // 위아래로 이어지는 줄을 한 문단으로 묶는다.
        lines.Sort((a, b) => a.R.Top.CompareTo(b.R.Top));
        var block = new List<TextLine> { at };
        for (var c = at; ;)
        {
            var n = lines.FirstOrDefault(l => !block.Contains(l) && Continues(c, l));
            if (n == null) break;
            block.Add(n); c = n;
        }
        for (var c = at; ;)
        {
            var n = lines.LastOrDefault(l => !block.Contains(l) && Continues(l, c));
            if (n == null) break;
            block.Insert(0, n); c = n;
        }

        block = Paragraph(block, at, read);
        if (read != null) { read(block); block = block.Where(l => l.Words.Count > 0).ToList(); }

        var word = at.Words.OrderBy(w => p.X < w.R.Left ? w.R.Left - p.X : p.X > w.R.Right ? p.X - w.R.Right : 0).First();
        var bounds = block.Select(l => l.R).Aggregate(RectangleF.Union);
        // 문단이 읽은 영역의 위아래 끝에 닿았으면 잘렸을 수 있다.
        float edge = at.R.Height * 1.7f;
        bool cut = bounds.Top < edge || bounds.Bottom > region.Height - edge;
        bounds.Offset(region.X, region.Y);
        Func<Word, Word> onScreen = w => { var q = w.R; q.Offset(region.X, region.Y); return new Word { Text = w.Text, R = q }; };
        return new Hit
        {
            Near = at.Words.Where(w => w != word).Select(onScreen).ToList(), At = onScreen(word), CursorX = p.X + region.X,
            Word = word.Text.Trim(" .,:;!?\"'()[]{}<>“”‘’…·|/".ToCharArray()),
            Text = Script.FixHan(Script.JoinLines(block).Trim()),
            Lang = tag, Engine = tag, Cut = cut, Line = at.Text,
            Bounds = Rectangle.Round(bounds)
        };
    }

    // 줄 간격이 같은 여러 문단이 한 덩어리로 묶였으면, 가리킨 줄이 든 문단만 남긴다.
    // 앞줄이 문장부호로 끝나고, 다음 줄이 들여쓰기로 시작하거나 앞줄이 눈에 띄게 짧으면 문단이 바뀐 것으로 본다.
    static List<TextLine> Paragraph(List<TextLine> block, TextLine at, Action<List<TextLine>> read)
    {
        if (block.Count < 2) return block;
        float left = block.Min(l => l.R.Left), right = block.Max(l => l.R.Right);
        int here = block.IndexOf(at), from = 0, to = block.Count;
        for (int i = 1; i < block.Count; i++)
        {
            var up = block[i - 1]; var down = block[i];
            float indent = down.R.Left - left, h = down.R.Height;
            bool indented = indent > h * 1.2f && indent < h * 6 && right - down.R.Right < h * 3;
            bool shortEnd = up.R.Right < left + (right - left) * 0.75f;
            if (!indented && !shortEnd) continue;
            if (read != null) read(new List<TextLine> { up });
            string end = up.Text.TrimEnd(" \"'”’)）]］」』".ToCharArray());
            if (end.Length == 0 || ".!?。！？:：;；．".IndexOf(end[end.Length - 1]) < 0) continue;
            if (i <= here) from = i; else { to = i; break; }
        }
        return block.GetRange(from, to - from);
    }

    static bool Continues(TextLine up, TextLine down)
    {
        float hi = Math.Max(up.R.Height, down.R.Height), lo = Math.Min(up.R.Height, down.R.Height);
        float dy = down.MidY - up.MidY;
        if (dy < lo * 0.6f || dy > hi * 2.1f || hi > lo * 1.8f) return false;
        if (Math.Min(up.R.Right, down.R.Right) <= Math.Max(up.R.Left, down.R.Left)) return false;
        bool aligned = Math.Abs(up.R.Left - down.R.Left) < hi * 3
            || Math.Abs((up.R.Left + up.R.Right) - (down.R.Left + down.R.Right)) / 2 < hi * 2;
        // 문단이면 윗줄이 충분히 길다. 짧으면 메뉴나 목록일 가능성이 크다.
        return aligned && up.R.Width >= down.R.Width * 0.7f && up.R.Width > hi * 8;
    }

    static SoftwareBitmap ToSoftwareBitmap(Bitmap src, float zoom)
    {
        int w = Math.Max(1, (int)(src.Width * zoom)), h = Math.Max(1, (int)(src.Height * zoom));
        using (var big = new Bitmap(w, h, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(big))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, w, h));
            }
            using (var dw = new DataWriter())
            {
                dw.WriteBytes(Pixels(big));
                return SoftwareBitmap.CreateCopyFromBuffer(dw.DetachBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
            }
        }
    }

    static Task<T> AsTask<T>(IAsyncOperation<T> op)
    {
        var tcs = new TaskCompletionSource<T>();
        op.Completed = (o, status) =>
        {
            if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
            else if (status == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
            else tcs.TrySetCanceled();
        };
        return tcs.Task;
    }

    public static byte[] Pixels(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var buf = new byte[b.Width * 4 * b.Height];
            for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, buf, y * b.Width * 4, b.Width * 4);
            return buf;
        }
        finally { b.UnlockBits(d); }
    }
}

// ---------- 말풍선 ----------
class Popup : Form
{
    string head = "", sub = "", body = ""; List<Tint> tints = Tinted.None;
    Font headFont, bodyFont;
    float scale = 0;
    Rectangle headR, subR, bodyR;
    const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left;

    public Popup()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(32, 33, 36);
        DoubleBuffered = true;
        Opacity = 0.97;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // TOPMOST | TRANSPARENT(클릭 통과) | TOOLWINDOW | NOACTIVATE
            cp.ExStyle |= 0x8 | 0x20 | 0x80 | 0x08000000;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 말풍선 자신이 다시 인식되지 않도록 화면 캡처에서 뺀다.
        Overlay.Add(this);
    }

    public void ShowAt(Rectangle anchor, Point cursor, string head, string sub, string body, bool above = false, List<Tint> colors = null)
    {
        this.head = head; this.sub = sub; this.body = body; tints = colors ?? Tinted.None;
        float s = Native.ScaleAt(cursor);
        if (s != scale)
        {
            scale = s;
            if (headFont != null) { headFont.Dispose(); bodyFont.Dispose(); }
            headFont = new Font("Malgun Gothic", 14 * s, FontStyle.Bold, GraphicsUnit.Pixel);
            bodyFont = new Font("Malgun Gothic", 16 * s, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        int pad = (int)(12 * s), gap = (int)(6 * s), max = (int)(540 * s);
        int y = pad, w = 0;
        headR = subR = bodyR = Rectangle.Empty;
        if (head.Length > 0)
        {
            var hs = TextRenderer.MeasureText(head, headFont, new Size(max, 0), Flags);
            headR = new Rectangle(pad, y, hs.Width, hs.Height);
            int left = Math.Max((int)(120 * s), max - hs.Width - gap);
            var ss = TextRenderer.MeasureText(sub, headFont, new Size(left, 0), Flags);
            bool wrap = hs.Width + gap + ss.Width > max;
            subR = wrap ? new Rectangle(pad, y + hs.Height, ss.Width, ss.Height) : new Rectangle(pad + hs.Width + gap, y, ss.Width, ss.Height);
            y = Math.Max(headR.Bottom, subR.Bottom);
            w = Math.Max(headR.Right, subR.Right);
        }
        if (body.Length > 0)
        {
            if (head.Length > 0) y += gap;
            var bs = Tinted.Measure(body, bodyFont, max, Flags, tints);
            bodyR = new Rectangle(pad, y, bs.Width, bs.Height);
            y = bodyR.Bottom; w = Math.Max(w, bodyR.Right);
        }
        var size = new Size(w + pad, y + pad);

        // 원문을 가리지 않게 아래, 안 되면 위에 놓는다.
        var area = Screen.FromPoint(cursor).WorkingArea;
        int px = Math.Max(area.Left, Math.Min(anchor.Left, area.Right - size.Width));
        int py = anchor.Bottom + (int)(10 * s);
        if (above || py + size.Height > area.Bottom) py = anchor.Top - (int)(10 * s) - size.Height;
        if (py < area.Top) py = area.Bottom - size.Height;
        Bounds = new Rectangle(new Point(px, py), size);
        Invalidate();
        if (!Visible) Show();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var pen = new Pen(Color.FromArgb(95, 99, 104))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        if (head.Length > 0)
        {
            TextRenderer.DrawText(g, head, headFont, headR, Color.FromArgb(138, 180, 248), Flags);
            TextRenderer.DrawText(g, sub, headFont, subR, Color.FromArgb(189, 193, 198), Flags);
        }
        if (body.Length > 0) Tinted.Draw(g, body, bodyFont, bodyR, Color.White, Flags, tints);
    }
}

// ---------- 인식 영역 테두리 ----------
class FocusFrame : Form
{

    public FocusFrame()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(26, 115, 232);
        Opacity = 0.9;
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x8 | 0x20 | 0x80 | 0x08000000; return cp; }   // 말풍선과 같다: 클릭 통과
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Overlay.Add(this);
    }

    public int Line { get; private set; }   // 테두리 굵기
    public void ShowAround(Rectangle text, float scale)
    {
        int gap = (int)(4 * scale), line = Line = Math.Max(2, (int)(2 * scale));
        text.Inflate(gap + line, gap + line);
        if (Visible && Bounds == text) return;
        // 테두리만 남기고 가운데는 뚫는다.
        var ring = new Region(new Rectangle(Point.Empty, text.Size));
        ring.Exclude(new Rectangle(line, line, text.Width - line * 2, text.Height - line * 2));
        var old = Region;
        Bounds = text; Region = ring;
        if (old != null) old.Dispose();
        if (!Visible) Show();
    }
}

// ---------- 본체 ----------
class App : Form
{
    const int BubbleDwellMs = 350, RecheckMs = 700;
    Settings cfg;
    readonly Reader reader = new Reader();
    readonly MouseGuard guard = new MouseGuard();
    bool resting;   // 마우스가 숨겨지거나 고정되어 쉬는 중
    readonly Translator translator = new Translator();
    readonly Popup popup;
    readonly BarPanel panel;
    readonly FocusFrame frame;
    readonly PinnedForm pinned;
    readonly SuggestCard card = new SuggestCard(); LibraryItem offer;   // 묶음 추천 카드와, 띄울 때를 기다리는 추천
    SettingsForm settings;          // 열려 있는 동안에는 번역을 쉰다
    bool started, preview;
    DateTime? hideAt;               // 글자를 벗어난 뒤 이 시각까지 패널에 닿지 않으면 닫는다
    string barSource = "en", clickedWord;
    bool barMixed;                  // 패널의 원문이 한국어가 섞인 글이었는지
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 60 };
    readonly Point? fixedCursor;
    ToolStripMenuItem onItem, ctrlItem;

    bool holding; DateTime? holdUntil;   // 끌어서 고른 곳의 번역을 띄워 두는 중
    AreaPicker picker;
    Record edit; string firstSource = "", firstTarget = "";   // 번역 창에서 고치는 중인 기록
    int job; bool pending; CancellationTokenSource cancel;   // 진행 중인 번역
    bool enabled = true, busy;
    int seq;                        // 늦게 도착한 옛 결과를 버리기 위한 번호
    Point last; DateTime movedAt = DateTime.UtcNow, checkedAt;
    bool done;
    byte[] lastPixels;
    readonly MotionGuard motion = new MotionGuard(); bool video;   // 움직이는 화면 위
    Hit seen; int misses; DateTime readAt;   // 움직이는 화면에서 바로 앞에 읽은 글, 떠 있는 글을 잇달아 못 찾은 횟수, 다음에 읽을 때
    string shownText = "", shownWord = "", copyText = "";
    Rectangle anchor;

    public App(Settings cfg, Point? fixedCursor, bool direct, bool quiet, bool updated)
    {
        this.cfg = cfg;
        this.fixedCursor = fixedCursor;
        popup = new Popup();
        panel = new BarPanel();
        frame = new FocusFrame();
        panel.RowChosen += t => copyText = t;
        panel.Dismissed += () => Reset();
        panel.OtherAsked += () => { var ignored = Again(); };
        panel.TargetEdited += () => Edited(panel.SourceText, panel.TargetText);
        panel.SourceEdited += async t => await Retranslate(t);
        panel.WordClicked += async (w, r) => await ShowWord(w, r);
        pinned = new PinnedForm();
        pinned.Moved += r => { this.cfg.Pinned = r; if (settings != null) settings.PinnedMoved(r); this.cfg.Save(); };
        compose = new ComposeForm(async (t, from, to, stop) => (await translator.TranslateTextAsync(t, from, to, stop)).Text);
        compose.LanguagesChosen += (a, b) => { this.cfg.ComposeFrom = a; this.cfg.ComposeTo = b; this.cfg.Save(); };
        hotkeys.Pressed += OnHotkey;
        card.SettingsAsked += () => OpenSettings(1);
        BuildTray();
        Notice.Fallback = (t, m) => tray.ShowBalloonTip(8000, t, m, ToolTipIcon.Error);
        reader.Configure(cfg); translator.Configure(cfg);
        if (direct) Begin(quiet); else OpenSettings();
        if (updated && settings != null) settings.Front("업데이트했습니다. 시작을 누르면 번역이 켜집니다.");
        timer.Tick += async (s, e) => await Tick();
        timer.Start();
        // 켤 때 하루 한 번만 새 버전을 확인한다.
        if (DateTime.Now - cfg.UpdateAt > TimeSpan.FromDays(1) || cfg.UpdateAt > DateTime.Now) { cfg.UpdateAt = DateTime.Now; cfg.Save(); var ignored = Updater.Check(false, quiet, Quit); }
    }

    // 본체 창은 보이지 않는다.
    protected override void SetVisibleCore(bool value)
    {
        if (!IsHandleCreated)
        {
            CreateHandle();
        }
        base.SetVisibleCore(false);
    }

    readonly Hotkeys hotkeys = new Hotkeys();
    readonly ComposeForm compose;
    string KeyName(string action) { Hotkey k; return cfg.Keys.TryGetValue(action, out k) && k != null ? " (" + k.Name + ")" : ""; }

    // 설정 창이 떠 있는 동안에는 단축키를 쉬어, 단축키를 새로 정할 때 방해하지 않는다.
    void SyncKeys()
    {
        if (!started || settings != null) { hotkeys.Stop(); return; }
        var failed = hotkeys.Set(cfg.Keys);
        if (failed.Count > 0) Notice.ErrorOnce("쓸 수 없는 단축키가 있습니다", "다른 프로그램이 쓰고 있습니다: " + string.Join(", ", failed) + ". 설정의 [단축키]에서 바꿔 주세요.");
    }

    // 번역용 마우스가 나와 있으면 그 자리, 아니면 실제 마우스 자리
    readonly SecondMouse second = new SecondMouse();
    Point Mouse { get { return second.On ? second.Spot : Cursor.Position; } }

    void Second()
    {
        if (second.On) { second.Stop(); return; }
        if (!started || settings != null || picker != null || compose.Visible || opening) return;
        if (!enabled) { Notice.Show("번역이 꺼져 있습니다", "트레이의 '번' 아이콘을 두 번 눌러 켠 뒤에 번역용 마우스를 쓸 수 있습니다."); return; }
        if (!second.Start()) Notice.Show("번역용 마우스를 꺼내지 못했습니다", "앱을 다시 켜고 해 보세요.");
    }

    void OnHotkey(string action)
    {
        if (action == "second") { Second(); return; }
        if (action != "copy" && action != "again") second.Stop();
        if (action == "toggle") Toggle();
        else if (action == "area") PickArea();
        else if (action == "copy") CopyResult();
        else if (action == "again") { var ignored = Again(); }
        else { var ignored = OpenCompose(); }
    }

    // 번역을 보여주기로 정한 곳(화면 아래, 마우스 옆, 상시 창 자리)에 입력 번역 창을 띄운다.
    bool opening;
    async Task OpenCompose()
    {
        if (!started || settings != null || picker != null || opening) return;
        if (compose.Visible) { compose.CloseNow(); return; }
        opening = true;
        try
        {
            var where = await InputTarget.Now();
            Reset();
            var p = Cursor.Position; Native.RECT w;
            if (BarMode && where.Window != IntPtr.Zero && Native.GetWindowRect(where.Window, out w)) p = new Point((w.L + w.R) / 2, (w.T + w.B) / 2);
            if (PinnedMode && pinned.Visible) p = new Point(pinned.Left + pinned.Width / 2, pinned.Top + pinned.Height / 2);
            var area = Screen.FromPoint(p).WorkingArea; float s = Native.ScaleAt(p);
            var size = new Size(Math.Min((int)((BarMode ? 720 : 460) * s), area.Width), Math.Min((int)(220 * s), area.Height));
            var at = new Rectangle(area.Left + (area.Width - size.Width) / 2, area.Bottom - size.Height, size.Width, size.Height);
            if (PinnedMode && pinned.Visible) at = new Rectangle(pinned.Left, pinned.Top, Math.Max(size.Width, pinned.Width), Math.Max(size.Height, pinned.Height));
            else if (!BarMode) at.Location = new Point(p.X + (int)(12 * s), p.Y + (int)(18 * s));
            at.X = Math.Max(area.Left, Math.Min(at.X, area.Right - at.Width)); at.Y = Math.Max(area.Top, Math.Min(at.Y, area.Bottom - at.Height));
            compose.Open(where, cfg.ComposeFrom, cfg.ComposeTo, s, at);
        }
        finally { opening = false; }
    }

    void Begin(bool quiet = false)
    {
        if (!started && !quiet)
        {
            string key = KeyName("compose");
            string msg = "글자 위에 마우스를 올리고 잠깐 멈추세요." + (key.Length > 0 ? "\n입력 번역 창 열기" + key : "");
            tray.ShowBalloonTip(4000, "마우스 번역기", msg, ToolTipIcon.None);
        }
        started = true; preview = false; SyncKeys();
        if (!enabled) Toggle(); else Reset();
        SyncPinned();
    }

    void OpenSettings(int tab = 0)
    {
        if (settings != null) { settings.OpenTab(tab); settings.Activate(); return; }
        second.Stop(); Reset(); card.CloseNow();
        settings = new SettingsForm(cfg, MakeIcon(true), () => translator.StopAll());
        compose.CloseNow(); SyncKeys();
        settings.Saved += next =>
        {
            next.Pinned = cfg.Pinned; next.CtrlOnly = cfg.CtrlOnly; next.Target = cfg.Target; next.ComposeFrom = cfg.ComposeFrom; next.ComposeTo = cfg.ComposeTo; next.UpdateAt = cfg.UpdateAt;
            cfg = next; cfg.Save(); Overlay.Show(testShown || cfg.InCapture);
            reader.Configure(cfg); translator.Configure(cfg);
        };
        settings.UpdateAsked += () => { var ignored = Updater.Check(true, false, Quit); };
        settings.ModeChosen += mode => { preview = mode == "pinned"; SyncPinned(); };
        bool go = false;
        settings.Started += () => { go = true; settings.Close(); };
        settings.FormClosed += (s, e) =>
        {
            settings.Dispose(); settings = null; preview = false;
            if (go && cfg.AsAdmin && !Admin.Me)
            {
                if (Admin.Restart()) { Quit(); return; }
                Notice.Show("일반 권한으로 시작했습니다", "관리자 권한 게임이 앞에 있을 때는 단축키가 되지 않습니다.");
            }
            if (go) Begin();
            else if (!started) Quit();   // 처음 창을 그냥 닫으면 끝낸다
            else { translator.Configure(cfg); Reset(); SyncPinned(); SyncKeys(); }
        };
        preview = cfg.Mode == "pinned"; SyncPinned();
        settings.OpenTab(tab);
        settings.Show();
    }

    void SyncPinned()
    {
        if (preview || (started && settings == null && enabled && cfg.Mode == "pinned")) pinned.Open(cfg.Pinned); else pinned.Hide();
    }

    void Quit() { History.Flush(true); tray.Visible = false; Application.Exit(); }

    void Toggle()
    {
        second.Stop(); enabled = !enabled; card.CloseNow(); offer = null;
        onItem.Checked = enabled;
        tray.Text = enabled ? "마우스 번역기 (켜짐)" : "마우스 번역기 (꺼짐)";
        var old = tray.Icon; tray.Icon = MakeIcon(enabled); if (old != null) old.Dispose();
        Reset(); SyncPinned();
    }

    void CopyResult()
    {
        if (copyText.Length == 0) return;
        try { Clipboard.SetText(copyText); } catch (ExternalException) { }
    }

    // 결과가 더 필요 없는 번역은 엔진에서도 멈춰서, 다음 번역이 기다리지 않게 한다.
    void StopJob()
    {
        job++; pending = false;
        if (cancel != null) { cancel.Cancel(); cancel = null; }
    }

    void Reset()
    {
        StopJob(); holding = false; edit = null;
        seq++; done = false; lastPixels = null; shownText = ""; shownWord = "";
        movedAt = DateTime.UtcNow;
        HideOutput();
    }

    bool BarMode { get { return cfg.Mode == "bar"; } }
    bool PinnedMode { get { return cfg.Mode == "pinned"; } }
    bool Showing { get { return BarMode ? panel.Open : PinnedMode ? pinned.HasText : popup.Visible; } }

    void HideOutput()
    {
        hideAt = null; clickedWord = null;
        popup.Hide(); frame.Hide(); panel.CloseSmooth();
    }

    // 패널이 떠 있는 동안의 마우스 처리. true면 이번 차례의 글자 인식은 건너뛴다.
    bool TrackPanel(Point p, DateTime now)
    {
        if (!panel.Open) return false;
        if (panel.Editing || panel.Touches(p)) { panel.Expand(); hideAt = null; last = p; movedAt = now; return true; }
        var keep = anchor; keep.Inflate(6, 6);
        if (!panel.Expanded && keep.Contains(p)) { hideAt = null; return false; }
        if (panel.HasOther && keep.Contains(p)) { hideAt = null; last = p; movedAt = now; return true; }   // 단축키로 다른 모델을 불러 놓고 글 위에 있는 중

        // 빠르게 아래로 내리는 중이면 패널에 닿을 때까지 기다린다.
        bool diving = (!panel.Expanded || panel.HasOther) && p.Y - last.Y >= 12 * Native.ScaleAt(p);
        if (diving) hideAt = now.AddMilliseconds(600);
        else if (hideAt == null) hideAt = now.AddMilliseconds(pending ? 2000 : panel.Expanded ? 500 : 250);
        if (now > hideAt) Reset();
        last = p; movedAt = now;
        return true;
    }

    // 단어 뜻은 패널이 뜨자마자 하나씩 미리 구해서, 누르면 바로 보여준다. 다른 번역이 기다리면 양보한다.
    async Task Prefetch()
    {
        string context = panel.SourceText, target = cfg.Target, lang = barSource;
        try
        {
            foreach (var w in panel.Words.Where(x => !AlreadyTarget(new Hit { Text = x })).Take(80).ToList())
            {
                while (translator.Busy) await Task.Delay(30);
                if (!panel.Open || panel.SourceText != context) return;
                await translator.TranslateAsync(w, lang, target, context);
            }
        }
        catch (Exception) { }   // 미리 구하지 못해도 누를 때 다시 시도한다
    }

    // 패널에서 원문을 고치거나 새로 입력했을 때. 번역할 언어로 입력하면 반대로 원래 언어로 옮긴다.
    int editSeq;
    async Task Retranslate(string text)
    {
        int my = ++editSeq;
        if (text.Length == 0) { copyText = ""; panel.SetTranslation(new List<Segment>(), "auto"); return; }
        string part = barMixed ? Mixed.Longest(text) : null;
        bool reverse = part == null && AlreadyTarget(new Hit { Text = text });
        string target = !reverse ? cfg.Target : barSource == cfg.Target ? "en" : barSource;
        string lang = reverse ? cfg.Target : Languages.Detect(part ?? text, cfg.Reads) ?? barSource;
        panel.SetStatus("번역하는 중…");
        string error = null; Translation t = null;
        try { t = await translator.TranslateTextAsync(text, lang, target); if (!reverse) await translator.MarkAsync(t, target, CancellationToken.None); }
        catch (EngineException e) { error = e.Message; Warn(e); }
        catch (Exception) { error = "번역하지 못했습니다."; }
        if (my != editSeq || !panel.Open) return;
        if (error != null) { panel.SetStatus(error); return; }
        if (!reverse) { barSource = t.Source; panel.CanAsk = translator.Other(t.Source) != null; }
        copyText = t.Text;
        panel.SetTranslation(t.Segments, t.Source, reverse ? Tinted.None : Colors(t.Marks, t.Text, Script.Join(t.Segments.Select(x => x.Target))));
        Edited(text, t.Text);
        if (!reverse) { var ignored = Prefetch(); }
    }

    async Task ShowWord(string word, Rectangle at)
    {
        clickedWord = word;
        if (word == null) { popup.Hide(); return; }
        bool reverse = AlreadyTarget(new Hit { Text = word });
        string target = !reverse ? cfg.Target : barSource, text;
        var p = new Point(at.Left, at.Top);
        var job = translator.TranslateAsync(word, reverse ? cfg.Target : barSource, target, panel.SourceText);
        if (!job.IsCompleted) popup.ShowAt(at, p, word, "뜻을 찾는 중…", "", true);
        try { text = (await job).Text; }
        catch (EngineException e) { text = e.Message; Warn(e); }
        catch (Exception) { text = "뜻을 가져오지 못했습니다."; }
        if (clickedWord != word || !panel.Open) return;
        popup.ShowAt(at, p, word, text, "", true);
        Native.SetWindowPos(popup.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13);
    }

    // 떠 있는 번역을 다른 모델로 한 번 더 번역해 함께 보여준다.
    Action<string> shownAgain; string shownLang = "en"; bool asking;
    async Task Again()
    {
        if (asking || pending || !Showing || settings != null || (!BarMode && (shownAgain == null || shownText.Length == 0))) return;
        string text = BarMode ? panel.SourceText : shownText, lang = BarMode ? barSource : shownLang, target = cfg.Target;
        if (text.Length == 0 || (BarMode && panel.HasOther)) return;
        if (BarMode && !barMixed && AlreadyTarget(new Hit { Text = text })) { target = barSource == cfg.Target ? "en" : barSource; lang = cfg.Target; }   // 한국어로 고쳐 거꾸로 번역한 경우
        var m = translator.Other(lang == cfg.Target ? target : lang);
        if (m == null) { Notice.Show("다른 모델이 없습니다", "설정의 [내려받기·위치 변경]에서 다른 번역 모델을 받으면 쓸 수 있습니다."); return; }
        int my = job, mine = editSeq; asking = true;
        Func<bool> same = () => my == job && mine == editSeq && Showing && (!BarMode || panel.SourceText == text);
        Action<string, bool> show = (t, done) => { if (BarMode) panel.SetOther(m.Name, t, done); else shownAgain(m.Name + "\n" + t); };
        try
        {
            show("번역하는 중… (모델을 처음 켤 때는 조금 걸립니다)", false);
            string result; bool ok = true;
            try { result = (await translator.TranslateTextAsync(text, lang, target, CancellationToken.None, m)).Text; }
            catch (EngineException e) { result = e.Message; ok = false; }
            catch (Exception) { result = "번역하지 못했습니다. 잠시 후 다시 시도하세요."; ok = false; }
            if (same()) show(result, ok);
        }
        finally { asking = false; }
    }

    // 준비 중이라는 안내 말고 진짜 오류만 알린다.
    static void Warn(EngineException e) { if (!e.Starting) Notice.ErrorOnce("번역하지 못했습니다", e.Message); }

    // 자동 번역을 기록한다. 글자 인식이 한두 글자 다르게 읽은 같은 글은 하나로 친다.
    void Remember(string lang, string source, string target)
    {
        edit = null; firstSource = source; firstTarget = target;
        if (cfg.KeepHistory) History.Add(lang, source, target, Similar);
        if (cfg.Suggest) { var ignored = Study(lang, source); }
    }

    // 번역한 글의 분야를 알아보고, 추천할 묶음이 있으면 카드를 띄울 때를 기다린다.
    string readApp = "";
    async Task Study(string lang, string source)
    {
        string app = Apps.NameAt(Mouse);
        if (app == Path.GetFileName(Application.ExecutablePath).ToLowerInvariant()) app = readApp; else readApp = app;   // 번역 창 위에 있으면 바로 앞에 읽던 앱으로 본다
        await Suggest.Prepare();
        var found = await Suggest.Look(source, lang, app, cfg.Target);
        if (found != null) offer = found;
    }

    // 카드는 번역을 쉬거나 전체 화면일 때 띄우지 않고, 화면 아래 번역 창과 겹치지 않게 비킨다.
    void SyncCard()
    {
        var over = BarMode && panel.Open ? panel.Bounds : Rectangle.Empty;
        if (card.Visible) { card.Place(over); return; }
        if (offer == null || !cfg.Suggest || !started || !enabled || settings != null || picker != null || compose.Visible || second.On || Suggest.Quiet) return;
        var i = offer; offer = null;
        if (i.Mine != null && i.Mine.On) return;
        Suggest.Asked(i); card.Place(over); card.Offer(i);
    }

    // 보여줄 글(shown)에서의 자리와 색
    List<Tint> Colors(List<Mark> marks, string text, string shown) { return LangMarks.Move(marks, text, shown).Select(m => new Tint { At = m.At, Len = m.Len, Color = cfg.ColorOf(m.Lang) }).ToList(); }

    // 번역 창에서 고친 것은 창이 떠 있는 동안 한 기록으로 이어서 바꾼다.
    void Edited(string source, string target)
    {
        if (!cfg.KeepHistory || source.Length == 0 || target.Length == 0) return;
        if (edit == null) edit = new Record { Edited = true, Before = firstSource + "\n→ " + firstTarget };
        edit.Lang = barSource; edit.Source = source; edit.Target = target;
        History.Put(edit);
    }

    void PickArea()
    {
        if (!started || settings != null || picker != null) return;
        Reset();
        picker = new AreaPicker();
        picker.FormClosed += (s, e) => picker = null;
        picker.Picked += async r => await TranslateArea(r);
        picker.Show();
    }

    // 고르는 화면이 닫히면서 앞으로 나온 창에 가려지지 않게 맨 위로 올린다.
    void RaiseOutput()
    {
        foreach (var f in new Form[] { frame, popup, pinned }) if (f.Visible) Native.SetWindowPos(f.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13);
    }

    // 끌어서 고른 곳을 문단마다 번역해 이어 붙인다.
    async Task TranslateArea(Rectangle area)
    {
        Reset();
        holding = true; holdUntil = null; anchor = area; pending = true;
        int my = job; var stop = (cancel = new CancellationTokenSource()).Token;
        var p = Cursor.Position; string error = null;
        var parts = new List<Segment>(); var from = new List<string>(); var to = new List<Translation>(); string lang = null;
        frame.ShowAround(anchor, Native.ScaleAt(p));
        ShowWaiting(new Hit { Text = "", Lang = "en" }, p, false);
        try
        {
            List<Hit> hits;
            using (var shot = Reader.Capture(Rectangle.Intersect(area, SystemInformation.VirtualScreen))) hits = await reader.ReadAreaAsync(shot, area);
            if (my != job) return;
            hits = hits.Where(h => h.Text.Any(char.IsLetter) && Prepare(h)).ToList();
            if (hits.Count == 0) error = "이 영역에서 번역할 글을 찾지 못했습니다.";
            else
            {
                lang = hits.OrderByDescending(h => h.Text.Length).First().Lang;
                string all = Script.Join(hits.Select(h => h.Text));
                ShowWaiting(new Hit { Text = all, Lang = lang }, p, IsLong(all));
                foreach (var h in hits)
                {
                    var t = await translator.TranslateTextAsync(h.Text, h.Lang, cfg.Target, stop);
                    await translator.MarkAsync(t, cfg.Target, stop);
                    parts.AddRange(t.Segments); from.Add(h.Text); to.Add(t);
                }
            }
        }
        catch (EngineException e) { error = e.Message; Warn(e); }
        catch (OperationCanceledException) { error = "번역이 너무 오래 걸려 멈췄습니다."; }
        catch (Exception) { error = "번역하지 못했습니다. 잠시 후 다시 시도하세요."; }
        if (my != job) return;
        pending = false; cancel = null; holdUntil = null;
        if (error != null)
        {
            if (BarMode) panel.ShowFor(p, anchor, new List<Segment>(), "", error); else if (PinnedMode) pinned.ShowMessage(error); else popup.ShowAt(anchor, p, "", "", error);
            RaiseOutput();
            return;
        }
        string source = string.Join("\n", from), target = string.Join("\n", to.Select(t => t.Text));
        // 문단마다 언어가 다를 수 있다. 글이 가장 많은 언어를 주언어로 본다.
        string main = Enumerable.Range(0, to.Count).GroupBy(i => to[i].Main).OrderByDescending(g => g.Sum(i => LangMarks.Weight(from[i]))).First().Key;
        var marks = new List<Mark>(); int start = 0;
        foreach (var t in to)
        {
            int pos = 0;
            foreach (var m in t.Marks.Concat(new[] { new Mark { At = t.Text.Length } }))
            {
                if (t.Main != main && m.At > pos) marks.Add(new Mark { At = start + pos, Len = m.At - pos, Lang = t.Main });
                if (m.Len > 0 && m.Lang != main) marks.Add(new Mark { At = start + m.At, Len = m.Len, Lang = m.Lang });
                pos = m.At + m.Len;
            }
            start += t.Text.Length + 1;
        }
        copyText = target; barSource = lang; barMixed = cfg.Target == "ko" && Mixed.HasHangul(source);
        Remember(lang, source, target);
        if (BarMode) { panel.CanAsk = translator.Other(lang) != null; panel.ShowFor(p, anchor, parts, lang, null, Colors(marks, target, Script.Join(parts.Select(x => x.Target)))); var ignored = Prefetch(); }
        else if (PinnedMode) pinned.ShowText(source, "", "", target, Colors(marks, target, target));
        else popup.ShowAt(anchor, p, "", "", target, false, Colors(marks, target, target));
        RaiseOutput();
    }

    // 끌어서 번역한 결과는 고른 곳이나 번역 창에서 벗어나고 3초가 지나야 닫는다. 그동안 다른 글은 읽지 않는다.
    void Hold(Point p, DateTime now)
    {
        var keep = anchor; keep.Inflate(6, 6);
        bool onPanel = BarMode && panel.Open && (panel.Editing || panel.Touches(p));
        if (onPanel) panel.Expand();
        last = p; movedAt = now;
        if (pending || onPanel || keep.Contains(p) || (popup.Visible && popup.Bounds.Contains(p)) || (PinnedMode && pinned.Bounds.Contains(p))) { holdUntil = null; return; }
        if (holdUntil == null) holdUntil = now.AddSeconds(3);
        if (now > holdUntil) Reset();
    }

    // 관리자 권한 창이 앞에 있으면 단축키가 눌려도 알 수 없다. 까닭을 한 번만 알려준다.
    DateTime lookedAt; int adminFor; bool told;
    void WarnAdmin()
    {
        if (told || Admin.Me || !started || settings != null || (DateTime.UtcNow - lookedAt).TotalSeconds < 2 || cfg.Keys.Values.All(k => k == null)) return;
        lookedAt = DateTime.UtcNow;
        string name = Admin.Owner(Native.GetForegroundWindow());
        adminFor = name == null ? 0 : adminFor + 1;
        if (adminFor < 4) return;
        told = true;
        Notice.Show("이 앱에서는 단축키가 되지 않습니다", name + "이(가) 관리자 권한으로 실행 중입니다. 설정을 열어 " + (cfg.AsAdmin ? "" : "'관리자 권한 게임에서도 쓰기'를 켜고 ") + "[시작]을 누르면 쓸 수 있습니다.");
    }

    async Task Tick()
    {
        History.Flush(false);
        hotkeys.Check(); WarnAdmin(); SyncCard();
        if (picker != null || compose.Visible || opening) return;
        if (holding && settings == null) { Hold(Mouse, DateTime.UtcNow); return; }
        if (!enabled || !started || settings != null) return;
        if (card.Visible && card.Bounds.Contains(Cursor.Position) && !second.On)
        {
            // 추천 카드를 누르는 중에는 카드의 글을 번역하지 않는다.
            if (!PinnedMode && (Showing || pending)) { seq++; LeaveText(); }
            last = Cursor.Position; movedAt = DateTime.UtcNow; done = false; lastPixels = null; return;
        }
        if (cfg.CtrlOnly && fixedCursor == null && !second.On && (Native.GetAsyncKeyState(0x11) & 0x8000) == 0 && !(BarMode && panel.Open && panel.Expanded))
        {
            if (Showing || done) Reset();
            return;
        }
        var now = DateTime.UtcNow;
        // 번역용 마우스는 사용자가 일부러 꺼낸 것이라, Ctrl을 누르지 않아도, 번역하지 않을 앱에서도 읽는다.
        bool pulled = second.On; var p = fixedCursor ?? Mouse;
        // 번역 창에서 글을 고칠 때는 Windows가 커서를 잠깐 숨기기도 하므로 예외로 둔다.
        bool editing = BarMode && panel.Open && panel.Expanded;
        if (fixedCursor == null && !pulled && !editing && (guard.Locked(p, now) || (cfg.Skip.Count > 0 && !(BarMode && panel.Open) && cfg.Skip.Contains(Apps.NameAt(p)))))
        {
            if (!resting) { resting = true; seq++; LeaveText(); }
            last = p; movedAt = now; done = false; lastPixels = null;
            return;
        }
        resting = false;
        if (BarMode && TrackPanel(p, now)) return;
        if (PinnedMode && pinned.Bounds.Contains(p)) return;   // 상시 창을 만지는 중
        if (Math.Abs(p.X - last.X) > 3 || Math.Abs(p.Y - last.Y) > 3)
        {
            last = p; movedAt = now; done = false; lastPixels = null;
            var keep = anchor; keep.Inflate(6, 6);
            if (!keep.Contains(p)) { seq++; LeaveText(); }
            return;
        }
        try { motion.Watch(last, Native.ScaleAt(p), now, done); }
        catch (System.ComponentModel.Win32Exception) { return; }   // 잠금 화면 등 캡처할 수 없는 순간
        if (motion.Moving)
        {
            // 배경만 움직이고 글자는 그대로일 수 있다. 되풀이해 읽어서 같은 글이 이어질 때만 번역한다.
            if (!video) { video = true; seen = null; misses = 1; readAt = now; }
            done = false; lastPixels = null;
            if (busy || asking || now < readAt || (now - movedAt).TotalMilliseconds < (BarMode ? cfg.BarDelay * 100 : BubbleDwellMs)) return;
            busy = true;
            try { await Process(p, true); }
            catch (System.ComponentModel.Win32Exception) { }
            finally { busy = false; }
            // 글이 없는 영상에서는 드물게 읽어 PC를 덜 쓴다.
            readAt = DateTime.UtcNow.AddMilliseconds(Showing || pending ? RecheckMs : seen != null ? 250 : 900);
            return;
        }
        video = false;
        if (busy || asking || (!done && !motion.Ready)) return;
        if (done ? (now - checkedAt).TotalMilliseconds < RecheckMs : (now - movedAt).TotalMilliseconds < (BarMode ? cfg.BarDelay * 100 : BubbleDwellMs)) return;

        busy = true;
        try { await Process(p); }
        catch (System.ComponentModel.Win32Exception) { }   // 잠금 화면 등 캡처할 수 없는 순간
        finally { busy = false; }
    }

    // 글자를 벗어났을 때. 상시 창은 기다리던 번역을 끝까지 받아 보여준다.
    void LeaveText()
    {
        if (!PinnedMode) StopJob();
        if (!pending) shownText = "";
        HideOutput();
    }

    // 움직이는 화면에서 두 번 읽은 글이 같은 자리의 같은 글인지. 배경 때문에 한두 글자 다르게 읽힌 것은 봐준다.
    static bool Steady(string text, Rectangle at, Hit h)
    {
        int slack = Math.Max(4, Math.Min(at.Height, h.Bounds.Height) / 3);
        if (Math.Abs(at.Top - h.Bounds.Top) > slack || Math.Min(Math.Abs(at.Left - h.Bounds.Left), Math.Abs(at.Right - h.Bounds.Right)) > slack) return false;
        string a = new string(text.Where(char.IsLetterOrDigit).ToArray()), b = new string(h.Text.Where(char.IsLetterOrDigit).ToArray());
        if (a.Length == 0 || Math.Abs(a.Length - b.Length) * 8 > a.Length) return false;
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int corner = row[0]; row[0] = i;
            for (int j = 1; j <= b.Length; j++) { int up = row[j]; row[j] = Math.Min(Math.Min(up, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)); corner = up; }
        }
        return row[b.Length] * 8 <= a.Length;
    }

    // 움직이는 화면에서 읽은 글을 앞에 읽은 것과 견준다. 새로 번역할 글이면 true.
    bool Settle(Hit hit, bool usable)
    {
        bool up = Showing || pending;
        if (up && usable && shownText.Length > 0 && Steady(shownText, anchor, hit)) { misses = 0; seen = hit; return false; }
        bool twice = usable && seen != null && Steady(seen.Text, seen.Bounds, hit);
        seen = usable ? hit : null;
        if (twice) { misses = 0; return true; }
        // 떠 있던 글이 다른 글로 바뀌었으면 바로, 한 번 못 읽었을 뿐이면 한 번 더 보고 닫는다.
        if (up && (usable || ++misses >= 2)) LeaveText();
        return false;
    }

    async Task Process(Point p, bool moving = false)
    {
        done = true; checkedAt = DateTime.UtcNow;
        int my = seq;
        var region = Reader.RegionAt(p, Native.ScaleAt(p));
        if (region.Width < 8 || region.Height < 8 || (BarMode && Native.OnTaskbar(p))) return;
        Hit hit; byte[] px;
        using (var shot = Reader.Capture(region))
        {
            // 스크롤 등으로 화면이 바뀐 경우에만 다시 읽는다.
            px = Reader.Pixels(shot);
            if (lastPixels != null && Overlay.Same(px, lastPixels, region)) return;
            lastPixels = px;
            var tall = Reader.RegionAt(p, Native.ScaleAt(p), 1500);
            if (reader.Paddle)
                using (var wide = tall.Height > region.Height ? Reader.Capture(tall) : null)
                    hit = await reader.ReadPaddleAsync(shot, region, wide ?? shot, wide == null ? region : tall, p);
            else hit = await reader.ReadAsync(shot, region, p);
            // 긴 문단이 잘렸으면 위아래로 더 넓게 다시 읽는다. 이미 고른 인식기만 써서 시간을 아낀다.
            if (!reader.Paddle && hit != null && hit.Cut && my == seq && tall.Height > region.Height)
            {
                // 다시 읽는 데도 시간이 걸리니, 새로 띄우는 경우에는 기다리는 중이라고 먼저 알린다.
                var first = new Hit { Word = hit.Word, Text = hit.Text, Lang = hit.Lang, Engine = hit.Engine, Bounds = hit.Bounds };
                if (!Showing && !pending && IsLong(first.Text) && Prepare(first)) { anchor = first.Bounds; ShowWaiting(first, p, true); }
                using (var more = Reader.Capture(tall))
                    hit = await reader.ReadAsync(more, tall, p, new[] { hit.Engine, "en" }) ?? hit;
            }
            if (hit == null && my == seq && !(reader.Paddle && reader.Known))
            {
                hit = await reader.ReadIsolatedAsync(shot, region, p, Native.ScaleAt(p));
            }
        }
        if (my != seq) return;
        // 읽는 사이에 글자가 있던 화면이 바뀌었으면 틀린 글이니 버리고, 멈춘 뒤에 다시 읽는다.
        var spot = hit == null ? Rectangle.Empty : Rectangle.Intersect(hit.Bounds, region);
        if (!moving && spot.Width >= 8 && spot.Height >= 8)
            using (var fresh = Reader.Capture(spot))
                if (MotionGuard.Changed(px, region.Width, new Point(spot.X - region.X, spot.Y - region.Y), Reader.Pixels(fresh), spot.Width, spot.Size)) { motion.Mark(DateTime.UtcNow); done = false; lastPixels = null; return; }
        bool usable = hit != null && (hit.Text.Count(char.IsLetter) >= 2 || hit.Text.Any(Script.Han)) && !OnHangul(hit) && Prepare(hit);
        if (moving) { if (Settle(hit, usable)) { var job2 = Translate(hit, p, false); } return; }
        if (!usable) { LeaveText(); return; }
        // 우리 창이 캡처에 나오면 문단의 아래쪽이 그 창에 가려 짧게 읽힐 수 있다.
        if (Overlay.Shown && Showing && Overlay.Over(region).Count > 0 && shownText.Contains(hit.Text) && Rectangle.Intersect(hit.Bounds, anchor).Height > 0) return;
        if (hit.Text == shownText && (pending || ((BarMode || hit.Word == shownWord) && Showing))) return;
        // 같은 글을 다시 읽어 한두 글자만 다르면, 하던 번역은 계속하고 떠 있는 결과는 새 결과가 나올 때까지 둔다.
        bool again = Similar(hit.Text, shownText) && Rectangle.Intersect(hit.Bounds, anchor).Height > 0;
        if (again && pending) return;
        var ignored = Translate(hit, p, again && Showing);   // 오래 걸려도 다른 글을 읽을 수 있게 기다리지 않는다
    }

    async Task Translate(Hit hit, Point p, bool quiet)
    {
        StopJob();
        int my = job; pending = true;
        var stop = (cancel = new CancellationTokenSource()).Token;
        shownText = hit.Text; shownWord = hit.Word; anchor = hit.Bounds;
        frame.ShowAround(anchor, Native.ScaleAt(p));   // 번역을 기다리는 동안에도 어디를 읽었는지 보인다
        string error = null;
        Translation full = null, word = null;
        try
        {
            bool single = hit.Text.Trim(" .,:;!?".ToCharArray()) == hit.Word;
            var ft = translator.TranslateTextAsync(hit.Text, hit.Lang, cfg.Target, stop);
            var wt = BarMode || single || hit.Word.Count(char.IsLetter) < 2 || AlreadyTarget(new Hit { Text = hit.Word }) || Mixed.InLink(hit.Text, hit.Word) ? null : translator.TranslateAsync(hit.Word, hit.Lang, cfg.Target, hit.Text, stop);
            var all = wt == null ? (Task)ft : Task.WhenAll(ft, wt);
            // 긴 글은 바로, 짧은 글은 0.5초 넘게 걸릴 때 기다리는 중이라고 알린다.
            bool longText = IsLong(hit.Text);
            if (!all.IsCompleted && !longText) await Task.WhenAny(all, Task.Delay(500));
            if (!all.IsCompleted && my == job && !quiet) ShowWaiting(hit, p, longText);
            await all;
            full = await ft;
            await translator.MarkAsync(full, cfg.Target, stop);
            word = wt == null ? null : await wt;
        }
        catch (EngineException e) { error = e.Message; Warn(e); if (e.Starting) lastPixels = null; }   // 준비되면 저절로 다시 번역한다
        catch (OperationCanceledException) { error = "번역이 너무 오래 걸려 멈췄습니다."; }
        catch (Exception) { error = "번역하지 못했습니다. 잠시 후 다시 시도하세요."; }
        if (my != job) return;
        pending = false; cancel = null;
        // 이미 번역할 언어로 쓰인 글은 결과가 그대로 돌아온다.
        bool same = error == null && (cfg.Target != "ko" || hit.Solo != null || Mixed.HasHangul(hit.Text)) && string.Equals(full.Text, hit.Text, StringComparison.OrdinalIgnoreCase);

        if (BarMode)
        {
            popup.Hide(); clickedWord = null;
            if (error != null) { shownText = ""; panel.ShowFor(p, anchor, new List<Segment>(), "", error); return; }
            if (same || full.Segments.Count == 0) { HideOutput(); return; }
            copyText = full.Text; barSource = full.Source; barMixed = cfg.Target == "ko" && Mixed.HasHangul(hit.Text);
            Remember(full.Source, hit.Text, full.Text);
            panel.ShowFor(p, anchor, full.Segments, full.Source, null, Colors(full.Marks, full.Text, Script.Join(full.Segments.Select(x => x.Target))));
            panel.CanAsk = translator.Other(full.Source) != null;
            var ignored = Prefetch();
            return;
        }
        if (error != null) { shownText = ""; if (PinnedMode) pinned.ShowMessage(error); else popup.ShowAt(anchor, p, "", "", error); return; }
        if (same || full.Text.Length == 0) { HideOutput(); return; }
        copyText = full.Text; Remember(full.Source, hit.Text, full.Text);
        string sub = word == null ? "" : word.Text;
        bool showHead = sub.Length > 0 && !string.Equals(sub, hit.Word, StringComparison.OrdinalIgnoreCase);
        string head = showHead ? hit.Word : ""; if (!showHead) sub = "";
        var tones = Colors(full.Marks, full.Text, full.Text);
        shownLang = full.Source;
        shownAgain = more =>
        {
            string body = full.Text + "\n\n" + more;
            if (PinnedMode) pinned.ShowText(hit.Text, head, sub, body, tones); else popup.ShowAt(anchor, p, head, sub, body, false, tones);
        };
        if (PinnedMode) pinned.ShowText(hit.Text, showHead ? hit.Word : "", showHead ? sub : "", full.Text, Colors(full.Marks, full.Text, full.Text));
        else popup.ShowAt(anchor, p, showHead ? hit.Word : "", showHead ? sub : "", full.Text, false, Colors(full.Marks, full.Text, full.Text));
    }

    // 두 글자씩 끊어 견주어 90% 넘게 겹치면 같은 글로 본다. 짧은 글은 한 글자 차이도 중요하므로 제외한다.
    static bool Similar(string a, string b)
    {
        if (Math.Min(a.Length, b.Length) < 40) return false;
        var count = new Dictionary<string, int>();
        for (int i = 1; i < a.Length; i++) { string k = a.Substring(i - 1, 2); int n; count.TryGetValue(k, out n); count[k] = n + 1; }
        int same = 0;
        for (int i = 1; i < b.Length; i++) { string k = b.Substring(i - 1, 2); int n; if (count.TryGetValue(k, out n) && n > 0) { count[k] = n - 1; same++; } }
        return same * 2 > (a.Length + b.Length - 2) * 0.9;
    }

    static bool IsLong(string text) { return text.Length >= (text.Any(Script.Han) ? 80 : 200); }

    void ShowWaiting(Hit hit, Point p, bool longText)
    {
        string text = longText ? "번역 중… (글이 길어 조금 걸릴 수 있습니다)" : "번역 중…";
        if (BarMode) { popup.Hide(); clickedWord = null; panel.ShowFor(p, anchor, new List<Segment> { new Segment { Source = hit.Text, Target = "" } }, hit.Lang, text); }
        else if (PinnedMode) pinned.ShowText(hit.Text, "", "", text);
        else popup.ShowAt(anchor, p, "", "", text);
    }

    // 한국어와 외국어가 섞인 글에서 커서가 한국어 낱말 위에 있는지. 그때는 띄우지 않는다. "Save를"처럼 붙은 낱말은 외국어로 친다.
    bool OnHangul(Hit h)
    {
        return cfg.Target == "ko" && Mixed.HasHangul(h.Text) && h.Word.Any(Script.Hangul) && !h.Word.Any(c => char.IsLetter(c) && !Script.Hangul(c));
    }

    // 번역할 것이 있는 글인지 본다. 한국어가 섞인 글은 외국어 토막의 언어를 찾아 둔다.
    bool Prepare(Hit h)
    {
        string rest = Mixed.WithoutLinks(h.Text);
        if (rest.Length != h.Text.Length && rest.Count(char.IsLetter) < 2) return false;   // 링크뿐인 글
        if (cfg.Target != "ko" || h.Lang != "ko") return !AlreadyTarget(h);
        string main = Mixed.Longest(h.Text), lang = main == null ? null : Languages.Detect(Mixed.WithoutLinks(main), cfg.Reads);
        // 외국어 낱말 하나만 끼어 있으면 문장 대신 그 낱말만 번역한다.
        if (h.SoloLang != null && (lang == null || lang == "ko" || h.Solo.Any(Script.NoSpace))) { h.Text = h.Word = h.Solo; h.Lang = h.SoloLang; return true; }
        if (lang == null || lang == "ko") return false;
        h.Lang = lang;
        return true;
    }

    // 이미 번역할 언어로 쓰인 글은 번역하지 않고 무시한다.
    bool AlreadyTarget(Hit h)
    {
        if (cfg.Target == "ko") return Script.Ratio(Mixed.WithoutLinks(h.Text), Script.Hangul) >= 0.3;
        if (cfg.Target == "ja") return Script.Ratio(Mixed.WithoutLinks(h.Text), Script.Kana) >= 0.2;
        return false;
    }

    void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("설정…", null, (s, e) => OpenSettings());
        menu.Items.Add("번역보조…", null, (s, e) => OpenSettings(1));
        menu.Items.Add("번역 기록…", null, (s, e) => OpenSettings(2));
        menu.Items.Add(new ToolStripSeparator());
        var area = menu.Items.Add("끌어서 번역", null, (s, e) => PickArea());
        onItem = new ToolStripMenuItem("번역 켜기") { Checked = true };
        onItem.Click += (s, e) => Toggle();
        menu.Items.Add(onItem);
        ctrlItem = new ToolStripMenuItem("Ctrl을 누르고 있을 때만") { Checked = cfg.CtrlOnly };
        ctrlItem.Click += (s, e) => { cfg.CtrlOnly = ctrlItem.Checked = !ctrlItem.Checked; cfg.Save(); Reset(); };
        menu.Items.Add(ctrlItem);
        // 켜 둔 언어가 달라질 수 있어 펼칠 때마다 새로 만든다.
        var read = new ToolStripMenuItem("읽을 언어");
        read.DropDownItems.Add("자동");
        read.DropDownOpening += (s, e) =>
        {
            read.DropDownItems.Clear();
            foreach (var code in new[] { "auto" }.Concat(Languages.All.Where(l => l.Code != cfg.Target && cfg.IsOn(l.Code)).Select(l => l.Code)))
            {
                string c = code;
                var item = new ToolStripMenuItem(c == "auto" ? "자동" : Languages.Get(c).Name + "만") { Checked = cfg.ReadMode == c };
                item.Click += (o, a) => { cfg.Read = c; cfg.Save(); reader.Configure(cfg); Reset(); if (settings != null) settings.Close(); };
                read.DropDownItems.Add(item);
            }
        };
        menu.Items.Add(read);
        menu.Items.Add(new ToolStripSeparator());

        var dst = new List<KeyValuePair<string, string>> {
            new KeyValuePair<string, string>("ko", "한국어"), new KeyValuePair<string, string>("en", "English"),
            new KeyValuePair<string, string>("ja", "日本語"), new KeyValuePair<string, string>("zh-CN", "中文(简体)") };
        menu.Items.Add(Choice("번역할 언어", dst, () => cfg.Target, v => { cfg.Target = v; reader.Configure(cfg); translator.Configure(cfg); }));
        var copy = menu.Items.Add("마지막 번역 복사", null, (s, e) => CopyResult());
        menu.Opening += (s, e) => { area.Text = "끌어서 번역" + KeyName("area"); onItem.Text = "번역 켜기" + KeyName("toggle"); copy.Text = "마지막 번역 복사" + KeyName("copy"); };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("업데이트 확인", null, (s, e) => { var ignored = Updater.Check(true, false, Quit); });
        menu.Items.Add("종료", null, (s, e) => Quit());

        tray.Icon = MakeIcon(true);
        tray.Text = "마우스 번역기 (켜짐)";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (s, e) => Toggle();
        tray.Visible = true;
    }

    ToolStripMenuItem Choice(string title, List<KeyValuePair<string, string>> opts, Func<string> get, Action<string> set)
    {
        var root = new ToolStripMenuItem(title);
        foreach (var o in opts)
        {
            var opt = o;
            var item = new ToolStripMenuItem(opt.Value) { Checked = get() == opt.Key };
            item.Click += (s, e) =>
            {
                set(opt.Key); cfg.Save(); Reset();
                if (settings != null) settings.Close();   // 언어 목록이 달라지므로 닫는다
                foreach (ToolStripMenuItem i in root.DropDownItems) i.Checked = i == item;
            };
            root.DropDownItems.Add(item);
        }
        return root;
    }

    static Icon MakeIcon(bool on)
    {
        using (var b = new Bitmap(32, 32))
        {
            using (var g = Graphics.FromImage(b))
            using (var f = new Font("Malgun Gothic", 21, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var bg = new SolidBrush(on ? Color.FromArgb(26, 115, 232) : Color.Gray))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.FillRectangle(bg, 0, 0, 32, 32);
                g.DrawString("번", f, Brushes.White, new RectangleF(0, 0, 32, 32), fmt);
            }
            IntPtr h = b.GetHicon();
            return Icon.FromHandle(h);   // 켜고 끌 때만 만들므로 핸들은 종료 시 정리되게 둔다
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hotkeys.Dispose(); second.Dispose(); compose.Dispose();
            timer.Dispose(); guard.Dispose(); translator.Dispose(); tray.Dispose(); popup.Dispose(); panel.Dispose(); frame.Dispose(); pinned.Dispose();
        }
        base.Dispose(disposing);
    }

    // 예상하지 못한 오류: 하던 일을 막는 창 대신 알림으로 알리고, 까닭을 파일에 남긴다.
    static void Failed(Exception e)
    {
        try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)), "error.txt"), DateTime.Now + "  " + Installed.Version + "\r\n" + e); }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        Notice.ErrorOnce("문제가 생겼지만 계속 실행합니다", "같은 일이 반복되면 앱 폴더의 error.txt를 개발자에게 보내 주세요.");
    }

    static bool testShown;   // 시험용: --capturable

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 5 && args[0] == "--uninstall-now") { Application.EnableVisualStyles(); Installed.Finish(args); return; }
        if (args.Contains("--uninstall")) { Application.EnableVisualStyles(); Installed.Uninstall(args.Contains("--silent"), args.Contains("--all")); return; }
        int px = Array.IndexOf(args, "--pack-index");
        if (px >= 0 && px + 1 < args.Length) { Environment.ExitCode = Library.Build(args[px + 1]) ? 0 : 1; return; }
        // 시험용: --at X,Y (커서 대신 쓸 좌표), --capturable (말풍선이 스크린샷에 찍히게)
        Point? at = null; testShown = args.Contains("--capturable");
        int i = Array.IndexOf(args, "--at");
        if (i >= 0 && i + 1 < args.Length) { var xy = args[i + 1].Split(','); at = new Point(int.Parse(xy[0]), int.Parse(xy[1])); }

        // 관리자 권한으로 다시 켜는 중이면 앞의 앱이 꺼질 때까지 기다린다.
        int af = Array.IndexOf(args, "--after"), pid;
        if (af >= 0 && af + 1 < args.Length && int.TryParse(args[af + 1], out pid)) try { using (var old = System.Diagnostics.Process.GetProcessById(pid)) old.WaitForExit(10000); } catch (ArgumentException) { }

        bool first; Mutex mutex = null;
        try { mutex = new Mutex(true, "HoverTranslate.SingleInstance", out first); }
        catch (UnauthorizedAccessException) { first = false; }   // 관리자 권한으로 켜 둔 앱이 있다
        using (mutex)
        {
            bool background = args.Contains("--background");   // 컴퓨터를 켤 때 자동으로 실행됨: 창을 띄우지 않는다
            if (!first && background) return;
            if (!first) { MessageBox.Show("이미 실행 중입니다. 작업 표시줄 오른쪽의 파란 '번' 아이콘을 확인하세요.", "마우스 번역기"); return; }
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;   // POST마다 생기는 대기 시간을 없앤다
            ServicePointManager.UseNagleAlgorithm = false;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Failed(e.Exception);
            // 시험용: --settings 파일, --mirror 이 PC의 다운로드 서버, --mode 설정 창을 건너뛰고 바로 시작
            int ti = Array.IndexOf(args, "--test-installer");
            if (ti >= 0 && ti + 1 < args.Length) SettingsForm.TestInstaller = args[ti + 1];
            int st = Array.IndexOf(args, "--settings"), mi = Array.IndexOf(args, "--mirror"), m = Array.IndexOf(args, "--mode");
            if (st >= 0 && st + 1 < args.Length) Settings.FilePath = args[st + 1];
            if (mi >= 0 && mi + 1 < args.Length && args[mi + 1].StartsWith("http://127.0.0.1:")) SetupForm.Mirror = args[mi + 1];
            var cfg = Settings.Load();
            cfg.FillDefaults(); Packs.Load(); History.Load();
            bool direct = m >= 0 && m + 1 < args.Length;
            if (direct) cfg.Mode = args[m + 1];
            Overlay.Show(testShown || cfg.InCapture);
            AutoStart.Repair();
            int ut = Array.IndexOf(args, "--update-server");
            if (ut >= 0 && ut + 1 < args.Length && args[ut + 1].StartsWith("http://127.0.0.1:")) Latest.TestServer = args[ut + 1];
            if (cfg.ModelDir.Length == 0 && SetupForm.Ready(Settings.DefaultDir)) cfg.ModelDir = Settings.DefaultDir;
            if (background && !SetupForm.Ready(cfg.ModelDir)) { Notice.Show("마우스 번역기를 켜지 못했습니다", "번역 모델이 없습니다. 앱을 직접 실행해서 내려받아 주세요."); return; }
            if (!SetupForm.Ready(cfg.ModelDir))
                using (var get = new SetupForm(cfg.ModelDir.Length > 0 ? cfg.ModelDir : Settings.DefaultDir, true, MakeIcon(true), () => { }))
                {
                    if (get.ShowDialog() != DialogResult.OK) return;
                    cfg.ModelDir = get.Dir; cfg.Save();
                }
            var app = new App(cfg, at, direct || background || args.Contains("--start"), background, args.Contains("--updated"));
            if (args.Contains("--updated")) { var ignored = Updater.Finished(); }
            Application.Run(app);
        }
    }
}
