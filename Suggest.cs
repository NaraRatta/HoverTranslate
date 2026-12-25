// 읽는 글이 어느 분야인지 알아보고, 그 분야의 번역보조 묶음을 받거나 켤지 물어본다.
// 깃허브에서는 묶음 목록과 분야 목록만 받는다. 읽은 글과 알아낸 분야는 밖으로 보내지 않는다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class Suggest
{
    class Read { public DateTime At; public string App, Text; public HashSet<string> Words; public int Size; }

    static readonly TimeSpan Keep = TimeSpan.FromMinutes(30), Again = TimeSpan.FromDays(1), Rest = TimeSpan.FromMinutes(10);
    const int MostRead = 4000;   // 앱마다 최근에 읽은 글을 이만큼만 본다
    static readonly List<Read> reads = new List<Read>();
    static Topics topics; static List<LibraryItem> items; static bool loading; static DateTime tried, asked;
    static readonly Dictionary<string, DateTime> askedAt = new Dictionary<string, DateTime>();   // 묶음 파일 이름 → 마지막으로 물어본 때
    static readonly HashSet<string> never = new HashSet<string>();

    static string Home { get { return Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)); } }
    static string TopicFile { get { return Path.Combine(Home, "topics.tsv"); } }
    static string IndexFile { get { return Path.Combine(Home, "topics.index"); } }
    static string AskedFile { get { return Path.Combine(Home, "topics.asked"); } }

    // 추천한 적이 있는 묶음. [더 받기]에서 찾지 않아도 보인다.
    public static bool Offered(string file) { return askedAt.ContainsKey(file) && !never.Contains(file); }

    // 목록은 하루에 한 번 확인하고, 달라졌을 때만 다시 받는다. 인터넷이 안 되면 전에 받은 것을 쓴다.
    public static async Task Prepare()
    {
        if (loading || (topics != null && DateTime.Now - tried < TimeSpan.FromDays(1)) || DateTime.Now - tried < TimeSpan.FromMinutes(30)) return;
        loading = true; tried = DateTime.Now;
        try
        {
            if (askedAt.Count == 0 && never.Count == 0)
                foreach (var c in Table.Load(AskedFile).Where(c => c.Length >= 3)) { long at; if (long.TryParse(c[1], out at) && at > 0 && at < DateTime.MaxValue.Ticks) askedAt[c[0]] = new DateTime(at); if (c[2] == "never") never.Add(c[0]); }
            string index = null, text = null;
            try
            {
                index = await Library.Fetch(Library.Index, CancellationToken.None);
                string mark = Library.TopicsMark(index), old = await Task.Run(() => Load(TopicFile));
                if (mark == null) return;   // 아직 분야 목록이 없는 저장소
                if (old == null || Packs.Mark(old) != mark)
                {
                    text = await Library.Fetch(Library.TopicsName + "?" + mark, CancellationToken.None);
                    if (Packs.Mark(text) != mark) throw new InvalidDataException();
                    Topics.Parse(text);   // 읽을 수 있는 것만 저장한다
                    Table.Save(TopicFile, text.TrimEnd('\n').Split('\n'));
                }
                else text = old;
                Table.Save(IndexFile, index.Replace("\r", "").TrimEnd('\n').Split('\n'));
            }
            catch (Exception) { index = Load(IndexFile); text = Load(TopicFile); }
            if (index == null || text == null) return;
            var list = Library.Parse(index); var t = await Task.Run(() => Topics.Parse(text));
            lock (reads) reads.Clear();   // 옛 목록으로 찾은 말은 새 목록에 없을 수 있다
            items = list; topics = t;
        }
        catch (Exception) { }   // 추천은 없어도 번역은 된다
        finally { loading = false; }
    }
    static string Load(string file) { try { return File.ReadAllText(file); } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } }

    // 번역한 글을 모아 두었다가, 추천할 묶음이 있으면 돌려준다. 없으면 null
    public static async Task<LibraryItem> Look(string text, string lang, string app, string target)
    {
        var t = topics; var list = items; if (t == null || list == null) return null;
        string file = await Task.Run(() =>
        {
            lock (reads)
            {
                var now = DateTime.UtcNow;
                reads.RemoveAll(r => now - r.At > Keep || (r.App == app && (r.Text.Contains(text) || text.Contains(r.Text))));   // 같은 문단을 다시 읽은 것은 한 번만 친다
                reads.Add(new Read { At = now, App = app, Text = text, Words = t.Find(text, lang), Size = Topics.Size(text, lang) });
                int size = 0; var words = new HashSet<string>();
                foreach (var r in Enumerable.Reverse(reads).Where(r => r.App == app)) { if (size >= MostRead) break; size += r.Size; words.UnionWith(r.Words); }
                return t.Guess(words, size);
            }
        });
        if (file == null || never.Contains(file) || DateTime.Now - asked < Rest) return null;
        DateTime at; if (askedAt.TryGetValue(file, out at) && at <= DateTime.Now && DateTime.Now - at < Again) return null;
        var item = list.FirstOrDefault(i => i.File == file && i.Target == target);
        return item == null || (item.Mine != null && item.Mine.On) ? null : item;
    }

    public static void Asked(LibraryItem i) { asked = askedAt[i.File] = DateTime.Now; Save(); }
    public static void Never(LibraryItem i) { never.Add(i.File); Save(); }
    public static void Forget() { never.Clear(); askedAt.Clear(); asked = DateTime.MinValue; Save(); }
    static void Save() { Table.Save(AskedFile, askedAt.Select(a => Table.Row(a.Key, a.Value.Ticks.ToString(), never.Contains(a.Key) ? "never" : ""))); }

    // 받는다. 물어보는 사이에 묶음이 바뀌었을 수 있으니 목록부터 새로 본다. 이미 있는 묶음은 그대로 쓴다.
    public static async Task<Pack> Get(LibraryItem i)
    {
        if (i.Mine != null) return i.Mine;
        var now = (await Library.List(CancellationToken.None)).FirstOrDefault(x => x.File == i.File);
        if (now == null) throw new InvalidDataException("이 묶음은 이제 받을 수 없습니다.");
        return await Library.Get(now, CancellationToken.None);
    }

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    // 전체 화면 게임·영상이나 발표 중에는 띄우지 않는다.
    public static bool Quiet { get { int s; try { return SHQueryUserNotificationState(out s) == 0 && s >= 2 && s <= 4; } catch (Exception) { return false; } } }
}

