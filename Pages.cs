// 설정 창의 번역보조, 번역 기록, 번역하지 않을 앱 화면
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

class Page : Panel
{
    protected static readonly Color Blue = Color.FromArgb(26, 115, 232), Ink = Color.FromArgb(32, 33, 36), Grey = Color.FromArgb(95, 99, 104);
    protected readonly float s;
    public Page(float scale) { s = scale; BackColor = Color.White; Size = new Size(S(960), S(620)); Font = F(13); }
    public virtual void Open() { }

    protected int S(float v) { return (int)(v * s); }
    protected Font F(float size, bool bold = false) { return new Font("Malgun Gothic", size * s, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
    protected Label L(string text, Font f, Color c, float x, float y, float w, float h)
    {
        var l = new Label { Text = text, Font = f, ForeColor = c, Bounds = new Rectangle(S(x), S(y), S(w), S(h)), UseMnemonic = false };
        Controls.Add(l); return l;
    }
    protected Button B(string text, bool main, float x, float y, float w, float h)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(S(x), S(y), S(w), S(h)), BackColor = main ? Blue : Color.White, ForeColor = main ? Color.White : Ink };
        b.FlatAppearance.BorderColor = main ? Blue : Color.FromArgb(200, 204, 209);
        Controls.Add(b); return b;
    }
    protected ListView Table(string name, float x, float y, float w, float h, params object[] columns)
    {
        var v = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, AccessibleName = name, Bounds = new Rectangle(S(x), S(y), S(w), S(h)), HeaderStyle = ColumnHeaderStyle.Nonclickable };
        v.SmallImageList = new ImageList { ImageSize = new Size(1, S(26)) };   // 줄 높이
        for (int i = 0; i < columns.Length; i += 2) v.Columns.Add((string)columns[i], S(Convert.ToSingle(columns[i + 1])));
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(v, true, null);
        Controls.Add(v); return v;
    }
    protected static string OneLine(string t) { t = t.Replace("\n", " "); return t.Length > 200 ? t.Substring(0, 200) + "…" : t; }
}

// 번역보조: 낱말을 여러 개 담은 묶음 파일을 켜고 끄고, 만들고, 주고받는다. 고친 내용은 저절로 저장된다.
class PackPage : Page
{
    readonly Settings cfg;
    readonly ListView list; readonly TextBox editor; readonly ComboBox langs; readonly Button copy, export, remove; readonly Label head, note;
    readonly Timer typing = new Timer { Interval = 700 };
    Pack now; string pending; bool filling;

    public PackPage(Settings cfg, float scale, Action<bool> suggest) : base(scale)
    {
        this.cfg = cfg;
        var ask = new CheckBox { Text = "읽는 글의 분야를 알아보고 묶음 추천하기", Checked = cfg.Suggest, Bounds = new Rectangle(S(660), S(14), S(280), S(24)) };
        ask.CheckedChanged += (o, e) => { cfg.Suggest = ask.Checked; if (ask.Checked) global::Suggest.Forget(); suggest(ask.Checked); Say(ask.Checked ? "분야를 알아보면 화면 오른쪽 아래에서 물어봅니다. 묻지 않기로 한 분야도 다시 물어봅니다. 읽은 글은 밖으로 보내지 않습니다." : "이제 묶음을 추천하지 않습니다."); };
        Controls.Add(ask);
        L("번역보조", F(16, true), Ink, 20, 14, 300, 26);
        L("파일 하나에 낱말을 여러 개 적어 두고, 체크해서 켜고 끕니다. (한꺼번에 " + Packs.MaxOn + "개까지) 켠 파일의 낱말이 글에 있으면 적어 둔 말로 번역합니다.", F(12), Grey, 20, 42, 900, 18);
        list = Table("번역보조 목록", 20, 72, 334, 436, "이름", 206, "낱말", 54, "종류", 52);
        list.CheckBoxes = true;
        var fresh = B("새로 만들기", true, 20, 518, 106, 32); var import = B("가져오기…", false, 134, 518, 106, 32);
        export = B("내보내기…", false, 248, 518, 106, 32); remove = B("삭제", false, 20, 558, 106, 32); var folder = B("폴더 열기", false, 134, 558, 106, 32); var more = B("더 받기…", true, 248, 558, 106, 32);
        head = L("", F(14, true), Ink, 370, 72, 570, 24); head.AutoEllipsis = true;
        editor = new TextBox { Multiline = true, AcceptsReturn = true, AcceptsTab = true, WordWrap = false, ScrollBars = ScrollBars.Both, HideSelection = false, MaxLength = Packs.MaxBytes, BackColor = Color.White, Font = F(14), AccessibleName = "묶음 내용", Bounds = new Rectangle(S(370), S(100), S(570), S(408)) };
        Controls.Add(editor);
        langs = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(S(370), S(520), S(170), S(28)), AccessibleName = "언어 줄 넣기" };
        langs.Items.Add("언어 줄 넣기…"); langs.Items.Add("중국어");
        foreach (var l in Languages.All.Where(l => l.Code != cfg.Target)) langs.Items.Add(l.Name);
        langs.SelectedIndex = 0; Controls.Add(langs);
        copy = B("복사해서 고치기", false, 800, 518, 140, 32);
        note = L("", F(12), Grey, 370, 556, 570, 54);

