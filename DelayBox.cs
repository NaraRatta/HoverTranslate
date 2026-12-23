// "0.8초 ▲▼": 누르면 직접 입력하고, 화살표로 0.1초씩 바꾸는 칸. n.n 모양의 숫자만 받는다.
using System;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

class DelayBox : Panel
{
    static readonly Color Blue = Color.FromArgb(26, 115, 232);
    readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, ForeColor = Blue, TextAlign = HorizontalAlignment.Right, MaxLength = 3, ImeMode = ImeMode.Disable, AccessibleName = "번역까지 기다릴 시간(초)" };
    readonly Timer repeat = new Timer();
    int tenths, step, hot;      // hot: 마우스가 올라간 화살표(1 위, -1 아래)
    string good = "";           // 마지막으로 받아들인 입력
    bool filling;

    public event Action<int> Changed;

    public DelayBox(int value, Font font, float s)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(232, 240, 254); Font = font; box.Font = font; box.BackColor = BackColor;
        Size = new Size((int)(72 * s), (int)(24 * s));
        box.Bounds = new Rectangle((int)(5 * s), (Height - box.PreferredHeight) / 2, (int)(25 * s), box.PreferredHeight);
        Controls.Add(box);
        Set(value, false);

        box.Enter += (o, e) => BeginInvoke((Action)box.SelectAll);
        box.Leave += (o, e) => Commit();
        // 글자 하나를 넣은 뒤의 모습이 n.n 모양의 앞부분이 아니면 아예 받지 않는다.
        box.KeyPress += (o, e) => { if (!char.IsControl(e.KeyChar)) e.Handled = !Partial(box.Text.Remove(box.SelectionStart, box.SelectionLength).Insert(box.SelectionStart, e.KeyChar.ToString())); };
        // 붙여넣기처럼 다른 길로 들어온 이상한 값은 되돌린다.
        box.TextChanged += (o, e) =>
        {
            if (filling) return;
            if (Partial(box.Text)) { good = box.Text; return; }
            filling = true; box.Text = good; box.SelectionStart = good.Length; filling = false;
        };
        box.PreviewKeyDown += (o, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Escape) e.IsInputKey = true; };   // 창의 [시작]이 눌리지 않게
        box.KeyDown += (o, e) =>
        {
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { Commit(); Set(tenths + (e.KeyCode == Keys.Up ? 1 : -1), true); box.SelectAll(); }
            else if (e.KeyCode == Keys.Enter) { Commit(); box.SelectAll(); }
            else if (e.KeyCode == Keys.Escape) { Set(tenths, false); box.SelectAll(); }
            else return;
            e.Handled = e.SuppressKeyPress = true;
        };
        repeat.Tick += (o, e) => { repeat.Interval = 90; Set(tenths + step, true); };
    }

    static bool Partial(string t) { return Regex.IsMatch(t, @"^([0-9](\.[0-9]?)?)?$"); }
    static string Show(int t) { return (t / 10.0).ToString("0.0", CultureInfo.InvariantCulture); }

    // 0.1초부터 9.9초까지
    void Set(int value, bool tell)
    {
        value = Math.Max(1, Math.Min(99, value));
        bool changed = value != tenths;
        tenths = value;
        filling = true; box.Text = good = Show(value); filling = false;
        if (changed && tell && Changed != null) Changed(tenths);
    }

    // 다 쓰지 않았거나 0.0이면 이전 값으로 돌아간다.
    public void Commit()
    {
        string t = box.Text;
        bool ok = Regex.IsMatch(t, @"^[0-9]\.[0-9]$") && t != "0.0";
        Set(ok ? (t[0] - '0') * 10 + (t[2] - '0') : tenths, true);
    }

    int ArrowAt(Point p) { return p.X < Width - Height * 3 / 4 ? 0 : p.Y < Height / 2 ? 1 : -1; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        box.Focus();
        step = ArrowAt(e.Location);
        if (step == 0) return;
        Commit(); Set(tenths + step, true);
        repeat.Interval = 400; repeat.Start();   // 누르고 있으면 계속 바뀐다
    }
    protected override void OnMouseUp(MouseEventArgs e) { repeat.Stop(); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = ArrowAt(e.Location);
        Cursor = h == 0 ? Cursors.IBeam : Cursors.Hand;
        if (h != hot) { hot = h; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { hot = 0; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        TextRenderer.DrawText(g, "초", Font, new Rectangle(box.Right, 0, Width, Height), Blue, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        using (var p = new Pen(Blue)) g.DrawLine(p, box.Left, box.Bottom, box.Right, box.Bottom);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float w = Height * 0.17f, x = Width - Height * 0.36f;
        foreach (int d in new[] { 1, -1 })
        {
            float y = Height * (d == 1 ? 0.3f : 0.7f), t = w * 0.6f * d;
            using (var b = new SolidBrush(hot == d ? Color.FromArgb(11, 70, 160) : Blue))
                g.FillPolygon(b, new[] { new PointF(x - w, y + t), new PointF(x + w, y + t), new PointF(x, y - t) });
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) repeat.Dispose(); base.Dispose(disposing); }
}
