// 설정 창. 왼쪽: 번역 모델과 언어 목록, 오른쪽: 모델 설명과 표시 방식.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

// 표시 방식을 작은 화면 그림으로 보여주는 선택 단추
class ModeCard : RadioButton
{
    public readonly string Mode, About;
    readonly string title; readonly float s;

    public ModeCard(string mode, string title, string about, float s)
    {
        Mode = mode; this.title = title; About = about; this.s = s;
        AccessibleName = title; AccessibleDescription = about;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    int S(float v) { return (int)(v * s); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var blue = Color.FromArgb(26, 115, 232);
        g.Clear(Checked ? Color.FromArgb(232, 240, 254) : Color.White);
        using (var p = new Pen(Checked ? blue : Color.FromArgb(200, 204, 209), S(Checked ? 2 : 1)))
        { p.Alignment = System.Drawing.Drawing2D.PenAlignment.Inset; g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }

        var scr = new Rectangle(S(8), S(8), Width - S(16), S(66));
        using (var bg = new SolidBrush(Color.FromArgb(218, 232, 214))) g.FillRectangle(bg, scr);
        using (var line = new SolidBrush(Color.FromArgb(120, 130, 125)))
        using (var dark = new SolidBrush(Color.FromArgb(32, 33, 36)))
        using (var white = new SolidBrush(Color.White))
        using (var tb = new SolidBrush(Color.FromArgb(240, 243, 240)))
        {
            g.FillRectangle(line, scr.Left + S(10), scr.Top + S(10), S(48), S(4));
            g.FillRectangle(line, scr.Left + S(10), scr.Top + S(17), S(34), S(4));
            g.FillRectangle(tb, scr.Left, scr.Bottom - S(8), scr.Width, S(8));
            var box = Mode == "bar" ? new Rectangle(scr.Left + scr.Width / 2 - S(32), scr.Bottom - S(20), S(64), S(16))
                : Mode == "bubble" ? new Rectangle(scr.Left + S(10), scr.Top + S(25), S(52), S(16))
                : new Rectangle(scr.Right - S(54), scr.Top + S(8), S(48), S(30));
            g.FillRectangle(dark, box);
            g.FillRectangle(white, box.Left + S(6), box.Top + S(6), box.Width - S(16), S(3));
        }
        using (var tf = new Font("Malgun Gothic", 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            TextRenderer.DrawText(g, title, tf, new Rectangle(S(2), S(76), Width - S(4), Height - S(78)), Color.FromArgb(32, 33, 36), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(S(4), S(4), Width - S(8), Height - S(8)));
    }
}

class SettingsForm : Form
{
    class Row { public Lang Lang; public CheckBox Use, Auto; public Label State; public ComboBox Model; }

    readonly Settings draft;
    Settings applied;             // 마지막으로 저장한 상태
    readonly float s;
    readonly Action stopEngines;
    readonly List<Row> rows = new List<Row>();
    readonly List<ModeCard> cards = new List<ModeCard>();
    readonly Label[] modelState = new Label[ModelInfo.All.Length];
    readonly ComboBox read = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "인식 방식" };
    readonly List<string> readCodes = new List<string>();
    readonly Label dirLabel = new Label(), modeAbout = new Label(), note = new Label();
    readonly Button save, go;
    readonly DelayBox delay;
    readonly Label delayText;
    readonly ProgressBar bar = new ProgressBar { Maximum = 1000, Visible = false };
    bool filling, installing;
    public static string TestInstaller;   // 시험용: 진짜 설치 대신 실행할 파일

    static readonly Color Blue = Color.FromArgb(26, 115, 232), Ink = Color.FromArgb(32, 33, 36), Grey = Color.FromArgb(95, 99, 104);

    public event Action<Settings> Saved;
    public event Action<string> ModeChosen;
    public event Action Started;
    public event Action UpdateAsked;

    int S(float v) { return (int)(v * s); }
    Font F(float size, bool bold = false) { return new Font("Malgun Gothic", size * s, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
    Label L(string text, Font f, Color c, float x, float y, float w, float h) { return new Label { Text = text, Font = f, ForeColor = c, Bounds = new Rectangle(S(x), S(y), S(w), S(h)) }; }
    Button B(string text, bool main, float x, float y, float w, float h)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(S(x), S(y), S(w), S(h)), BackColor = main ? Blue : Color.White, ForeColor = main ? Color.White : Ink };
        b.FlatAppearance.BorderColor = main ? Blue : Color.FromArgb(200, 204, 209);
        return b;
    }

    readonly List<Button> tabButtons = new List<Button>();
    readonly List<Page> pages = new List<Page>();

    void AddTab(string name, Page page)
    {
        int i = pages.Count;
        var b = new Button { Text = name, FlatStyle = FlatStyle.Flat, Font = F(14, true), Bounds = new Rectangle(S(12 + i * 150), 0, S(146), S(39)), BackColor = Color.White };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 243, 244);
        b.Paint += (o, e) => { if (pages[i].Visible) using (var br = new SolidBrush(Blue)) e.Graphics.FillRectangle(br, S(16), b.Height - S(3), b.Width - S(32), S(3)); };
        b.Click += (o, e) => OpenTab(i);
        page.Location = new Point(0, S(40)); page.Visible = false;
        pages.Add(page); tabButtons.Add(b); Controls.Add(b); Controls.Add(page);
    }

    public void OpenTab(int n)
    {
        for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == n; tabButtons[i].ForeColor = i == n ? Blue : Grey; tabButtons[i].Invalidate(); }
        AcceptButton = n == 0 ? go : null;   // 다른 탭에서 Enter를 눌러도 창이 닫히지 않게 한다
        pages[n].Open();
    }