        fresh.Click += (o, e) => New("이름: 새 묶음\n번역: " + Languages.Get(cfg.Target).Name + "\n\n# 한 줄에 하나씩 '원문 = 번역할 말'로 적으세요. #으로 시작하는 줄은 메모입니다.\n# 원문을 \"따옴표\"로 묶으면 다른 글자에 붙어 있지 않을 때만 바꿉니다.\n[" + (cfg.IsOn("ja") ? "일본어" : "영어") + "]\n");
        copy.Click += (o, e) => { if (now != null) New("이름: 내 " + now.Name + "\n" + string.Join("\n", now.Text.Replace("\r", "").Split('\n').Where(l => !Regex.IsMatch(l, @"^\s*(이름|영어 이름|찾는 말)\s*[:：]")))); };
        import.Click += (o, e) =>
        {
            using (var d = new OpenFileDialog { Title = "번역보조 파일 가져오기", Filter = "번역보조 파일 (*.txt)|*.txt|모든 파일|*.*", Multiselect = true })
                if (d.ShowDialog(FindForm()) == DialogResult.OK) Import(d.FileNames);
        };
        more.Click += (o, e) =>
        {
            Flush(); string id = now == null ? null : now.Id;
            using (var d = new LibraryForm(s)) { d.ShowDialog(FindForm()); if (d.Last != null) id = d.Last.Id; }
            Fill(Packs.All.FirstOrDefault(p => p.Id == id));
        };
        export.Click += (o, e) =>
        {
            Flush(); if (now == null) return;
            using (var d = new SaveFileDialog { Title = "번역보조 파일 내보내기", Filter = "번역보조 파일 (*.txt)|*.txt", FileName = Path.GetFileName(now.Basic ? now.Name.Replace("·", " ") + ".txt" : now.FilePath) })
                if (d.ShowDialog(FindForm()) == DialogResult.OK)
                    try { File.WriteAllText(d.FileName, now.Text.Replace("\r", "").Replace("\n", "\r\n"), new UTF8Encoding(true)); Say("내보냈습니다. 받은 사람은 [가져오기]로 넣으면 됩니다."); }
                    catch (IOException x) { Say("내보내지 못했습니다. " + x.Message); } catch (UnauthorizedAccessException) { Say("그 폴더에는 저장할 수 없습니다. 다른 곳을 골라 주세요."); }
        };
        remove.Click += (o, e) =>
        {
            if (now == null || now.Basic || MessageBox.Show(FindForm(), "'" + now.Name + "' 묶음을 삭제할까요?\n낱말 " + now.Count + "개가 함께 지워지고, 되돌릴 수 없습니다.", "번역보조", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            typing.Stop(); pending = null; string gone = now.Name;
            bool ok = Packs.Delete(now); if (ok) now = null;
            Fill(now); Say(ok ? "'" + gone + "' 묶음을 삭제했습니다." : "파일을 지우지 못했습니다. 다른 프로그램에서 열려 있는지 확인해 주세요.");
        };
        folder.Click += (o, e) => { try { Directory.CreateDirectory(Packs.Dir); Process.Start(Packs.Dir); } catch (Exception) { Say("폴더를 열지 못했습니다."); } };
        langs.SelectedIndexChanged += (o, e) =>
        {
            if (langs.SelectedIndex <= 0) return;
            string line = "[" + langs.SelectedItem + "]"; langs.SelectedIndex = 0;
            int at = editor.Text.IndexOf(line);
            if (at < 0) { editor.AppendText((editor.Text.Length == 0 || editor.Text.EndsWith("\n") ? "" : "\r\n") + "\r\n" + line + "\r\n"); at = editor.TextLength; } else at += line.Length;
            editor.Focus(); editor.Select(at, 0); editor.ScrollToCaret();
        };
        list.ItemSelectionChanged += (o, e) => { if (!filling && e.IsSelected) { Flush(); Show((Pack)e.Item.Tag); } };
        list.ItemCheck += (o, e) =>
        {
            if (filling || e.NewValue != CheckState.Checked || ((Pack)list.Items[e.Index].Tag).On || !Packs.Full) return;
            e.NewValue = e.CurrentValue; Say("묶음은 한꺼번에 " + Packs.MaxOn + "개까지 켤 수 있습니다. 쓰지 않는 묶음을 먼저 꺼 주세요.");
        };
        list.ItemChecked += (o, e) =>
        {
            if (filling) return;
            var p = (Pack)e.Item.Tag; if (p.On == e.Item.Checked) return;
            bool ok = Packs.Turn(p, e.Item.Checked);
            Say("'" + p.Name + "'을(를) " + (p.On ? "켰습니다." : "껐습니다.") + (ok ? " 바로 적용됩니다." : " 하지만 저장하지 못해 앱을 다시 켜면 돌아갑니다."));
        };
        editor.TextChanged += (o, e) => { if (filling || now == null || now.Basic) return; pending = editor.Text; typing.Stop(); typing.Start(); };
        editor.KeyDown += (o, e) => { if (e.Control && e.KeyCode == Keys.A) { editor.SelectAll(); e.SuppressKeyPress = true; } };
        typing.Tick += (o, e) => Flush();
        VisibleChanged += (o, e) => { if (!Visible) Flush(); };
        Fill(null);
    }

    public override void Open()
    {
        Flush(); string id = now == null ? null : now.Id;
        Packs.Load();   // 폴더에서 직접 고친 파일도 반영한다
        Fill(Packs.All.FirstOrDefault(p => p.Id == id));
    }

    void Say(string text) { note.ForeColor = Grey; note.Text = text; }

    void New(string text)
    {
        Flush(); var p = Packs.Create(text);
        if (p == null) { Say("앱 폴더에 저장하지 못했습니다. 폴더에 쓸 수 있는지 확인해 주세요."); return; }
        Fill(p); Say((p.On ? "만들었습니다. " : "만들었습니다. " + Packs.Limit + " ") + "고치면 저절로 저장됩니다. '이름:' 줄에서 이름을 바꿀 수 있습니다.");
        editor.Focus(); editor.Select(editor.TextLength, 0);
    }

    public void Import(string[] files)
    {
        Flush(); Pack last = null; int count = 0, off = 0; var bad = new List<string>();
        foreach (var f in files)
            try { last = Packs.Import(f); count++; if (!last.On) off++; }
            catch (Exception x) { if (!(x is IOException || x is InvalidDataException || x is UnauthorizedAccessException)) throw; bad.Add(Path.GetFileName(f) + ": " + x.Message); }
        if (last != null) Fill(last);
        Say((count > 0 ? count + (off == 0 ? "개를 가져와 켰습니다. " : "개를 가져왔습니다. " + Packs.Limit + " ") : "") + string.Join("\n", bad.Take(2)));
    }

    void Fill(Pack select)
    {
        filling = true; list.BeginUpdate(); list.Items.Clear();
        foreach (var p in Packs.All) list.Items.Add(new ListViewItem(new[] { p.Name, p.Count.ToString(), p.Basic ? "기본" : p.From != null ? "받음" : "내 것" }) { Tag = p, Checked = p.On });
        list.EndUpdate();
        var item = list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag == select) ?? list.Items.Cast<ListViewItem>().FirstOrDefault();
        if (item != null) { item.Selected = item.Focused = true; item.EnsureVisible(); }
        filling = false;
        Show(item == null ? null : (Pack)item.Tag);
    }

