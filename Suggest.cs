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

    static string Home { get { return Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)); } }
    static string TopicFile { get { return Path.Combine(Home, "topics.tsv"); } }
    static string IndexFile { get { return Path.Combine(Home, "topics.index"); } }
    static string AskedFile { get { return Path.Combine(Home, "topics.asked"); } }

    // 추천한 적이 있는 묶음. [더 받기]에서 찾지 않아도 보인다.
    public static bool Offered(string file) { return askedAt.ContainsKey(file); }

    // 목록은 하루에 한 번 확인하고, 달라졌을 때만 다시 받는다. 인터넷이 안 되면 전에 받은 것을 쓴다.
    public static async Task Prepare()
    {
        if (loading || (topics != null && DateTime.Now - tried < TimeSpan.FromDays(1)) || DateTime.Now - tried < TimeSpan.FromMinutes(30)) return;
        loading = true; tried = DateTime.Now;
        try
        {
            if (askedAt.Count == 0)
                foreach (var c in Table.Load(AskedFile).Where(c => c.Length >= 2)) { long at; if (long.TryParse(c[1], out at) && at > 0 && at < DateTime.MaxValue.Ticks) askedAt[c[0]] = new DateTime(at); }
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
        if (file == null || DateTime.Now - asked < Rest) return null;
        DateTime at; if (askedAt.TryGetValue(file, out at) && at <= DateTime.Now && DateTime.Now - at < Again) return null;
        var item = list.FirstOrDefault(i => i.File == file && i.Target == target);
        return item == null || (item.Mine != null && item.Mine.On) ? null : item;
    }

    public static void Asked(LibraryItem i) { asked = askedAt[i.File] = DateTime.Now; Save(); }
    public static void Forget() { askedAt.Clear(); asked = DateTime.MinValue; Save(); }
    static void Save() { Table.Save(AskedFile, askedAt.Select(a => Table.Row(a.Key, a.Value.Ticks.ToString()))); }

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

// 한 줄에 늘어놓은 말. 마우스를 올린 말만 밝아지고, 누르면 밝아진 말대로 한다.
class Choices : Control
{
    class Part { public string Text; public Action Do; public int From, X, Width; }   // From: 함께 밝아지는 첫 번째 말의 차례
    static readonly Color Rest = Color.FromArgb(154, 160, 166), Lit = Color.White, Bar = Color.FromArgb(95, 99, 104);
    const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
    readonly List<Part> parts = new List<Part>(); int at = -1;

    public Choices(Font font)
    {
        Font = font; TabStop = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); SetStyle(ControlStyles.Selectable, false);
    }

    // back: 앞의 말 몇 개까지 함께 밝아지는지. act가 없으면 누를 수 없는 글자다.
    public Choices Add(string text, Action act, int gap = 0, int back = 0)
    {
        var last = parts.LastOrDefault();
        parts.Add(new Part { Text = text, Do = act, From = parts.Count - back, X = (last == null ? 0 : last.X + last.Width) + gap, Width = TextRenderer.MeasureText(text, Font, new Size(int.MaxValue, 100), Flags).Width });
        Width = parts[parts.Count - 1].X + parts[parts.Count - 1].Width + 2; AccessibleName = string.Join(" ", parts.Select(p => p.Text.Trim())); return this;
    }

    // 말 사이의 빈 곳은 가까운 말로 친다.
    int Over(int x)
    {
        int best = -1, near = Font.Height / 2;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i]; int d = x < p.X ? p.X - x : x >= p.X + p.Width ? x - p.X - p.Width + 1 : 0;
            if (p.Do != null && d < near) { best = i; near = d; }
        }
        return best;
    }
    void Light(int i) { if (at == i) return; at = i; Cursor = i < 0 ? Cursors.Default : Cursors.Hand; Invalidate(); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Light(Over(e.X)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Light(-1); }
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); int i = Over(e.X); if (e.Button == MouseButtons.Left && i >= 0) parts[i].Do(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        for (int i = 0; i < parts.Count; i++)
            TextRenderer.DrawText(e.Graphics, parts[i].Text, Font, new Rectangle(parts[i].X, 0, parts[i].Width + 2, Height), parts[i].Do == null ? Bar : at >= 0 && i >= parts[at].From && i <= at ? Lit : Rest, Flags);
    }
}

