// 깃허브 저장소의 library 폴더에 올려 둔 번역보조 묶음을 찾아서 받는다. 로그인은 필요 없다.
// 목록(index.tsv)을 한 번 받아 이 PC에서 찾으므로, 찾는 말은 밖으로 보내지 않는다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

class LibraryItem
{
    public string File, Mark, Target, Name, English, Words, Note; public int Count; public string[] Langs;

    public string LangText { get { return string.Join("·", Langs.Select(c => c.StartsWith("zh") ? "중국어" : Languages.Get(c).Name).Distinct()) + " → " + Languages.Get(Target).Name; } }

    // 띄어쓰기, 대소문자, 기호는 따지지 않는다.
    static string Plain(string t) { return new string(t.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); }

    // 찾는 말을 띄어 썼으면 모두 들어 있어야 한다. 첫소리(ㄱㅇ → 게임)로도 찾고, 마지막 글자는 받침을 덜 쳤어도 찾는다. (게이 → 게임)
    static string Pattern(string word, bool last)
    {
        var p = new StringBuilder();
        for (int i = 0; i < word.Length; i++)
        {
            char c = word[i]; int first = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ".IndexOf(c);
            if (c >= 0x1100 && c <= 0x1112) first = c - 0x1100;   // FormKC는 ㄱ을 첫소리 글자로 바꾼다
            if (first >= 0) { char a = (char)(0xAC00 + first * 588); p.Append("[" + c + a + "-" + (char)(a + 587) + "]"); }
            else if (last && i == word.Length - 1 && c >= 0xAC00 && c <= 0xD7A3 && (c - 0xAC00) % 28 == 0) p.Append("[" + c + "-" + (char)(c + 27) + "]");
            else p.Append(Regex.Escape(c.ToString()));
        }
        return p.ToString();
    }

    // 0 이름에 있음, 1 다른 곳에 있음, -1 없음
    public int Match(string query)
    {
        var words = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(Plain).Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return query.Trim().Length == 0 ? 0 : -1;
        var find = words.Select((w, i) => Pattern(w, i == words.Length - 1)).ToArray();
        string name = Plain(Name), all = name + "\n" + Plain(English) + "\n" + string.Join("\n", Words.Split(',').Select(Plain));   // 설명은 보지 않는다. '한국'에 '한국어판 표기'가 모두 걸린다.
        return find.All(f => Regex.IsMatch(name, f)) ? 0 : find.All(f => Regex.IsMatch(all, f)) ? 1 : -1;
    }

    // 논문용 묶음(파일 이름이 -papers로 끝남)은 찾기 전에도 보여 준다.
    public bool Paper { get { return File.EndsWith("-papers.txt", StringComparison.Ordinal); } }

    // 찾기 칸이 비었거나, 이제 막 한 글자를 치기 시작했으면(ㅇ, o) 아직 찾지 않는다. 거의 모든 묶음이 걸리기 때문이다.
    public static bool Idle(string query)
    {
        if (query.Trim().Length == 0) return true;
        string p = Plain(query); return p.Length == 1 && (p[0] < 0x250 || (p[0] >= 0x1100 && p[0] <= 0x11FF) || (p[0] >= 0x3131 && p[0] <= 0x318E));
    }

    // 앱에 있는 같은 묶음
    public Pack Mine { get { return Packs.All.FirstOrDefault(p => p.From == File) ?? Packs.All.FirstOrDefault(p => Packs.Mark(p.Text) == Mark); } }
}

static class Library
{
    public const string Index = "index.tsv", TopicsName = "topics.tsv";
    const string Head = "HoverTranslate library 1";
    static string Base { get { return Latest.TestServer != null ? Latest.TestServer + "/library/" : "https://raw.githubusercontent.com/" + Latest.Repo + "/main/library/"; } }