    void Show(Pack p)
    {
        filling = true; now = p; pending = null; typing.Stop();
        head.Text = p == null ? "" : p.Name; editor.Text = p == null ? "" : p.Text.Replace("\r", "").Replace("\n", "\r\n");
        editor.ReadOnly = p == null || p.Basic; editor.BackColor = Color.White;
        langs.Visible = p != null && !p.Basic; copy.Visible = p != null && p.Basic; export.Enabled = p != null; remove.Enabled = p != null && !p.Basic;
        filling = false; Status(false);
    }

    void Status(bool saved)
    {
        if (now == null) { Say("[새로 만들기]를 누르거나, 받은 파일을 [가져오기]로 넣거나, [더 받기]에서 골라 받으세요."); return; }
        if (now.Problems.Count > 0) { note.ForeColor = Color.FromArgb(197, 57, 41); note.Text = string.Join("\n", now.Problems.Take(2)) + (now.Problems.Count > 2 ? "  외 " + (now.Problems.Count - 2) + "줄" : ""); return; }
        if (now.Basic) { Say((now.Note.Length > 0 ? now.Note + ". " : "") + "앱에 든 묶음이라 업데이트할 때 바뀝니다. 고치려면 복사해서 쓰세요."); return; }
        string off = now.Target != cfg.Target ? " 지금은 " + Languages.Get(cfg.Target).Name + "로 번역하고 있어 쓰이지 않습니다." : "";
        var unused = now.Terms.Select(t => t.Lang).Distinct().Where(c => !cfg.IsOn(c)).ToList();
        if (off.Length == 0 && unused.Count > 0 && unused.Count == now.Terms.Select(t => t.Lang).Distinct().Count()) off = " " + Languages.Get(unused[0]).Name + "가 꺼져 있습니다. 설정에서 켜야 쓰입니다.";
        Say((saved ? "저장했습니다. " : "") + "낱말 " + now.Count + "개." + off);
    }