// 화면 오른쪽 아래에 뜨는 카드. 쓰던 창의 포커스를 뺏지 않고, 잠시 두면 사라진다.
class SuggestCard : Form
{
    static readonly Color Back = Color.FromArgb(32, 33, 36), Line = Color.FromArgb(95, 99, 104), Soft = Color.FromArgb(218, 220, 224);
    const int StayMs = 10000, DoneMs = 4000, Wide = 340, Edge = 20, Row = 36;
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

    public void Offer(LibraryItem i) { item = i; my++; Ask(); }

    void Ask()
    {
        Begin(Field(item) + " 글 같아요", "용어 " + item.Count.ToString("N0") + "개를 더 정확하게 번역할 수 있어요.", StayMs);
        var c = Put(body).Add("나중에", CloseNow);
        if (item.Mine != null) c.Add("적용", TurnOn, S(24));
        else c.Add("다운", () => { var ignored = Receive(false, null); }, S(24)).Add(" 및 적용", TurnOn, 0, 1);
        c.Add("|", null, S(14)).Add("설정", Setup, S(14));
        Finish(body + Row);
    }

    void Setup() { CloseNow(); if (SettingsAsked != null) SettingsAsked(); }

    void TurnOn()
    {
        if (!Packs.Full) { var ignored = Receive(true, null); return; }
        // 켤 수 있는 만큼 켜 두었으면 끌 묶음을 고른다.
        Begin("어느 묶음을 끌까요?", Packs.MaxOn + "개까지만 켤 수 있어요.", StayMs * 2);
        int y = body;
        foreach (var p in Packs.All.Where(p => p.On).ToList()) { var old = p; Put(y).Add(old.Name, () => { var ignored = Receive(true, old); }); y += Row; }
        Put(y + 8).Add("취소", Ask);
        Finish(y + 8 + Row);
    }

    async Task Receive(bool on, Pack off)
    {
        int mine = my; var i = item; bool have = i.Mine != null;
        if (!have) { Begin("받는 중…", "'" + i.Name + "' 묶음을 받고 있어요.", -1); Finish(body); }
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
            Begin("받지 못했어요", error, StayMs); Put(body).Add("닫기", CloseNow).Add("다시 하기", () => { var ignored = Receive(on, off); }, S(24)); Finish(body + Row); return;
        }
        Begin(!on ? "받아 두었어요" : p.On ? "묶음을 켰어요" : "켜지 못했어요", !on ? "번역보조 설정에서 켜면 쓸 수 있어요." : p.On ? "다음 번역부터 적용됩니다." + (ok ? "" : " 저장하지 못해 앱을 다시 켜면 돌아갑니다.") : Packs.Limit, DoneMs);
        Finish(body);
    }

    // ---- 카드 그리기 ----
    int body;
    void Begin(string title, string text, int stay)
    {
        left = stay; s = Native.ScaleAt(Cursor.Position);
        SuspendLayout();
        foreach (var c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); if (IsHandleCreated) BeginInvoke((Action)c.Dispose); else c.Dispose(); }   // 지금 눌린 말일 수 있어 조금 뒤에 버린다
        var bold = new Font("Malgun Gothic", 18 * s, FontStyle.Bold, GraphicsUnit.Pixel); var small = new Font("Malgun Gothic", 14 * s, GraphicsUnit.Pixel);
        var head = new Label { Text = title, Font = bold, ForeColor = Color.White, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(S(Edge - 3), S(17), S(Wide - Edge * 2 + 6), S(28)) };
        int h = TextRenderer.MeasureText(text, small, new Size(S(Wide - Edge * 2), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        var about = new Label { Text = text, Font = small, ForeColor = Soft, UseMnemonic = false, Bounds = new Rectangle(S(Edge - 3), S(48), S(Wide - Edge * 2 + 6), h + S(4)) };
        Controls.Add(head); Controls.Add(about);
        body = (int)((about.Bottom + S(8)) / s) + 1;
    }

    Choices Put(float y)
    {
        var c = new Choices(new Font("Malgun Gothic", 16 * s, GraphicsUnit.Pixel)) { BackColor = Back, Location = new Point(S(Edge), S(y)), Height = S(Row) };
        Controls.Add(c); return c;
    }

    void Finish(float height)
    {
        ClientSize = new Size(S(Wide), S(height + 10)); ResumeLayout(); Invalidate();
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
