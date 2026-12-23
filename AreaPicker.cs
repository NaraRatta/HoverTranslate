// 단축키를 누른 뒤 마우스로 끌어 번역할 곳을 고르는 화면. 놓으면 곧바로 끝난다.
using System;
using System.Drawing;
using System.Windows.Forms;

class AreaPicker : Form
{
    Point from; bool dragging; Rectangle area;
    public event Action<Rectangle> Picked;

    readonly bool capturable;
    public AreaPicker(bool capturable)
    {
        this.capturable = capturable;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black; Opacity = 0.35; Cursor = Cursors.Cross; Text = "번역할 곳 고르기";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Bounds = SystemInformation.VirtualScreen;
        Shown += (s, e) => { Bounds = SystemInformation.VirtualScreen; Activate(); };
        Deactivate += (s, e) => { if (!dragging) Close(); };
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (!capturable) Native.SetWindowDisplayAffinity(Handle, 0x11); }

    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { dragging = false; Close(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) { dragging = false; Close(); return; }
        from = e.Location; dragging = true; area = Rectangle.Empty;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        area = Rectangle.FromLTRB(Math.Min(from.X, e.X), Math.Min(from.Y, e.Y), Math.Max(from.X, e.X), Math.Max(from.Y, e.Y));
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) return;
        OnMouseMove(e); dragging = false;
        var r = area; r.Offset(Location);
        Close();
        if (r.Width >= 8 && r.Height >= 8 && Picked != null) Picked(r);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (area.Width > 0 && area.Height > 0)
        {
            e.Graphics.FillRectangle(Brushes.LightSkyBlue, area);
            using (var p = new Pen(Color.White, 3)) e.Graphics.DrawRectangle(p, area);
            return;
        }
        // 안내는 화면마다 위쪽 가운데에 보인다.
        foreach (var s in Screen.AllScreens)
            using (var f = new Font("Malgun Gothic", 22 * Native.ScaleAt(s.Bounds.Location), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var b = s.Bounds; b.Offset(-Left, -Top); b.Height /= 5;
                TextRenderer.DrawText(e.Graphics, "번역할 곳을 마우스로 끌어 주세요. 놓으면 바로 번역합니다. (취소: Esc)", f, b, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
    }
}