    // 고친 내용을 파일에 쓴다.
    void Flush()
    {
        typing.Stop(); if (pending == null || now == null) return;
        string text = pending; pending = null; int i = Packs.All.IndexOf(now);
        if (i < 0) return;
        if (!Packs.Save(now, text)) { Say("저장하지 못했습니다. 폴더에 쓸 수 있는지 확인해 주세요."); return; }
        now = Packs.All[i];
        if (IsDisposed || Disposing) return;
        var item = list.Items.Cast<ListViewItem>().FirstOrDefault(x => ((Pack)x.Tag).Id == now.Id);
        if (item != null) { item.Tag = now; item.SubItems[0].Text = now.Name; item.SubItems[1].Text = now.Count.ToString(); }
        head.Text = now.Name; Status(true);
    }

    protected override void Dispose(bool disposing) { if (disposing) { Flush(); typing.Dispose(); } base.Dispose(disposing); }
}

class HistoryPage : Page
{
    readonly Settings cfg;
    readonly FlowLayoutPanel tabs; readonly Button auto, edited, remove, cancel, kill, copy; readonly CheckBox keep, all;
    readonly TextBox find, detail; readonly ListView list; readonly Label note;
    string group = "en"; bool showEdited, deleting, filling;

    static string Group(string code) { return code.StartsWith("zh") ? "zh" : code; }
    static string TabName(string group) { return group == "zh" ? "중국어" : Languages.Get(group).Name; }