    public SettingsForm(Settings cfg, Icon icon, Action stopEngines)
    {
        draft = cfg.Copy(); applied = cfg.Copy(); this.stopEngines = stopEngines;
        s = Native.ScaleAt(Cursor.Position);
        Text = "마우스 번역기 설정"; Icon = icon;
        AutoScaleMode = AutoScaleMode.None; BackColor = Color.White; Font = F(13);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(960), S(660));
        var main = new Page(s);
        Font head = F(16, true), bold = F(14, true), small = F(12);

        // ---- 왼쪽 위: 모델 ----
        main.Controls.Add(L("번역 모델", head, Ink, 20, 14, 300, 26));
        for (int i = 0; i < ModelInfo.All.Length; i++)
        {
            var m = ModelInfo.All[i]; int y = 48 + i * 48;
            var box = new Panel { Bounds = new Rectangle(S(20), S(y), S(520), S(42)), BackColor = Color.FromArgb(246, 248, 250) };
            box.Controls.Add(L(m.Name, bold, Ink, 12, 3, 260, 20));
            box.Controls.Add(L(m.Maker + " · 파일 " + SetupForm.Mb(m.Size) + " · 메모리 " + m.Memory, small, Grey, 12, 22, 300, 18));
            modelState[i] = L("", F(13, true), Grey, 390, 11, 120, 20); modelState[i].TextAlign = ContentAlignment.MiddleRight;
            box.Controls.Add(modelState[i]); main.Controls.Add(box);
        }
        dirLabel.Font = small; dirLabel.ForeColor = Grey; dirLabel.AutoEllipsis = true; dirLabel.Bounds = new Rectangle(S(20), S(150), S(370), S(20));
        var manage = B("내려받기·위치 변경…", false, 396, 144, 144, 28); manage.Font = small;
        manage.Click += (o, e) => Manage();
        main.Controls.Add(dirLabel); main.Controls.Add(manage);

