// 상시 팝업창: 늘 떠 있으면서 마지막 번역을 보여준다. 끌어서 옮기고, 오른쪽 아래를 끌어 크기를 바꾼다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

class PinnedForm : Form
{
    const string Hint = "글자 위에 마우스를 멈추면 번역이 여기에 나옵니다.\n이 창을 끌어서 원하는 곳에 두세요. 오른쪽 아래 모서리를 끌면 크기가 바뀝니다.";
    const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis;
    readonly bool capturable;
    string source = "", word = "", meaning = "", body = "", message = Hint;
    Font small, bold, big;
    float scale;
    Rectangle home;      // 사용자가 정한 자리와 크기. 글이 길면 잠시 더 커진다.
    bool placing;
    List<Tint> tints = Tinted.None;

    public event Action<Rectangle> Moved;
    public bool HasText { get { return Visible && body.Length > 0; } }

    public PinnedForm(bool capturable)
    {
        this.capturable = capturable;
        Text = "번역 창";
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; MaximizeBox = false;
        StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(32, 33, 36);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x8 | 0x80 | 0x08000000; return cp; }   // TOPMOST | TOOLWINDOW | NOACTIVATE
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!capturable) Native.SetWindowDisplayAffinity(Handle, 0x11);
    }

    public void Open(Rectangle at)
    {
        if (Visible) return;
        // 저장한 자리가 지금 모니터에 없으면 주 모니터 오른쪽 아래에 둔다.
        if (at.IsEmpty || !Screen.AllScreens.Any(s => { var i = Rectangle.Intersect(s.WorkingArea, at); return i.Width >= 60 && i.Height >= 30; }))
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            float k = Native.ScaleAt(new Point(area.Right - 1, area.Bottom - 1));
            var size = new Size((int)(440 * k), (int)(130 * k));
            at = new Rectangle(area.Right - size.Width - (int)(24 * k), area.Bottom - size.Height - (int)(24 * k), size.Width, size.Height);
        }
        home = at; source = word = meaning = body = ""; message = Hint;
        SetScale(); Place();
        Show();
        Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13);
    }

    public void ShowMessage(string text) { message = text; body = source = word = meaning = ""; Place(); }
    public void ShowText(string source, string word, string meaning, string body, List<Tint> colors = null) { tints = colors ?? Tinted.None; this.source = source; this.word = word; this.meaning = meaning; this.body = body; message = ""; Place(); }

    int S(float v) { return (int)(v * scale); }

    void SetScale()
    {
        float s = Native.ScaleAt(new Point(home.Left + home.Width / 2, home.Top + home.Height / 2));
        if (s == scale) return;
        scale = s;
        if (small != null) { small.Dispose(); bold.Dispose(); big.Dispose(); }
        small = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel);
        bold = new Font("Malgun Gothic", 14 * s, FontStyle.Bold, GraphicsUnit.Pixel);
        big = new Font("Malgun Gothic", 16 * s, GraphicsUnit.Pixel);
        MinimumSize = new Size(S(200), S(60));
    }

    static int High(string t, Font f, int w) { return t.Length == 0 ? 0 : TextRenderer.MeasureText(t, f, new Size(w, 0), Flags).Height; }
    int SourceHigh(int w) { return Math.Min(High(source, small, w), small.Height * 2); }
    int WordHigh(int w) { return word.Length == 0 ? 0 : High(word + "  " + meaning, bold, w); }

    void Place()
    {
        var area = Screen.FromRectangle(home).WorkingArea;
        int w = home.Width - S(24), need = S(20);
        if (body.Length == 0) need += High(message, small, w);
        else need += SourceHigh(w) + S(6) + (word.Length > 0 ? WordHigh(w) + S(4) : 0) + Tinted.Measure(body, big, w, Flags, tints).Height;
        int h = Math.Min(area.Height, Math.Max(home.Height, need));
        int y = Math.Max(area.Top, Math.Min(home.Top, area.Bottom - h));
        placing = true; Bounds = new Rectangle(home.Left, y, home.Width, h); placing = false;
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // 눌러도 쓰던 창의 포커스를 뺏지 않는다
        if (m.Msg == 0x84)
        {
            var p = PointToClient(MousePosition);
            m.Result = (IntPtr)(p.X > Width - S(18) && p.Y > Height - S(18) ? 17 : 2);   // 모서리는 크기 조절, 나머지는 끌기
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x232 && !placing)
        {
            // 옮기기만 했으면 원래 정한 높이를 지킨다.
            home = Width == home.Width && Height > home.Height ? new Rectangle(Location, home.Size) : Bounds;
            SetScale(); Place();
            if (Moved != null) Moved(home);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int x = S(12), y = S(10), w = Width - S(24);
        if (body.Length == 0) TextRenderer.DrawText(g, message, small, new Rectangle(x, y, w, Height - S(20)), Color.FromArgb(189, 193, 198), Flags);
        else
        {
            int h = SourceHigh(w);
            TextRenderer.DrawText(g, source, small, new Rectangle(x, y, w, h), Color.FromArgb(189, 193, 198), Flags); y += h + S(6);
            if (word.Length > 0)
            {
                h = WordHigh(w);
                TextRenderer.DrawText(g, word + "  " + meaning, bold, new Rectangle(x, y, w, h), Color.FromArgb(138, 180, 248), Flags); y += h + S(4);
            }
            Tinted.Draw(g, body, big, new Rectangle(x, y, w, Height - S(8) - y), Color.White, Flags, tints);
        }
        using (var p = new Pen(Color.FromArgb(95, 99, 104)))
        {
            g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            for (int i = 1; i <= 3; i++) g.DrawLine(p, Width - S(4 * i) - 2, Height - 3, Width - 3, Height - S(4 * i) - 2);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && small != null) { small.Dispose(); bold.Dispose(); big.Dispose(); }
        base.Dispose(disposing);
    }
}