    public HistoryPage(Settings cfg, float scale, Action<bool> keepChanged) : base(scale)
    {
        this.cfg = cfg;
        L("번역 기록", F(16, true), Ink, 20, 14, 200, 26);
        keep = new CheckBox { Text = "번역 기록 남기기", Checked = cfg.KeepHistory, Bounds = new Rectangle(S(230), S(15), S(160), S(24)) };
        keep.CheckedChanged += (o, e) => { cfg.KeepHistory = keep.Checked; keepChanged(keep.Checked); };
        Controls.Add(keep);
        L("이 PC에만 저장됩니다.", F(12), Grey, 392, 18, 200, 18);
        L("찾기", F(12), Grey, 664, 18, 34, 18);
        find = new TextBox { Bounds = new Rectangle(S(700), S(14), S(240), S(26)), AccessibleName = "기록 찾기" };
        find.TextChanged += (o, e) => Fill(); Controls.Add(find);
        tabs = new FlowLayoutPanel { Bounds = new Rectangle(S(20), S(48), S(920), S(38)), AutoScroll = true, AccessibleName = "언어 탭" }; Controls.Add(tabs);
        auto = B("자동번역", false, 20, 90, 120, 32); edited = B("수정번역", false, 139, 90, 120, 32);
        auto.Click += (o, e) => { showEdited = false; Fill(); }; edited.Click += (o, e) => { showEdited = true; Fill(); };
        remove = B("번역 기록 삭제하기", false, 780, 90, 160, 32);
        all = new CheckBox { Text = "전체 선택", Bounds = new Rectangle(S(500), S(94), S(100), S(24)), Visible = false }; Controls.Add(all);
        kill = B("선택한 기록 삭제", true, 610, 90, 200, 32); cancel = B("취소", false, 820, 90, 120, 32); kill.Visible = cancel.Visible = false;
        list = Table("기록 목록", 20, 130, 920, 300, "시각", 120, "원문", 385, "번역", 385);
        detail = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.FromArgb(249, 250, 251), BorderStyle = BorderStyle.FixedSingle, Bounds = new Rectangle(S(20), S(438), S(920), S(124)), AccessibleName = "기록 내용" }; Controls.Add(detail);
        note = L("", F(12), Grey, 20, 576, 600, 20); copy = B("번역 복사", false, 820, 568, 120, 34);