        // ---- 왼쪽 아래: 언어 ----
        main.Controls.Add(L("읽을 언어", head, Ink, 20, 184, 300, 26));
        main.Controls.Add(L("'자동'을 체크한 언어는 저절로 알아봅니다. 색은 여러 언어가 섞였을 때 번역본에 쓰입니다.", small, Grey, 20, 212, 520, 18));
        read.Bounds = new Rectangle(S(330), S(182), S(210), S(26));
        read.SelectedIndexChanged += (o, e) => { if (filling) return; draft.Read = readCodes[read.SelectedIndex]; Fill(); };
        main.Controls.Add(read);
        main.Controls.Add(L("한국어 또는 러시아어의 언어 인식은 비교적 정확하지 않습니다.", small, Grey, 20, 537, 520, 18));
        var list = new Panel { AutoScroll = true, BorderStyle = BorderStyle.FixedSingle, Bounds = new Rectangle(S(20), S(234), S(520), S(298)), AccessibleName = "언어 목록" };
        int top = 0;
        foreach (var lang in Languages.All.Where(l => l.Code != cfg.Target))
        {
            var r = new Row { Lang = lang };
            var line = new Panel { Bounds = new Rectangle(0, top, S(496), S(38)), BackColor = rows.Count % 2 == 0 ? Color.White : Color.FromArgb(249, 250, 251) };
            r.Use = new CheckBox { Text = lang.Name, AutoCheck = false, Font = F(14), Bounds = new Rectangle(S(12), S(7), S(132), S(24)) };
            r.State = L("", small, Grey, 146, 10, 112, 18);
            r.Auto = new CheckBox { Text = "자동", Font = small, Bounds = new Rectangle(S(258), S(7), S(54), S(24)), AccessibleName = lang.Name + " 자동 인식" };
            r.Auto.CheckedChanged += (o, e) => { if (filling) return; if (r.Auto.Checked) draft.NotAuto.Remove(r.Lang.Code); else draft.NotAuto.Add(r.Lang.Code); };
            r.Model = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(S(314), S(6), S(142), S(26)), AccessibleName = lang.Name + " 번역 모델" };
            foreach (var m in ModelInfo.All) r.Model.Items.Add(m.Name);
            r.Use.Click += async (o, e) => await Flip(r);
            r.Model.SelectedIndexChanged += (o, e) => { if (!filling) PickModel(r); };
            // 목록을 굴리다가 모델이 바뀌지 않게 휠은 목록으로 넘긴다.
            r.Model.MouseWheel += (o, e) => { ((HandledMouseEventArgs)e).Handled = true; list.AutoScrollPosition = new Point(0, -list.AutoScrollPosition.Y - e.Delta / 2); };
            line.Controls.AddRange(new Control[] { r.Use, r.State, r.Auto, r.Model, Swatch(lang.Code, lang.Name) });
            list.Controls.Add(line); rows.Add(r); top += S(38);
        }
        // 번역할 언어도 섞인 글에서는 색으로 나뉠 수 있다.
        var own = new Panel { Bounds = new Rectangle(0, top, S(496), S(38)), BackColor = Color.FromArgb(249, 250, 251) };
        own.Controls.Add(L(Languages.Get(cfg.Target).Name + " (번역할 언어)", F(14), Ink, 12, 8, 260, 22)); own.Controls.Add(Swatch(cfg.Target, Languages.Get(cfg.Target).Name));
        list.Controls.Add(own);
        main.Controls.Add(list);

        // ---- 오른쪽 위: 모델 설명 ----
        main.Controls.Add(L("모델 설명", head, Ink, 570, 14, 370, 26));
        for (int i = 0; i < ModelInfo.All.Length; i++)
        {
            main.Controls.Add(L(ModelInfo.All[i].Name, bold, Blue, 570, 46 + i * 72, 370, 20));
            main.Controls.Add(L(ModelInfo.All[i].About, Font, Ink, 570, 66 + i * 72, 370, 46));
        }
        main.Controls.Add(L("두 모델을 함께 쓰면 메모리도 둘 다 차지합니다. 번역은 이 PC 안에서 처리되고, 화면 글자는 밖으로 나가지 않습니다.", small, Grey, 570, 192, 370, 36));

        // ---- 오른쪽 아래: 표시 방식 ----
        main.Controls.Add(L("번역을 보여줄 곳", head, Ink, 570, 246, 370, 26));
        cards.Add(new ModeCard("bar", "화면 아래", "보통 가운데에 뜨고, 읽는 글을 가릴 것 같으면 왼쪽이나 오른쪽으로 비켜서 뜹니다. 번역 창에서 단어 뜻을 보거나 글을 고칠 수 있습니다.", s));
        cards.Add(new ModeCard("bubble", "마우스 옆", "마우스를 잠깐 멈추면 글자 바로 아래에 번역 상자가 뜹니다.", s));
        cards.Add(new ModeCard("pinned", "팝업창을\n상시로 띄우기", "번역 창이 늘 떠 있습니다. 지금 뜬 창을 마우스로 끌어 원하는 곳에 두세요. 오른쪽 아래 모서리를 끌면 크기도 바뀝니다. 자리는 저절로 기억합니다.", s));
        delay = new DelayBox(draft.BarDelay, F(14, true), s) { Location = new Point(S(570), S(410)) };
        delay.Changed += v => draft.BarDelay = v;
        delayText = L("멈추면 화면 아래에서 번역이 올라옵니다.", Font, Ink, 645, 412, 295, 20);
        main.Controls.Add(delay); main.Controls.Add(delayText);
        for (int i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            c.Bounds = new Rectangle(S(570 + i * 125), S(280), S(118), S(122));
            c.Checked = c.Mode == draft.Mode;
            c.CheckedChanged += (o, e) => { if (!c.Checked) return; draft.Mode = c.Mode; ShowAbout(c); if (ModeChosen != null) ModeChosen(c.Mode); };
            if (c.Checked) ShowAbout(c);
            main.Controls.Add(c);
        }
        modeAbout.ForeColor = Ink;
        main.Controls.Add(modeAbout);

        var boot = new CheckBox { Text = "컴퓨터 부팅과 동시에 실행", Checked = AutoStart.On, Bounds = new Rectangle(S(570), S(496), S(250), S(22)) };
        boot.CheckedChanged += (o, e) =>
        {
            bool ok = AutoStart.Set(boot.Checked);
            Say(!ok ? "자동 실행을 바꾸지 못했습니다." : boot.Checked ? "컴퓨터를 켜면 이 창 없이 바로 번역이 켜집니다." : "컴퓨터를 켤 때 함께 실행하지 않습니다.");
        };
        main.Controls.Add(boot);
        main.Controls.Add(Now("번역 창을 녹화·화면 공유·캡처에 보이기", draft.InCapture, 519, 370, (c, v) => c.InCapture = v, v => v ? "이제 번역 창이 화면 공유, 녹화, 스크린샷에 함께 나옵니다." : "번역 창이 화면 공유, 녹화, 스크린샷에 나오지 않습니다."));
        main.Controls.Add(Now("관리자 권한 게임에서도 쓰기 (시작할 때 확인 창)", draft.AsAdmin, 542, 370, (c, v) => c.AsAdmin = v, v => !v ? "다음에 켤 때부터 일반 권한으로 시작합니다." : Admin.Me ? "지금 관리자 권한으로 켜져 있습니다." : "시작을 누르면 Windows 확인 창이 뜹니다. [예]를 누르면 관리자 권한으로 켜집니다."));
        var keys = B("단축키…", false, 836, 494, 104, 25); keys.AccessibleName = "단축키";
        keys.Click += (o, e) =>
        {
            using (var f = new HotkeyForm(draft.Keys, s, icon))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                draft.Keys = f.Result; applied.Keys = f.Result;
                if (Saved != null) Saved(applied.Copy());
                Say("단축키를 저장했습니다.");
            }
        };
        main.Controls.Add(keys);
        note.Font = small; note.ForeColor = Grey; note.TextAlign = ContentAlignment.MiddleLeft; note.Bounds = new Rectangle(S(20), S(566), S(650), S(34)); bar.Bounds = new Rectangle(S(20), S(601), S(650), S(8));
        save = B("저장", false, 690, 570, 110, 36); go = B("시작", true, 810, 570, 130, 36);
        save.Click += (o, e) => { if (Apply()) Say("저장했습니다. 시작을 누르면 이 창이 사라지고 번역이 켜집니다."); };
        go.Click += (o, e) => { if (Apply() && Started != null) Started(); };
        main.Controls.AddRange(new Control[] { note, bar, save, go });
        
        // ---- 위쪽 탭 ----
        AddTab("설정", main);
        AddTab("번역보조", new PackPage(draft, s, on => { applied.Suggest = on; if (Saved != null) Saved(applied.Copy()); }));
        AddTab("번역 기록", new HistoryPage(draft, s, on => { applied.KeepHistory = on; if (Saved != null) Saved(applied.Copy()); }));
        AddTab("번역하지 않을 앱", new SkipPage(draft, s, () => { applied.Skip = new HashSet<string>(draft.Skip); if (Saved != null) Saved(applied.Copy()); }));
        Controls.Add(new Panel { BackColor = Color.FromArgb(218, 220, 224), Bounds = new Rectangle(0, S(39), S(960), 1) });
        var update = new LinkLabel { Text = "버전 " + Installed.Version + " · 업데이트 확인", Font = small, TextAlign = ContentAlignment.MiddleRight, BackColor = Color.White, LinkColor = Blue, LinkBehavior = LinkBehavior.HoverUnderline, Bounds = new Rectangle(S(740), S(8), S(200), S(24)) };
        update.LinkArea = new LinkArea(update.Text.IndexOf("업데이트"), "업데이트 확인".Length);
        update.LinkClicked += (o, e) => { if (installing) Say("언어를 설치하는 중입니다. 끝난 뒤에 확인해 주세요."); else if (UpdateAsked != null) UpdateAsked(); };
        Controls.Add(update);
        OpenTab(0);
        FormClosing += (o, e) => { if (installing) { e.Cancel = e.CloseReason == CloseReason.UserClosing; Say("언어를 설치하는 중입니다. 끝나면 닫을 수 있습니다."); } };
        Shown += (o, e) => Activate();
        Fill();
    }

    // 섞인 글의 번역본에 쓸 색. 누르면 고른다.
    Button Swatch(string code, string name)
    {
        var b = new Button { FlatStyle = FlatStyle.Flat, BackColor = draft.ColorOf(code), Bounds = new Rectangle(S(464), S(8), S(22), S(22)), AccessibleName = name + " 색", Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = Color.FromArgb(154, 160, 166);
        b.Click += (o, e) =>
        {
            using (var d = new ColorDialog { Color = b.BackColor, FullOpen = true })
                if (d.ShowDialog(this) == DialogResult.OK) { b.BackColor = d.Color; draft.Colors[code] = Color.FromArgb(255, d.Color); Say(name + " 색을 골랐습니다. 저장을 누르면 적용됩니다."); }
        };
        return b;
    }

    public void PinnedMoved(Rectangle r) { draft.Pinned = r; }

    // 시간 조절 칸은 화면 아래 방식일 때만 보인다.
    void ShowAbout(ModeCard c)
    {
        bool d = c.Mode == "bar";
        delay.Visible = delayText.Visible = d;
        modeAbout.Text = c.About; modeAbout.Bounds = new Rectangle(S(570), S(d ? 437 : 412), S(370), S(d ? 57 : 76));
    }

    void Say(string text) { note.Text = text; }

    // 업데이트하고 다시 켜졌을 때, 다른 창에 가려지지 않게 앞에 띄우고 알린다.
    public void Front(string text) { Say(text); TopMost = true; Activate(); TopMost = false; }

    // 고르면 바로 저장되는 설정
    CheckBox Now(string text, bool on, float y, float w, Action<Settings, bool> set, Func<bool, string> say)
    {
        var c = new CheckBox { Text = text, Checked = on, Bounds = new Rectangle(S(570), S(y), S(w), S(22)) };
        c.CheckedChanged += (o, e) => { set(draft, c.Checked); set(applied, c.Checked); if (Saved != null) Saved(applied.Copy()); Say(say(c.Checked)); };
        return c;
    }

    void Fill()
    {
        filling = true;
        for (int i = 0; i < modelState.Length; i++)
        {
            bool have = ModelInfo.All[i].InstalledIn(draft.ModelDir);
            modelState[i].Text = have ? "설치됨" : "없음"; modelState[i].ForeColor = have ? Color.FromArgb(24, 128, 56) : Color.FromArgb(197, 34, 31);
        }
        dirLabel.Text = "저장 위치: " + draft.ModelDir;
        foreach (var r in rows)
        {
            bool have = r.Lang.Installed;
            r.Use.Checked = have && draft.IsOn(r.Lang.Code);
            r.State.Text = have ? "글자 인식 준비됨" : "글자 인식 없음";
            r.Model.SelectedIndex = Math.Max(0, Array.IndexOf(ModelInfo.All, ModelInfo.Get(draft.Model(r.Lang.Code))));
            r.Model.Enabled = r.Use.Checked;
        }
        readCodes.Clear(); read.Items.Clear();
        readCodes.Add("auto"); read.Items.Add("자동으로 알아보기");
        foreach (var r in rows.Where(r => r.Use.Checked)) { readCodes.Add(r.Lang.Code); read.Items.Add(r.Lang.Name + "만 읽기"); }
        read.SelectedIndex = Math.Max(0, readCodes.IndexOf(draft.Read));
        draft.Read = readCodes[read.SelectedIndex];
        foreach (var r in rows) { r.Auto.Checked = r.Use.Checked && !draft.NotAuto.Contains(r.Lang.Code); r.Auto.Enabled = r.Use.Checked && draft.Read == "auto"; }
        filling = false;
    }

    void Manage()
    {
        using (var f = new SetupForm(draft.ModelDir, false, Icon, stopEngines))
        {
            f.ShowDialog(this);
            // 옮기다가 멈췄더라도 실제로 파일이 있는 곳을 따른다.
            if (SetupForm.Ready(f.Dir) && f.Dir != draft.ModelDir && (f.DialogResult == DialogResult.OK || !SetupForm.Ready(draft.ModelDir))) draft.ModelDir = f.Dir;
        }
        // 파일이 이미 옮겨졌으므로 저장 위치만은 곧바로 적용한다.
        applied.ModelDir = draft.ModelDir;
        if (Saved != null) Saved(applied.Copy());
        Fill();
    }

    void PickModel(Row r)
    {
        var m = ModelInfo.All[r.Model.SelectedIndex];
        if (!m.InstalledIn(draft.ModelDir))
        {
            if (MessageBox.Show(this, m.Name + " 모델이 아직 없습니다. 지금 내려받을까요? (" + SetupForm.Mb(m.Size) + ")", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Manage();
            if (!m.InstalledIn(draft.ModelDir)) { Fill(); return; }
        }
        draft.Models[r.Lang.Code] = m.Id;
        Fill();
    }

    async Task Flip(Row r)
    {
        string code = r.Lang.Code;
        if (r.Use.Checked) { draft.On[code] = false; Fill(); return; }
        if (!r.Lang.Installed)
        {
            if (installing) { Say("다른 언어를 설치하는 중입니다. 끝난 뒤에 눌러 주세요."); return; }
            var yes = MessageBox.Show(this, "이 PC의 Windows에는 " + r.Lang.Name + " 글자 인식이 없어서, 화면의 " + r.Lang.Name + "를 읽을 수 없습니다.\n\nWindows에서 내려받아 설치할까요?\n(Windows가 관리자 권한을 물어봅니다. 몇 분 걸릴 수 있습니다.)", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (yes != DialogResult.Yes) { draft.On[code] = false; Fill(); return; }
            string name = r.Lang.Name, error = await InstallOcr(r, false);
            if (IsDisposed) return;
            bool repair = error != null && Damaged(exitCode);
            if (repair)
            {
                Notice.Show(name + " 설치가 막혔습니다", "Windows 복구가 필요합니다. 번역기 설정 창에서 안내를 확인해 주세요.");
                if (!AskRepair(name)) { draft.On[code] = false; Fill(); Say("Windows를 복구하지 않아 " + name + "를 켜지 않았습니다. 다시 체크하면 안내를 또 볼 수 있습니다."); return; }
                error = await InstallOcr(r, true);
                if (IsDisposed) return;
                if (error != null && Damaged(exitCode)) error = "복구를 해 봤지만 문제가 남아 있습니다. Windows 업데이트를 모두 설치하고 PC를 다시 시작한 뒤 다시 체크해 주세요. (오류 0x" + exitCode.ToString("x8") + ")";
            }
            if (error != null) { draft.On[code] = false; Fill(); Say(error); Notice.Show(r.Lang.Name + " 글자 인식을 켜지 못했습니다", error); return; }
            Say((repair ? "Windows를 복구하고 " : "") + name + " 글자 인식을 설치했습니다.");
            if (repair) Notice.Show("복구와 설치가 끝났습니다", "이제 " + name + "를 읽을 수 있습니다.");   // 오래 걸려 자리를 비웠을 수 있다
        }
        draft.On[code] = true; Fill();
    }

    // Windows 구성 파일이 없거나 깨졌다는 오류
    static bool Damaged(int code)
    {
        uint c = (uint)code;
        return c == 0x800f081f || c == 0x800f0907 || c == 0x80073712 || c == 0x800f0831 || c == 0x80070002;
    }

    bool AskRepair(string name)
    {
        return MessageBox.Show(this,
            name + " 글자 인식을 설치하지 못했습니다. 설치에 필요한 Windows 구성 파일이 빠져 있거나 손상된 것 같습니다. (오류 0x" + exitCode.ToString("x8") + ")\n\n" +
            "Windows에 들어 있는 복구 기능으로 고쳐 볼까요?\n\n" +
            "■ 무엇을 하나요?\n빠지거나 손상된 Windows 구성 파일을 Microsoft에서 다시 받아 채웁니다. 사진, 문서, 게임 같은 개인 파일은 건드리지 않습니다.\n\n" +
            "■ 얼마나 걸리나요?\n보통 10~30분이고, PC와 인터넷 속도에 따라 더 걸릴 수 있습니다. 그동안 다른 일을 하셔도 되지만 PC가 조금 느려질 수 있습니다.\n\n" +
            "■ 어떻게 진행되나요?\n1. [예]를 누르면 Windows가 관리자 권한을 물어봅니다. 거기서도 [예]를 눌러 주세요.\n2. Windows를 복구합니다. 진행 정도는 설정 창 아래에 나옵니다.\n3. 복구가 끝나면 " + name + " 글자 인식을 이어서 설치합니다.\n4. 모두 끝나면 Windows 알림으로 알려 드립니다.\n\n" +
            "■ 주의할 점\n끝날 때까지 PC를 끄거나 절전으로 두지 마세요. 노트북은 충전기를 꽂아 주세요. 복구해도 해결되지 않을 수 있습니다.\n\n" +
            "[아니요]를 누르면 아무것도 바꾸지 않고 " + name + "만 꺼 둡니다.",
            "Windows 복구가 필요합니다", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    int exitCode;   // 마지막 설치 결과

    // Windows 선택 기능으로 글자 인식을 설치한다. repair면 Windows를 먼저 복구한다. 성공하면 null, 아니면 이유.
    async Task<string> InstallOcr(Row r, bool repair)
    {
        exitCode = 0;
        installing = true; save.Enabled = go.Enabled = false;
        // 관리자 권한으로 도는 프로그램의 출력은 바로 받을 수 없어, 파일에 쓰게 하고 그 파일을 읽는다.
        string log = Path.Combine(Path.GetTempPath(), "HoverTranslate-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            string dism = Path.Combine(Environment.SystemDirectory, "dism.exe"), cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            string run = TestInstaller ?? dism;
            var info = new ProcessStartInfo(cmd, "/d /c \"(" + (repair ? "\"" + run + "\" /English /Online /Cleanup-Image /RestoreHealth /NoRestart && " : "") +
                "\"" + run + "\" /English /Online /Add-Capability /CapabilityName:Language.OCR~~~" + r.Lang.Ocr + "~0.0.1.0 /NoRestart) > \"" + log + "\" 2>&1\"")
            { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (TestInstaller == null) info.Verb = "runas";
            Say("Windows의 관리자 확인 창에서 \"예\"를 눌러 주세요."); r.State.Text = "허용 기다리는 중";
            var clock = new Stopwatch(); int stage = 1;
            using (var p = await Task.Run(() => Process.Start(info)))
            {
                clock.Start(); bar.Style = ProgressBarStyle.Marquee; bar.Visible = true;
                var wait = Task.Run(() => p.WaitForExit());
                while (await Task.WhenAny(wait, Task.Delay(500)) != wait) { double percent; ReadLog(log, out stage, out percent); ShowInstall(r, repair ? stage : 0, percent, clock.Elapsed); }
                exitCode = p.ExitCode;
            }
            if (r.Lang.Installed) return null;
            if (repair)
            {
                double percent; ReadLog(log, out stage, out percent);
                if (stage < 2) return exitCode == 3010 ? "Windows를 복구했습니다. PC를 다시 시작한 뒤 " + r.Lang.Name + "를 다시 체크해 주세요." : "Windows를 복구하지 못했습니다. " + Explain(r.Lang.Name, exitCode);
            }
            return Explain(r.Lang.Name, exitCode);
        }
        catch (System.ComponentModel.Win32Exception) { return "관리자 권한을 허용하지 않아 " + r.Lang.Name + "를 켜지 않았습니다."; }
        finally
        {
            installing = false; save.Enabled = go.Enabled = true; bar.Visible = false;
            try { File.Delete(log); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // stage: 0 설치만, 1 복구 중, 2 복구 뒤 설치 중
    void ShowInstall(Row r, int stage, double percent, TimeSpan t)
    {
        string took = t.TotalMinutes >= 1 ? (int)t.TotalMinutes + "분 " + t.Seconds + "초" : (int)t.TotalSeconds + "초";
        string step = stage == 0 ? "" : "[" + stage + "/2] ", what = stage == 1 ? "Windows를 복구하는 중입니다. " : r.Lang.Name + " 글자 인식을 설치하는 중입니다. ";
        bool known = percent >= 0;
        bar.Style = known ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
        if (known) bar.Value = (int)Math.Min(1000, percent * 10);
        r.State.Text = (stage == 1 ? "Windows 복구 " : "설치 ") + (known ? "중 " + percent.ToString("0") + "%" : "준비 중…");
        Say(step + what + (known ? percent.ToString("0.0") + "% · " : "준비 중 · ") + took + " 지남\n퍼센트가 한동안 멈춰 있을 수 있습니다. 끝날 때까지 PC를 끄지 마세요.");
    }

    // 설치 프로그램이 쓴 기록에서 몇 번째 작업인지와 마지막 퍼센트(아직 없으면 -1)를 읽는다.
    static void ReadLog(string log, out int stage, out double percent)
    {
        stage = 1; percent = -1;
        try
        {
            string text;
            using (var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var t = new StreamReader(f)) text = t.ReadToEnd();
            const string head = "Deployment Image Servicing";
            int first = text.IndexOf(head), last = text.LastIndexOf(head);
            if (last > first) { stage = 2; text = text.Substring(last); }
            var m = Regex.Matches(text, @"(\d{1,3}\.\d)%");
            if (m.Count > 0) percent = double.Parse(m[m.Count - 1].Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static string Explain(string name, int code)
    {
        string why;
        switch ((uint)code)
        {
            case 0: case 3010: return "설치했습니다. Windows를 다시 시작한 뒤 " + name + "를 켜 주세요.";
            case 0x800f081f: case 0x800f0907: case 0x80073712: case 0x800f0831: case 0x80070002: why = "Windows 구성 파일이 빠져 있거나 손상되었습니다."; break;
            case 0x800f0950: case 0x800f0954: why = "이 PC의 Windows 업데이트 설정이 내려받기를 막고 있습니다."; break;
            case 0x800f0906: case 0x80072ee7: case 0x80072efd: case 0x80072efe: case 0x80072ee2: case 0x8024402c: why = "Windows 업데이트 서버에 연결하지 못했습니다. 인터넷 연결을 확인해 주세요."; break;
            case 0x80070070: why = "저장 공간이 부족합니다."; break;
            default: why = "설치하지 못했습니다."; break;
        }
        return why + " (오류 0x" + code.ToString("x8") + ")";
    }

    bool Apply()
    {
        delay.Commit();
        if (!rows.Any(r => r.Use.Checked)) { Say("언어를 하나 이상 체크해 주세요."); return false; }
        if (draft.Read == "auto" && !rows.Any(r => r.Auto.Checked)) { Say("자동으로 알아볼 언어를 하나 이상 체크해 주세요."); return false; }
        foreach (var r in rows) draft.On[r.Lang.Code] = r.Use.Checked;
        applied = draft.Copy();
        if (Saved != null) Saved(applied.Copy());
        return true;
    }
}
