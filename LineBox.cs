// 줄 높이가 일정한 글상자. 줄이 반만 보이는 일이 없고, 휠을 아무리 빨리 굴려도 한 줄씩 부드럽게 넘어간다.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class LineBox : RichTextBox
{
    public const int MaxRows = 3;      // 한 번에 보여줄 줄 수
    const int Glide = 180, Rest = 250; // 한 줄 넘어가는 시간, 다음 줄로 넘어가기까지의 최소 간격(ms)

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct Para   // PARAFORMAT2
    {
        public int Size, Mask; public short Numbering, Effects; public int Start, Right, Offset; public short Align, TabCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public int[] Tabs;
        public int Before, After, Line; public short Style; public byte LineRule, Outline;
        public short ShadeW, ShadeS, NumStart, NumStyle, NumTab, BorderSpace, BorderWidth, Borders;
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendPara(IntPtr h, int m, IntPtr w, ref Para p);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendPoint(IntPtr h, int m, IntPtr w, ref Point p);

    readonly Timer anim = new Timer { Interval = 10 };
    int from, to, gathered, began, stepped = Environment.TickCount - 10000, wheeled;
    public event Action Scrolled;

    public LineBox()
    {
        BorderStyle = BorderStyle.None; ScrollBars = RichTextBoxScrollBars.None; DetectUrls = false; HideSelection = false;
        anim.Tick += (s, e) =>
        {
            float t = Math.Min(1f, unchecked(Environment.TickCount - began) / (float)Glide), left = 1 - t;
            Offset = from + (int)Math.Round((to - from) * (1 - left * left * left));
            if (t >= 1) anim.Stop();
        };
    }

    public int RowHeight { get { return (int)Math.Ceiling(Font.Height * 1.1); } }
    public int Rows { get { return GetLineFromCharIndex(TextLength) + 1; } }
    public int FullHeight { get { return Rows * RowHeight; } }
    int Last { get { return Math.Max(0, FullHeight - Height); } }

    public int Offset
    {
        get { var p = Point.Empty; SendPoint(Handle, 0x4DD, IntPtr.Zero, ref p); return p.Y; }   // EM_GETSCROLLPOS
        private set { var p = new Point(0, value); SendPoint(Handle, 0x4DE, IntPtr.Zero, ref p); if (Scrolled != null) Scrolled(); }
    }

    // 글을 새로 채운 뒤에 부른다. 언어마다 글꼴이 달라도 줄 높이가 같아진다.
    public void Even()
    {
        anim.Stop(); gathered = 0;
        float dpi; using (var g = CreateGraphics()) dpi = g.DpiY;
        SelectAll();
        var p = new Para { Mask = 0x100, LineRule = 4, Line = (int)Math.Round(RowHeight * 1440 / dpi), Tabs = new int[32] };
        p.Size = Marshal.SizeOf(typeof(Para));
        SendPara(Handle, 0x447, IntPtr.Zero, ref p);   // EM_SETPARAFORMAT
        Select(0, 0); Offset = 0;
    }

    // 줄 경계에 맞춘다.
    public void Snap() { anim.Stop(); Offset = Math.Min(Last, (int)Math.Round(Offset / (double)RowHeight) * RowHeight); }

    public void Wheel(int delta)
    {
        int now = Environment.TickCount;
        if (unchecked(now - wheeled) > 300 || Math.Sign(delta) != Math.Sign(gathered)) gathered = 0;
        wheeled = now;
        if (unchecked(now - stepped) < Rest) { gathered = 0; return; }   // 쭉쭉 넘어가는 휠도 한 줄씩만
        gathered += delta;
        if (Math.Abs(gathered) < 120) return;
        int row = (int)Math.Round((anim.Enabled ? to : Offset) / (double)RowHeight), goal = Math.Max(0, Math.Min(Last, (row - Math.Sign(gathered)) * RowHeight));
        gathered = 0; from = Offset;
        if (goal == from) return;
        to = goal; began = stepped = now; anim.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x20A) { Wheel((short)((long)m.WParam >> 16)); return; }
        base.WndProc(ref m);
        // 글쇠나 끌기로 움직였을 때도 스크롤 표시를 맞춘다.
        if ((m.Msg == 0x100 || m.Msg == 0x102 || (m.Msg == 0x200 && MouseButtons != MouseButtons.None)) && Scrolled != null) Scrolled();
    }

    protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }
}