        remove.Click += (o, e) => Mode(true); cancel.Click += (o, e) => Mode(false); kill.Click += (o, e) => Kill();
        all.CheckedChanged += (o, e) => { if (filling) return; filling = true; list.BeginUpdate(); foreach (ListViewItem i in list.Items) i.Checked = all.Checked; list.EndUpdate(); filling = false; Count(); };
        list.ItemChecked += (o, e) => { if (filling) return; filling = true; all.Checked = list.Items.Count > 0 && list.CheckedItems.Count == list.Items.Count; filling = false; Count(); };
        list.SelectedIndexChanged += (o, e) => ShowDetail();
        copy.Click += (o, e) => { var r = Chosen; if (r != null) try { Clipboard.SetText(r.Target); note.Text = "번역을 복사했습니다."; } catch (ExternalException) { } };
    }

    Record Chosen { get { return list.SelectedItems.Count == 0 ? null : (Record)list.SelectedItems[0].Tag; } }

    public override void Open()
    {
        var newest = History.All.LastOrDefault();
        if (newest != null && !History.All.Any(r => Group(r.Lang) == group)) group = Group(newest.Lang);
        Fill();
    }

    void Mark(Button b, bool on) { b.BackColor = on ? Color.FromArgb(232, 240, 254) : Color.White; b.ForeColor = on ? Blue : Ink; b.FlatAppearance.BorderColor = on ? Blue : Color.FromArgb(200, 204, 209); }

    void Fill()
    {
        // 켜 둔 언어와 기록이 있는 언어만 탭으로 보여준다.
        var groups = Languages.All.Where(l => (l.Code != cfg.Target && cfg.IsOn(l.Code)) || History.All.Any(r => r.Lang == l.Code)).Select(l => Group(l.Code)).Distinct().ToList();
        if (groups.Count > 0 && !groups.Contains(group)) group = groups[0];
        if (!tabs.Controls.Cast<Control>().Select(c => (string)c.Tag).SequenceEqual(groups))
        {
            foreach (var c in tabs.Controls.Cast<Control>().ToList()) c.Dispose();
            foreach (var g in groups)
            {
                string mine = g;
                var b = new Button { Text = TabName(g), Tag = g, FlatStyle = FlatStyle.Flat, AutoSize = true, MinimumSize = new Size(S(76), S(30)), Margin = new Padding(0, 0, S(6), S(4)) };
                b.Click += (o, e) => { group = mine; Fill(); }; tabs.Controls.Add(b);
            }
        }
        foreach (Button b in tabs.Controls) Mark(b, (string)b.Tag == group);
        Mark(auto, !showEdited); Mark(edited, showEdited);

        string want = find.Text.Trim();
        var rows = History.All.Where(r => Group(r.Lang) == group && r.Edited == showEdited && (want.Length == 0 || r.Source.IndexOf(want, StringComparison.CurrentCultureIgnoreCase) >= 0 || r.Target.IndexOf(want, StringComparison.CurrentCultureIgnoreCase) >= 0)).Reverse();
        filling = true;
        list.BeginUpdate(); list.Items.Clear();
        list.Items.AddRange(rows.Select(r => new ListViewItem(new[] { r.At.ToString("MM/dd HH:mm"), OneLine(r.Source), OneLine(r.Target) }) { Tag = r }).ToArray());
        list.EndUpdate(); all.Checked = false;
        filling = false;
        Count(); ShowDetail();
    }

    void Mode(bool on)
    {
        deleting = on;
        filling = true; list.CheckBoxes = on; filling = false;
        remove.Visible = !on; all.Visible = kill.Visible = cancel.Visible = on;
        Fill();
    }

    void Count()
    {
        int n = deleting ? list.CheckedItems.Count : 0;
        kill.Text = n == 0 ? "선택한 기록 삭제" : "선택한 기록 삭제 (" + n + ")"; kill.Enabled = n > 0;
        remove.Enabled = list.Items.Count > 0;
        note.Text = list.Items.Count > 0 ? TabName(group) + " " + (showEdited ? "수정번역 " : "자동번역 ") + list.Items.Count + "개"
            : find.Text.Trim().Length > 0 ? "찾는 말이 든 기록이 없습니다." : showEdited ? "화면 아래 번역 창에서 원문이나 번역을 고치면 여기에 쌓입니다." : "아직 번역한 기록이 없습니다.";
    }

    void ShowDetail()
    {
        var r = Chosen; copy.Enabled = r != null;
        detail.Text = r == null ? "" : ("[원문]\n" + r.Source + "\n\n[번역]\n" + r.Target + (r.Before.Length > 0 ? "\n\n[고치기 전]\n" + r.Before : "")).Replace("\n", "\r\n");
    }

    void Kill()
    {
        var gone = list.CheckedItems.Cast<ListViewItem>().Select(i => (Record)i.Tag).ToList();
        if (gone.Count == 0 || MessageBox.Show(FindForm(), "선택한 기록 " + gone.Count + "개를 삭제할까요? 되돌릴 수 없습니다.", "번역 기록", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        History.Remove(gone); Mode(false); note.Text = gone.Count + "개를 삭제했습니다.";
    }
}

// 창이 어느 프로그램 것인지 알아낸다.
static class Apps
{
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    static uint lastPid; static string lastFile = "";

    public static string FileOf(uint pid)
    {
        IntPtr p = OpenProcess(0x1000, false, pid);   // 관리자 권한 프로그램도 이름은 알 수 있다
        if (p == IntPtr.Zero) return "";
        try { var b = new StringBuilder(1024); int n = b.Capacity; return QueryFullProcessImageName(p, 0, b, ref n) ? b.ToString() : ""; }
        finally { CloseHandle(p); }
    }

    public static string NameAt(Point p)
    {
        uint pid; GetWindowThreadProcessId(Native.WindowFromPoint(p), out pid);
        if (pid != lastPid) { lastPid = pid; lastFile = pid == 0 ? "" : Path.GetFileName(FileOf(pid)).ToLowerInvariant(); }
        return lastFile;
    }

    public static string Title(string file)
    {
        try { string d = FileVersionInfo.GetVersionInfo(file).FileDescription; if (!string.IsNullOrWhiteSpace(d)) return d.Trim(); } catch (Exception) { }
        return Path.GetFileNameWithoutExtension(file);
    }
}

class SkipPage : Page
{
    readonly Settings cfg; readonly Action changed; readonly ListView list; readonly Label note;
    readonly Dictionary<string, string> names = new Dictionary<string, string>();
    bool filling;

    public SkipPage(Settings cfg, float scale, Action changed) : base(scale)
    {
        this.cfg = cfg; this.changed = changed;
        L("번역하지 않을 앱", F(16, true), Ink, 20, 14, 300, 26);
        L("체크한 앱 위에서는 글자를 읽지도, 번역하지도 않습니다. 영역을 직접 끌어서 번역하는 것은 됩니다.", F(12), Grey, 20, 42, 900, 18);
        list = Table("앱 목록", 20, 72, 920, 482, "앱", 560, "실행 파일", 330); list.CheckBoxes = true;
        note = L("", F(12), Grey, 20, 574, 480, 20);
        var add = B("파일에서 찾기…", false, 660, 566, 140, 34); var again = B("새로 고침", false, 810, 566, 130, 34);
        again.Click += (o, e) => Open();
        add.Click += (o, e) =>
        {
            using (var d = new OpenFileDialog { Filter = "프로그램 (*.exe)|*.exe", Title = "번역하지 않을 앱 고르기" })
                if (d.ShowDialog(FindForm()) == DialogResult.OK) { string k = Path.GetFileName(d.FileName).ToLowerInvariant(); names[k] = Apps.Title(d.FileName); cfg.Skip.Add(k); changed(); Open(); }
        };
        list.ItemChecked += (o, e) =>
        {
            if (filling) return;
            string k = (string)e.Item.Tag;
            if (e.Item.Checked) cfg.Skip.Add(k); else cfg.Skip.Remove(k);
            changed(); Count();
        };
    }

    void Count() { note.Text = cfg.Skip.Count == 0 ? "지금 열려 있는 앱이 보입니다. 체크하면 바로 적용됩니다." : cfg.Skip.Count + "개 앱에서 번역하지 않습니다."; }

    public override void Open()
    {
        uint me = (uint)Process.GetCurrentProcess().Id;
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero || (uint)p.Id == me) continue;
                    string f = Apps.FileOf((uint)p.Id), k = Path.GetFileName(f).ToLowerInvariant();
                    if (k.Length > 0 && !names.ContainsKey(k)) names[k] = Apps.Title(f);
                }
                catch (InvalidOperationException) { }   // 그사이 꺼진 프로그램
        filling = true;
        list.BeginUpdate(); list.Items.Clear();
        foreach (var k in names.Keys.Union(cfg.Skip).OrderBy(k => cfg.Skip.Contains(k) ? 0 : 1).ThenBy(k => names.ContainsKey(k) ? names[k] : k, StringComparer.CurrentCulture))
            list.Items.Add(new ListViewItem(new[] { names.ContainsKey(k) ? names[k] : Path.GetFileNameWithoutExtension(k), k }) { Tag = k, Checked = cfg.Skip.Contains(k) });
        list.EndUpdate(); filling = false; Count();
    }
}