// 화면 오른쪽 아래에 뜨는 카드. 쓰던 창의 포커스를 뺏지 않고, 잠시 두면 사라진다.
class SuggestCard : Form
{
    class Key : Button { public Key() { SetStyle(ControlStyles.Selectable, false); } }

    static readonly Color Back = Color.FromArgb(32, 33, 36), Line = Color.FromArgb(95, 99, 104), Ink = Color.White, Soft = Color.FromArgb(218, 220, 224), Blue = Color.FromArgb(138, 180, 248), BlueOver = Color.FromArgb(174, 203, 250), OnBlue = Color.FromArgb(32, 33, 36), Plate = Color.FromArgb(60, 64, 67), PlateOver = Color.FromArgb(80, 84, 88);
    const int Wide = 400, Edge = 20, Full = Wide - Edge * 2, Third = (Full - 16) / 3;
    const int StayMs = 10000, DoneMs = 4000;
    readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer { Interval = 200 };
    LibraryItem item; float s = 1; int left, my; Rectangle over;
    public event Action SettingsAsked;

    public SuggestCard()
    {
        Text = "번역보조 추천"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; BackColor = Back;
        life.Tick += (o, e) => { if (left < 0 || Bounds.Contains(Cursor.Position)) return; left -= life.Interval; if (left <= 0) CloseNow(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x8 | 0x80 | 0x08000000; return cp; } }   // TOPMOST | TOOLWINDOW | NOACTIVATE
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Overlay.Add(this); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } base.WndProc(ref m); }   // 눌러도 쓰던 창의 포커스를 뺏지 않는다
    protected override void OnPaint(PaintEventArgs e) { using (var p = new Pen(Line)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }

    int S(float v) { return (int)(v * s); }

    static string Field(LibraryItem i) { return i.Name.EndsWith(" 용어") ? i.Name.Substring(0, i.Name.Length - 3) : i.Name; }

    public void Offer(LibraryItem i)
    {
        item = i; my++; Ask();
    }

    void Ask()
    {
        bool have = item.Mine != null;
        Begin(Field(item) + " 글 같아요", "용어 " + item.Count.ToString("N0") + "개를 더 정확하게 번역할 수 있어요.", StayMs);
        int y = body;
        Put(have ? "켜기" : "받아서 켜기", true, Edge, y, Full, TurnOn); y += 50;
        if (have) { Put("번역보조 설정", false, Edge, y, (Full - 8) / 2, Setup); Put("나중에", false, Edge + (Full + 8) / 2, y, (Full - 8) / 2, CloseNow); }
        else
        {
            Put("다운만 받기", false, Edge, y, Third, () => { var ignored = Receive(false, null); });
            Put("번역보조 설정", false, Edge + Third + 8, y, Third, Setup); Put("나중에", false, Edge + (Third + 8) * 2, y, Third, CloseNow);
        }
        Link("이 분야는 묻지 않기", y + 52, () => { Suggest.Never(item); CloseNow(); });
        Finish(y + 86);
    }

    void Setup() { CloseNow(); if (SettingsAsked != null) SettingsAsked(); }

    void TurnOn()
    {
        if (!Packs.Full) { var ignored = Receive(true, null); return; }
        // 켤 수 있는 만큼 켜 두었으면 끌 묶음을 고른다.
        Begin("어느 묶음을 끌까요?", Packs.MaxOn + "개까지만 켤 수 있어요. 끌 묶음을 골라 주세요.", StayMs * 2);
        int y = body;
        foreach (var p in Packs.All.Where(p => p.On).ToList()) { var old = p; Put(old.Name, false, Edge, y, Full, () => { var ignored = Receive(true, old); }); y += 48; }
        Link("취소", y + 4, () => Ask());
        Finish(y + 38);
    }

    async Task Receive(bool on, Pack off)
    {
        int mine = my; var i = item; bool have = i.Mine != null;
        if (!have) { Begin("받는 중…", "'" + i.Name + "' 묶음을 받고 있어요.", -1); Finish(body + 4); }
        string error = null; Pack p = null;
        try { p = await Suggest.Get(i); }
        catch (InvalidDataException x) { error = x.Message; }
        catch (Exception) { error = "인터넷 연결을 확인하고 다시 해 보세요."; }
        bool ok = true;
        if (p != null)
        {
            if (on && off != null && off.On && Packs.Full && !p.On) Packs.Turn(off, false);
            if (p.On != on) ok = Packs.Turn(p, on);
        }
        if (IsDisposed || mine != my) return;
        if (error != null)
        {
            Begin("받지 못했어요", error, StayMs); Put("다시 하기", true, Edge, body, (Full - 8) / 2, () => { var ignored = Receive(on, off); }); Put("닫기", false, Edge + (Full + 8) / 2, body, (Full - 8) / 2, CloseNow); Finish(body + 60); return;
        }
        Begin(!on ? "받아 두었어요" : p.On ? "묶음을 켰어요" : "켜지 못했어요", !on ? "번역보조 설정에서 켜면 쓸 수 있어요." : p.On ? "다음 번역부터 적용됩니다." + (ok ? "" : " 저장하지 못해 앱을 다시 켜면 돌아갑니다.") : Packs.Limit, DoneMs);
        Finish(body + 4);
    }

    // ---- 카드 그리기 ----
    int body;
    void Begin(string title, string text, int stay)
    {
        left = stay; s = Native.ScaleAt(Cursor.Position);
        SuspendLayout();
        foreach (var c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); if (IsHandleCreated) BeginInvoke((Action)c.Dispose); else c.Dispose(); }   // 지금 눌린 단추일 수 있어 조금 뒤에 버린다
        var bold = new Font("Malgun Gothic", 18 * s, FontStyle.Bold, GraphicsUnit.Pixel); var small = new Font("Malgun Gothic", 15 * s, GraphicsUnit.Pixel);
        var head = new Label { Text = title, Font = bold, ForeColor = Ink, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(S(Edge - 3), S(17), S(Full - 26), S(28)) };
        int h = TextRenderer.MeasureText(text, small, new Size(S(Full), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        var about = new Label { Text = text, Font = small, ForeColor = Soft, UseMnemonic = false, Bounds = new Rectangle(S(Edge - 3), S(50), S(Full + 6), h + S(4)) };
        Controls.Add(head); Controls.Add(about);
        var x = Put("✕", false, Wide - 42, 12, 32, CloseNow); x.BackColor = Back; x.AccessibleName = "닫기"; x.Height = S(32);
        body = (int)((about.Bottom + S(14)) / s) + 1;
    }

    Button Put(string text, bool main, float x, float y, float w, Action click)
    {
        var b = new Key { Text = text, FlatStyle = FlatStyle.Flat, UseMnemonic = false, AutoEllipsis = true, Font = new Font("Malgun Gothic", (main ? 15 : 14) * s, main ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel), Bounds = new Rectangle(S(x), S(y), S(w), S(main ? 42 : 40)), BackColor = main ? Blue : Plate, ForeColor = main ? OnBlue : Ink, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = main ? BlueOver : PlateOver; b.FlatAppearance.MouseDownBackColor = main ? Blue : Line;
        b.Click += (o, e) => click(); Controls.Add(b); return b;
    }

    void Link(string text, float y, Action click)
    {
        var l = new Label { Text = text, Font = new Font("Malgun Gothic", 13 * s, FontStyle.Underline, GraphicsUnit.Pixel), ForeColor = Soft, AutoSize = true, Location = new Point(S(Edge - 3), S(y)), Cursor = Cursors.Hand };
        l.Click += (o, e) => click(); Controls.Add(l);
    }

    void Finish(float height)
    {
        ClientSize = new Size(S(Wide), S(height)); ResumeLayout(); Invalidate();
        Place(over); if (!Visible) Show();
        Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); life.Start();
    }

    // 작업 표시줄 바로 위. 화면 아래 번역 창이 떠 있으면(over) 그 위로 비킨다.
    public void Place(Rectangle over)
    {
        this.over = over;
        var area = (Visible ? Screen.FromControl(this) : Screen.FromPoint(Cursor.Position)).WorkingArea; int gap = S(16), floor = area.Bottom;
        if (!over.IsEmpty && over.IntersectsWith(area)) floor = Math.Min(floor, over.Top);
        var at = new Point(area.Right - Width - gap, Math.Max(area.Top, floor - Height - gap));
        if (Location != at) Location = at;
    }

    public void CloseNow() { my++; life.Stop(); if (Visible) Hide(); }

    protected override void Dispose(bool disposing) { if (disposing) life.Dispose(); base.Dispose(disposing); }
}