    public static async Task<string> Fetch(string name, CancellationToken stop)
    {
        using (var http = Latest.Client(true))
        {
            http.MaxResponseContentBufferSize = Packs.MaxBytes;
            using (var res = await http.GetAsync(Base + name, stop)) { res.EnsureSuccessStatusCode(); return new UTF8Encoding(false, true).GetString(await res.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF'); }
        }
    }

    public static async Task<List<LibraryItem>> List(CancellationToken stop) { return Parse(await Fetch(Index, stop)); }

    // 목록의 마지막 줄에 적힌 분야 목록의 표시. 분야 목록은 이것이 달라졌을 때만 다시 받는다. 없으면 null
    public static string TopicsMark(string index) { return index.Replace("\r", "").Split('\n').Select(Table.Cells).Where(c => c.Length == 2 && c[0] == TopicsName).Select(c => c[1]).FirstOrDefault(); }

    public static List<LibraryItem> Parse(string text)
    {
        var rows = text.Replace("\r", "").Split('\n'); if (rows[0] != Head) throw new InvalidDataException("목록을 읽지 못했습니다.");
        var list = new List<LibraryItem>(); int n;
        foreach (var c in rows.Skip(1).Select(Table.Cells))
            if (c.Length >= 9 && Regex.IsMatch(c[0], @"\A[a-z0-9-]+\.txt\z") && int.TryParse(c[2], out n))
                list.Add(new LibraryItem { File = c[0], Mark = c[1], Count = n, Target = c[3], Langs = c[4].Split(','), Name = c[5], English = c[6], Words = c[7], Note = c[8] });
        return list;
    }

    // 목록에 적힌 것과 내용이 같아야만 쓴다. 이미 있으면 새 내용으로 바꾸고, 켜고 끈 것은 그대로 둔다.
    public static async Task<Pack> Get(LibraryItem item, CancellationToken stop)
    {
        string text = await Fetch(item.File + "?" + item.Mark, stop); stop.ThrowIfCancellationRequested();
        if (Packs.Mark(text) != item.Mark || Pack.Parse(text, item.Name).Count == 0) throw new InvalidDataException("받은 파일이 목록과 다릅니다. 방금 바뀐 묶음일 수 있으니 5분 뒤에 다시 해 보세요.");
        var p = Packs.Receive(text, item.File, item.Mark);
        if (p == null) throw new InvalidDataException("앱 폴더에 저장하지 못했습니다. 폴더에 쓸 수 있는지 확인해 주세요.");
        return p;
    }

    // 개발용(--pack-index 폴더): 묶음을 검사하고 목록 파일을 만든다. 틀린 곳이 있으면 목록 대신 problems.txt를 남긴다.
    public static bool Build(string dir)
    {
        var rows = new List<string> { Head }; var bad = new List<string>();
        foreach (var f in Directory.GetFiles(dir, "*.txt").Where(f => Path.GetFileName(f) != "problems.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(f), text = Packs.Read(f); var p = Pack.Parse(text, "");
            bad.AddRange(p.Problems.Select(x => name + ": " + x));
            if (!Regex.IsMatch(name, @"\A[a-z0-9-]+\.txt\z")) bad.Add(name + ": 파일 이름은 영어 소문자, 숫자, -만 됩니다.");
            if (p.Name.Length == 0 || p.English.Length == 0 || p.Note.Length == 0 || p.Count == 0) bad.Add(name + ": 이름, 영어 이름, 설명, 낱말이 모두 있어야 합니다.");
            foreach (var g in p.Terms.GroupBy(t => t.Lang + " " + t.Source.ToLowerInvariant()).Where(g => g.Count() > 1)) bad.Add(name + ": 같은 낱말이 두 번 있습니다: " + g.Key);
            rows.Add(Table.Row(name, Packs.Mark(text), p.Count.ToString(), p.Target, string.Join(",", p.Terms.Select(t => t.Lang).Distinct()), p.Name, p.English, p.Words, p.Note));
        }
        string problems = Path.Combine(dir, "problems.txt");
        if (bad.Count > 0) { File.WriteAllLines(problems, bad, new UTF8Encoding(true)); return false; }
        File.Delete(problems);
        // 분야 목록: 이미 적힌 묶음의 줄은 그대로 두고, 새 묶음은 묶음의 낱말로 만든다.
        string topics = Path.Combine(dir, TopicsName);
        var packs = Directory.GetFiles(dir, "*.txt").Where(f => Path.GetFileName(f) != "problems.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var old = !File.Exists(topics) ? new List<string>() : File.ReadAllLines(topics, Encoding.UTF8).Skip(1).ToList();
        var lines = new List<string> { Topics.Head };
        foreach (var f in packs)
        {
            string name = Path.GetFileName(f); var have = old.Where(l => l.StartsWith(name + "\t")).ToList();
            lines.AddRange(have.Count > 0 ? have : Topics.Rows(name, Pack.Parse(Packs.Read(f), "").Terms));
        }
        string made = string.Join("\n", lines) + "\n"; File.WriteAllText(topics, made, new UTF8Encoding(false));
        rows.Add(Table.Row(TopicsName, Packs.Mark(made)));
        File.WriteAllText(Path.Combine(dir, Index), string.Join("\n", rows) + "\n", new UTF8Encoding(false));
        return true;
    }
}

class LibraryForm : Form
{
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] static extern IntPtr SendText(IntPtr h, int m, IntPtr w, string text);

    public Pack Last;   // 마지막으로 받은 묶음
    readonly TextBox find; readonly ListView list; readonly Label detail, note; readonly Button get;
    readonly System.Windows.Forms.Timer typing = new System.Windows.Forms.Timer { Interval = 200 };
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    List<LibraryItem> items; bool busy;

    class Board : Page
    {
        public Board(float s) : base(s) { }
        public Label L(string t, float size, bool bold, bool grey, float x, float y, float w, float h) { return base.L(t, F(size, bold), grey ? Grey : Ink, x, y, w, h); }
        public new Button B(string t, bool main, float x, float y, float w, float h) { return base.B(t, main, x, y, w, h); }
        public new ListView Table(string name, float x, float y, float w, float h, params object[] c) { return base.Table(name, x, y, w, h, c); }
        public new Font F(float size, bool bold = false) { return base.F(size, bold); }
    }

    public LibraryForm(float s)
    {
        Func<float, int> S = v => (int)(v * s);
        Text = "번역보조 더 받기"; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); AutoScaleMode = AutoScaleMode.None; BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(S(720), S(500));
        var b = new Board(s) { Dock = DockStyle.Fill }; Controls.Add(b); Font = b.Font;
        find = new TextBox { Font = b.F(15), Bounds = new Rectangle(S(20), S(18), S(680), S(30)), AccessibleName = "묶음 찾기" };
        find.HandleCreated += (o, e) => SendText(find.Handle, 0x1501, (IntPtr)1, "게임이나 주제 이름으로 찾기 (한글, 영문)");
        b.Controls.Add(find);
        list = b.Table("받을 수 있는 묶음", 20, 58, 680, 300, "이름", 196, "영어 이름", 160, "언어", 190, "낱말", 50, "상태", 62);
        detail = b.L("", 13, false, false, 20, 368, 680, 44); note = b.L("", 12, false, true, 20, 416, 680, 22);
        get = b.B("받기", true, 484, 450, 104, 34); var close = b.B("닫기", false, 596, 450, 104, 34); CancelButton = close; close.Click += (o, e) => Close();
        get.Enabled = false;

        find.TextChanged += (o, e) => { typing.Stop(); typing.Start(); };
        typing.Tick += (o, e) => { typing.Stop(); Fill(null); };
        // 찾기 칸에 둔 채로 위아래 화살표로 고른다.
        find.KeyDown += (o, e) =>
        {
            if ((e.KeyCode != Keys.Down && e.KeyCode != Keys.Up) || list.Items.Count == 0) return;
            int at = Math.Max(0, Math.Min(list.Items.Count - 1, (list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1) + (e.KeyCode == Keys.Down ? 1 : -1)));
            list.Items[at].Selected = list.Items[at].Focused = true; list.EnsureVisible(at); e.Handled = true;
        };
        list.SelectedIndexChanged += (o, e) => Pick();
        list.DoubleClick += (o, e) => { if (get.Enabled) get.PerformClick(); };
        get.Click += (o, e) => { if (items == null) Begin(); else Take(); };
        FormClosing += (o, e) => { typing.Stop(); stop.Cancel(); };
        Shown += (o, e) => { find.Focus(); Begin(); };
    }

    LibraryItem Now { get { return list.SelectedItems.Count == 0 ? null : (LibraryItem)list.SelectedItems[0].Tag; } }

    static string State(LibraryItem i)
    {
        var p = i.Mine;
        return p == null ? Suggest.Offered(i.File) ? "추천" : "" : Packs.Mark(p.Text) == i.Mark ? "받음" : p.FromMark == i.Mark ? "고쳐 씀" : "새 버전";
    }

    async void Begin()
    {
        get.Enabled = false; get.Text = "받기"; note.Text = "목록을 가져오는 중입니다…"; string error = null;
        try { items = await Library.List(stop.Token); }
        catch (Exception x) { error = x is InvalidDataException ? "목록을 읽지 못했습니다. 앱을 업데이트해 보세요." : "목록을 가져오지 못했습니다. 인터넷 연결을 확인하고 다시 해 보세요."; }
        if (IsDisposed || stop.IsCancellationRequested) return;
        if (error != null) { note.Text = error; get.Text = "다시 시도"; get.Enabled = true; return; }
        Fill(null);
    }

    void Fill(LibraryItem select)
    {
        if (items == null) return;
        string q = find.Text; select = select ?? Now;
        // 처음에는 논문용과 이미 받은 것만 보여 주고, 나머지는 찾을 때만 보여 준다.
        bool idle = LibraryItem.Idle(q);
        var hits = items.Select(i => new { Item = i, Rank = !idle ? i.Match(q) : Suggest.Offered(i.File) && i.Mine == null ? 0 : i.Mine != null ? 2 : i.Paper ? 1 : -1 }).Where(x => x.Rank >= 0).OrderBy(x => x.Rank).ThenBy(x => x.Item.Name, StringComparer.CurrentCulture).Select(x => x.Item).ToList();
        list.BeginUpdate(); list.Items.Clear();
        foreach (var i in hits) list.Items.Add(new ListViewItem(new[] { i.Name, i.English, i.LangText, i.Count.ToString(), State(i) }) { Tag = i });
        list.EndUpdate();
        int at = Math.Max(0, hits.IndexOf(select));
        if (hits.Count > 0) { list.Items[at].Selected = list.Items[at].Focused = true; list.EnsureVisible(at); }
        if (!busy) note.Text = idle ? "추천 묶음, 논문용 묶음, 이미 받은 묶음입니다. 게임 묶음은 위 칸에 게임 이름을 넣으면 나옵니다."
            : hits.Count == 0 ? "'" + q.Trim() + "'이(가) 들어간 묶음이 아직 없습니다. [새로 만들기]로 직접 만들 수 있습니다." : hits.Count + "개를 찾았습니다.";
        Pick();
    }

    void Pick()
    {
        var i = Now; string state = i == null ? "" : State(i);
        detail.Text = i == null ? "" : i.Note;
        get.Text = state == "새 버전" ? "업데이트" : state == "고쳐 씀" ? "원래대로" : "받기";
        get.Enabled = !busy && i != null && state != "받음";
    }

    async void Take()
    {
        var i = Now; if (i == null || busy) return;
        var old = i.Mine; string error = null; Pack got = null;
        if (old != null && Packs.Mark(old.Text) != old.FromMark && MessageBox.Show(this, "'" + old.Name + "' 묶음을 직접 고치셨습니다.\n깃허브에 있는 내용으로 바꾸면 고친 내용이 없어집니다. 바꿀까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        busy = true; Pick(); note.Text = "'" + i.Name + "'을(를) 받는 중입니다…";
        try { got = await Library.Get(i, stop.Token); }
        catch (InvalidDataException x) { error = x.Message; }
        catch (Exception) { error = "받지 못했습니다. 인터넷 연결을 확인하고 다시 해 보세요."; }
        busy = false; if (got != null) Last = got;
        if (IsDisposed || stop.IsCancellationRequested) return;
        Fill(i); note.Text = error ?? "'" + got.Name + "'을(를) " + (old == null ? got.On ? "받아서 켰습니다. 바로 적용됩니다." : "받았습니다. " + Packs.Limit : "새 내용으로 바꿨습니다.");
    }

    protected override void Dispose(bool disposing) { if (disposing) typing.Dispose(); base.Dispose(disposing); }
}
