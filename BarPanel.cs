// 화면 아래 방식: 번역이 작업 표시줄에서 올라오고, 아이콘은 절반만 보이게 내려간다.
// 실제 작업 표시줄은 건드리지 않는다. 그 모습을 찍어 위에 덮어 그린다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Windows.Data.Text;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

class Segment { public string Source; public string Target; }
class Token { public string Text; public bool IsWord; }

static class Tokenizer
{
    // 일본어·중국어처럼 띄어쓰기가 없는 글도 단어로 나눈다.
    public static List<Token> Split(string text, string lang)
    {
        var list = new List<Token>();
        int pos = 0;
        try
        {
            string tag = lang == "zh-CN" ? "zh-Hans" : lang == "zh-TW" ? "zh-Hant" : lang;
            foreach (var t in new WordsSegmenter(tag).GetTokens(text))
            {
                int at = (int)t.SourceTextSegment.StartPosition, len = (int)t.SourceTextSegment.Length;
                if (len == 0 || at < pos) continue;
                AddGap(list, text.Substring(pos, at - pos));
                string w = text.Substring(at, len);
                list.Add(new Token { Text = w, IsWord = w.Any(char.IsLetter) });
                pos = at + len;
            }
        }
        catch (Exception)   // 지원하지 않는 언어: 띄어쓰기로 나눈다
        {
            list.Clear(); pos = 0;
            for (int i = 0; i < text.Length;)
            {
                int s = i; bool letter = char.IsLetterOrDigit(text[i]);
                while (i < text.Length && char.IsLetterOrDigit(text[i]) == letter) i++;
                if (letter) list.Add(new Token { Text = text.Substring(s, i - s), IsWord = text.Substring(s, i - s).Any(char.IsLetter) });
                else AddGap(list, text.Substring(s, i - s));
            }
            return list;
        }
        AddGap(list, text.Substring(pos));
        return list;
    }

    static void AddGap(List<Token> list, string gap) { if (gap.Length > 0) list.Add(new Token { Text = gap }); }
}

class BarPanel : Form
{
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    const string Hint = "단어 클릭: 뜻 · 원문을 고치면 번역이 바뀝니다 · Esc 닫기";

    static readonly Color Back = Color.FromArgb(32, 33, 36), Field = Color.FromArgb(44, 46, 50), Dim = Color.FromArgb(189, 193, 198);

    readonly bool capturable;
    readonly Timer anim = new Timer { Interval = 15 }, typing = new Timer { Interval = 600 };
    readonly LineBox srcBox = Ready(Color.FromArgb(210, 214, 220));
    readonly LineBox dstBox = Ready(Color.White);   // 언어별로 색을 나눠 보인다
    readonly LineBox otherBox = Ready(Color.FromArgb(168, 199, 250));   // 다른 모델의 번역
    string otherName;             // 다른 모델의 이름. 아직 부르지 않았으면 null
    bool otherDone;
    Rectangle link;
    public bool CanAsk;           // 받아 둔 다른 모델이 있는지
    public event Action OtherAsked;
    List<Tint> tints = Tinted.None;
    List<Segment> segs = new List<Segment>();
    string compact = "", compactSource = "", lang = "auto", status = Hint;
    bool waiting;                 // 번역을 기다리는 중에는 펼치지 않는다
    bool filling;                 // 코드가 글을 채우는 중(사용자 입력이 아님)
    Font srcFont, dstFont, hintFont;
    float scale;
    Rectangle screen;
    Bitmap bar; int barH;
    float curH, curShift, goalH, goalShift;
    int contentH, sourceH, compactFull, compactView, cardX, cardW;
    IntPtr before;                // 패널이 뜨기 전에 쓰던 창
    Point pressed;

    public bool Open { get; private set; }
    public bool Expanded { get; private set; }
    public bool Editing { get { return Open && Expanded && ContainsFocus; } }
    public event Action<string, Rectangle> WordClicked;
    public event Action<string> RowChosen;      // 고른 문장의 번역
    public event Action<string> SourceEdited;   // 사용자가 원문을 고치고 잠깐 멈췄을 때
    public event Action TargetEdited;           // 사용자가 번역을 고쳤을 때
    public event Action Dismissed;

    public BarPanel(bool capturable)
    {
        this.capturable = capturable;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Back;
        KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Controls.Add(srcBox); Controls.Add(dstBox); Controls.Add(otherBox); otherBox.ReadOnly = true; otherBox.BackColor = Field;
        anim.Tick += (s, e) => Step();
        typing.Tick += (s, e) => { typing.Stop(); if (Open && SourceEdited != null) SourceEdited(srcBox.Text.Trim()); };
        srcBox.TextChanged += (s, e) =>
        {
            if (filling) return;
            NoOther(); Refit();
            segs = new List<Segment>(); lang = "auto";
            if (WordClicked != null) WordClicked(null, Rectangle.Empty);
            typing.Stop(); typing.Start();
        };
        dstBox.TextChanged += (s, e) => { if (filling) return; Refit(); if (RowChosen != null) RowChosen(dstBox.Text); if (TargetEdited != null) TargetEdited(); };
        srcBox.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left && srcBox.SelectionLength == 0) ClickSource(e.Location); };
        srcBox.Scrolled += () => Invalidate(); dstBox.Scrolled += () => Invalidate(); otherBox.Scrolled += () => Invalidate();
        Deactivate += (s, e) => { if (Open && Expanded) Dismiss(); };
    }

    static LineBox Ready(Color fore)
    {
        var b = new LineBox { BackColor = Field, ForeColor = fore, Visible = false };
        b.KeyDown += (s, e) =>
        {
            if (e.Control && e.KeyCode == Keys.A) { b.SelectAll(); e.SuppressKeyPress = true; }
            // 붙여넣을 때 다른 프로그램의 글꼴이나 그림이 따라오지 않게 한다.
            if (!(e.Control && e.KeyCode == Keys.V) && !(e.Shift && e.KeyCode == Keys.Insert)) return;
            e.SuppressKeyPress = true;
            try { if (Clipboard.ContainsText()) b.SelectedText = Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException) { }
        };
        return b;
    }

    // 글상자 밖(여백, 안내문)에서 굴려도 번역이 넘어간다.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Expanded) (e.Y < srcBox.Bottom + S(6) ? srcBox : otherName != null && e.Y > dstBox.Bottom + S(4) ? otherBox : dstBox).Wheel(e.Delta);
    }

    IEnumerable<LineBox> Boxes { get { return otherName != null ? new[] { srcBox, dstBox, otherBox } : new[] { srcBox, dstBox }; } }
    void NoOther() { otherName = null; otherDone = false; otherBox.Visible = false; }

    // 다른 모델의 번역을 번역본 아래에 보여준다. done이 false면 기다리는 중이라는 안내
    public void SetOther(string model, string text, bool done)
    {
        if (!Open) return;
        Expand();
        otherName = model; otherDone = done;
        otherBox.Text = text; otherBox.Even(); Arrange(); otherBox.Visible = Expanded; anim.Start();
    }
    public bool HasOther { get { return otherName != null; } }

    string LinkText { get { return !Expanded || segs.Count == 0 && otherName == null ? "" : otherDone ? "이 번역으로 바꾸기" : otherName == null && CanAsk ? "다른 모델로 번역" : ""; } }
    protected override void OnMouseMove(MouseEventArgs e) { Cursor = LinkText.Length > 0 && link.Contains(e.Location) ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        pressed = e.Location; base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || LinkText.Length == 0 || !link.Contains(e.Location)) return;
        if (!otherDone) { if (OtherAsked != null) OtherAsked(); return; }
        string text = otherBox.Text; NoOther();
        dstBox.SelectAll(); dstBox.SelectedText = text;   // 사용자가 고친 것으로 치고 수정번역에 남긴다
        dstBox.Even(); Refit();
    }

    // 글을 고치는 동안에도 줄 수에 맞춰 창이 커지고 작아진다.
    void Refit() { if (Open && Expanded) { Arrange(); anim.Start(); } }

    // 내용이 더 있을 때만 오른쪽에 옅게 보이는 스크롤 표시
    void DrawThumb(Graphics g, int x, int y, int h, int full, int offset)
    {
        if (full <= h) return;
        int w = Math.Max(3, S(4)), size = Math.Max(S(12), h * h / full), at = y + (int)((long)(h - size) * Math.Min(offset, full - h) / (full - h));
        using (var b = new SolidBrush(Color.FromArgb(58, 61, 66))) g.FillRectangle(b, x, y, w, h);
        using (var b = new SolidBrush(Color.FromArgb(128, 134, 141))) g.FillRectangle(b, x, at, w, size);
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x8 | 0x80; return cp; }   // TOPMOST | TOOLWINDOW
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!capturable) Native.SetWindowDisplayAffinity(Handle, 0x11);
    }
    protected override void WndProc(ref Message m)
    {
        // 글상자를 누를 때만 포커스를 받고, 그 밖의 곳은 쓰던 창의 포커스를 뺏지 않는다.
        if (m.Msg == 0x21)
        {
            var p = PointToClient(MousePosition);
            bool box = Expanded && Boxes.Any(b => b.Bounds.Contains(p));
            m.Result = (IntPtr)(box ? 1 : 3);
            return;
        }
        base.WndProc(ref m);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; var back = before; Dismiss(); Native.SetForegroundWindow(back); }
        base.OnKeyDown(e);
    }

    void Dismiss() { CloseSmooth(); if (Dismissed != null) Dismissed(); }

    public IEnumerable<string> Words
    {
        get { return segs.SelectMany(s => Tokenizer.Split(s.Source, lang)).Where(t => t.IsWord).Select(t => t.Text).Distinct(); }
    }

    public string TargetText { get { return dstBox.Text.Trim(); } }
    public string SourceText { get { return srcBox.Text.Trim(); } }

    // 실제로 보이는 부분(가운데 카드 + 작업 표시줄 자리)에 닿았는지
    public bool Touches(Point p)
    {
        if (!Bounds.Contains(p)) return false;
        return p.Y >= Bottom - barH || (p.X >= Left + cardX && p.X < Left + cardX + cardW);
    }

    // list가 비어 있으면 안내문(message)만 보여준다.
    public void ShowFor(Point cursor, Rectangle reading, List<Segment> list, string language, string message, List<Tint> colors = null)
    {
        var scr = Screen.FromPoint(cursor).Bounds;
        if (!Visible || scr != screen)
        {
            screen = scr;
            SetScale(Native.ScaleAt(cursor));
            GrabTaskbar();
            curH = barH; curShift = 0;
            before = Native.GetForegroundWindow();
        }
        typing.Stop();
        Expanded = false; srcBox.Visible = dstBox.Visible = false; NoOther(); status = Hint;
        tints = colors ?? Tinted.None;
        Fill(list, language, true);
        waiting = message != null;
        if (waiting) compact = message;
        PickSide(reading);
        Open = true;
        Arrange();
        PlaceWindow();
        if (!Visible) Show();
        Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13);   // 작업 표시줄보다 위로
        anim.Start();
    }

    // 사용자가 고친 원문의 새 번역
    public void SetTranslation(List<Segment> list, string language, List<Tint> colors = null)
    {
        tints = colors ?? Tinted.None;
        status = Hint; NoOther();
        Fill(list, language, false);
        Arrange(); anim.Start();
    }

    public void SetStatus(string text) { status = text ?? Hint; Invalidate(); }

    static void Dye(RichTextBox box, List<Tint> tints)
    {
        box.SelectAll(); box.SelectionColor = Color.White;
        foreach (var t in tints) { box.Select(t.At, t.Len); box.SelectionColor = t.Color; }
        box.Select(0, 0);
    }

    void Fill(List<Segment> list, string language, bool sourceToo)
    {
        segs = list; lang = language;
        compact = Script.Join(segs.Select(s => s.Target));
        compactSource = Script.Join(segs.Select(s => s.Source));
        filling = true;
        if (sourceToo) { srcBox.Text = compactSource; srcBox.Even(); }
        dstBox.Text = compact;
        Dye(dstBox, tints); dstBox.Even();
        filling = false;
    }

    public void Expand()
    {
        if (Expanded || waiting || !Open || segs.Count == 0) return;
        Expanded = true;
        Arrange();
        srcBox.Visible = dstBox.Visible = true;
        anim.Start();
    }

    public void CloseSmooth()
    {
        if (!Open) return;
        Open = false; typing.Stop(); goalH = barH; goalShift = 0;
        anim.Start();
    }

    public void CloseNow() { Open = false; typing.Stop(); anim.Stop(); if (Visible) Hide(); }

    void SetScale(float s)
    {
        if (s == scale) return;
        scale = s;
        if (srcFont != null) { srcFont.Dispose(); dstFont.Dispose(); hintFont.Dispose(); }
        srcFont = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel);
        dstFont = new Font("Malgun Gothic", 15 * s, FontStyle.Bold, GraphicsUnit.Pixel);
        hintFont = new Font("Malgun Gothic", 11 * s, GraphicsUnit.Pixel);
        srcBox.Font = srcFont; dstBox.Font = dstFont; otherBox.Font = dstFont;
    }

    void GrabTaskbar()
    {
        if (bar != null) { bar.Dispose(); bar = null; }
        barH = 0;
        var r = Native.TaskbarOn(screen);
        if (r.IsEmpty) return;   // 숨겨졌거나 전체 화면이면 화면 맨 아래에서 올라온다
        try { bar = Reader.Capture(r); barH = r.Height; }
        catch (System.ComponentModel.Win32Exception) { }
    }

    int S(float v) { return (int)(v * scale); }

    static int Measure(string text, Font f, int width) { return TextRenderer.MeasureText(text.Length == 0 ? " " : text, f, new Size(width, 0), Wrap | TextFormatFlags.TextBoxControl).Height; }

    // 카드는 보통 가운데에 둔다. 읽고 있는 글이 화면 아래 가운데라 가려질 것 같으면 왼쪽이나 오른쪽으로 비킨다.
    void PickSide(Rectangle reading)
    {
        cardW = Math.Min(S(720), screen.Width - S(40));
        int mid = (screen.Width - cardW) / 2, left = S(20), right = screen.Width - cardW - S(20), high = barH + S(330);
        reading.Inflate(S(16), S(16));
        Func<int, long> covered = x =>
        {
            var o = Rectangle.Intersect(new Rectangle(screen.Left + x, screen.Bottom - high, cardW, high), reading);
            return (long)o.Width * o.Height;
        };
        bool readingLeft = reading.Left + reading.Width / 2 < screen.Left + screen.Width / 2;
        int far = readingLeft ? right : left, near = readingLeft ? left : right;
        cardX = covered(mid) == 0 ? mid : covered(far) <= covered(near) ? far : near;
    }

    void Arrange()
    {
        int w = cardW - S(24), one = Measure("가", srcFont, w), two = Measure("가", dstFont, w);
        if (!Expanded)
        {
            sourceH = compactSource.Length > 0 ? one : 0;
            compactFull = Tinted.Measure(compact, dstFont, w - S(12), Wrap | TextFormatFlags.TextBoxControl, tints).Height;
            compactView = Math.Min(compactFull, two * LineBox.MaxRows);
            contentH = S(5) + sourceH + compactView + S(6);
        }
        else
        {
            int x = cardX + S(12), y = S(9);
            foreach (var box in Boxes)
            {
                if (box == otherBox) y += S(16);   // 모델 이름 자리
                // 폭을 먼저 정해야 몇 줄인지 알 수 있다. 오른쪽은 스크롤 표시 자리로 비워 둔다.
                if (box.Width != w - S(18)) box.Width = w - S(18);
                box.Bounds = new Rectangle(x + S(6), y, w - S(18), Math.Min(box.Rows, LineBox.MaxRows) * box.RowHeight);
                box.Snap();
                y += box.Height + (box == srcBox ? S(12) : S(8));
            }
            contentH = y + S(17);
        }
        goalShift = barH / 2;
        contentH = Math.Max(contentH, (int)goalShift);
        goalH = contentH + barH - goalShift;
        Invalidate();
    }

    void Step()
    {
        curH += (goalH - curH) * 0.35f; curShift += (goalShift - curShift) * 0.35f;
        if (Math.Abs(goalH - curH) < 1 && Math.Abs(goalShift - curShift) < 1)
        {
            curH = goalH; curShift = goalShift; anim.Stop();
            if (!Open) { Hide(); return; }
        }
        PlaceWindow();
    }

    void PlaceWindow()
    {
        int h = Math.Max(1, (int)Math.Round(curH));
        // 작업 표시줄 위로는 가운데 카드만 튀어나오고, 양옆 화면은 가리지 않는다.
        var shape = new Region(new Rectangle(cardX, 0, cardW, h));
        shape.Union(new Rectangle(0, h - barH, screen.Width, barH));
        var old = Region;
        Bounds = new Rectangle(screen.Left, screen.Bottom - h, screen.Width, h);
        Region = shape;
        if (old != null) old.Dispose();
        Invalidate();
    }

    int StripTop { get { return bar == null ? Height : Height - barH + (int)Math.Round(curShift); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (bar != null)
        {
            // 카드 양옆은 작업 표시줄 배경을 늘려 채워 아이콘만 내려간 것처럼 보이게 한다.
            var state = g.Save();
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(bar, new Rectangle(0, Height - barH, bar.Width, barH), new Rectangle(0, Math.Min(2, barH - 1), bar.Width, 1), GraphicsUnit.Pixel);
            g.Restore(state);
        }
        var card = new Rectangle(cardX, 0, cardW, StripTop);
        using (var b = new SolidBrush(Back)) g.FillRectangle(b, card);
        int x = cardX + S(12), w = cardW - S(24);
        if (!Expanded)
        {
            const TextFormatFlags mid = Wrap | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl;
            if (sourceH > 0) TextRenderer.DrawText(g, compactSource, srcFont, new Rectangle(x, S(5), w, sourceH), Dim, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            Tinted.Draw(g, compact, dstFont, new Rectangle(x + S(6), S(5) + sourceH, w - S(12), compactView), Color.White, mid, tints);
            DrawThumb(g, x + w - S(4), S(5) + sourceH, compactView, compactFull, 0);
        }
        else
        {
            using (var b = new SolidBrush(Field))
                foreach (var box in Boxes) g.FillRectangle(b, box.Left - S(6), box.Top - S(4), box.Width + S(18), box.Height + S(8));
            foreach (var box in Boxes) DrawThumb(g, box.Right + S(5), box.Top, box.Height, box.FullHeight, box.Offset);
            if (otherName != null) TextRenderer.DrawText(g, otherName, hintFont, new Point(x, otherBox.Top - S(20)), Color.FromArgb(154, 160, 166));
            var size = TextRenderer.MeasureText(LinkText, hintFont); link = new Rectangle(x + w - size.Width, contentH - S(20), size.Width, S(19));
            if (LinkText.Length > 0) TextRenderer.DrawText(g, LinkText, hintFont, link, Color.FromArgb(138, 180, 248), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, status, hintFont, new Rectangle(x, contentH - S(18), w, S(16)), Color.FromArgb(154, 160, 166), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        using (var p = new Pen(Color.FromArgb(95, 99, 104))) g.DrawLines(p, new[] { new Point(card.Left, card.Bottom), new Point(card.Left, 0), new Point(card.Right - 1, 0), new Point(card.Right - 1, card.Bottom) });
        if (bar != null) g.DrawImage(bar, new Rectangle(0, StripTop, bar.Width, bar.Height));
    }

    // 누른 단어의 뜻을 띄우고, 그 단어가 든 문장의 번역을 아래 칸에서 골라 준다.
    void ClickSource(Point at)
    {
        string text = srcBox.Text;
        if (text.Length == 0) return;
        int i = srcBox.GetCharIndexFromPosition(at), pos = 0, from = 0, to = 0;
        foreach (var s in segs)
        {
            int a = text.IndexOf(s.Source, from, StringComparison.Ordinal), b = dstBox.Text.IndexOf(s.Target, to, StringComparison.Ordinal);
            if (a < 0 || b < 0) break;
            from = a + s.Source.Length; to = b + s.Target.Length;
            if (i >= a && i < from) { dstBox.Select(b, s.Target.Length); dstBox.Snap(); if (RowChosen != null) RowChosen(s.Target); break; }
        }
        foreach (var t in Tokenizer.Split(text, lang == "auto" ? "en" : lang))
        {
            if (i >= pos && i < pos + t.Text.Length)
            {
                if (WordClicked == null) return;
                if (!t.IsWord) { WordClicked(null, Rectangle.Empty); return; }
                var p = srcBox.GetPositionFromCharIndex(pos);
                WordClicked(t.Text, new Rectangle(srcBox.PointToScreen(p), new Size(S(20), srcFont.Height)));
                return;
            }
            pos += t.Text.Length;
        }
    }

    // 내려간 아이콘을 누르면 패널을 치우고, 같은 자리의 진짜 작업 표시줄에 클릭을 넘긴다.
    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool left = e.Button == MouseButtons.Left, right = e.Button == MouseButtons.Right;
        if (bar == null || e.Y < StripTop || pressed.Y < StripTop || !(left || right)) return;
        CloseNow();
        if (Dismissed != null) Dismissed();
        Native.Click(right);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { anim.Dispose(); typing.Dispose(); if (bar != null) bar.Dispose(); if (srcFont != null) { srcFont.Dispose(); dstFont.Dispose(); hintFont.Dispose(); } }
        base.Dispose(disposing);
    }
}
