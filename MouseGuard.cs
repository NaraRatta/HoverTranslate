// 게임에서 화면을 돌릴 때처럼 마우스를 자유롭게 움직일 수 없는 동안을 알아낸다. 그동안에는 읽지도 번역하지도 않는다.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class MouseGuard : NativeWindow, IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public Point At; }
    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] static extern bool GetClipCursor(out Native.RECT r);
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] list, uint count, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input, uint what, byte[] data, ref uint size, uint header);

    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, uint step, IntPtr brush, uint flags);

    const int Tight = 60;            // 커서가 갇힌 곳이 이보다 좁으면 고정된 것으로 본다(픽셀)
    const int Pushed = 100;          // 커서는 그대로인데 마우스가 0.5초 안에 이만큼 움직였으면 고정된 것으로 본다
    const int CalmMs = 400;          // 풀린 뒤 이만큼 지나야 다시 읽는다

    readonly byte[] raw = new byte[64];
    bool listening, held;
    int moved;
    Point still, heldAt;
    DateTime windowStart, freeAt;

    public MouseGuard() { CreateHandle(new CreateParams { Parent = (IntPtr)(-3) }); }   // 보이지 않는 메시지 전용 창

    // 지금 번역을 쉬어야 하는지. 짧은 간격으로 계속 불러야 한다.
    public bool Locked(Point p, DateTime now)
    {
        bool locked = Hidden() || Caged() || Recentred(p, now);
        if (locked) { freeAt = now.AddMilliseconds(CalmMs); return true; }
        return now < freeAt;
    }

    static IntPtr lastCursor; static bool lastBlank;

    // 투명한 그림으로 바꿔서 숨긴 커서인지. 흰 바탕과 검은 바탕에 그려도 아무것도 안 보이면 빈 그림이다.
    static bool Blank(IntPtr cursor)
    {
        if (cursor == lastCursor) return lastBlank;
        bool blank = true;
        foreach (var back in new[] { Color.White, Color.Black })
            using (var b = new Bitmap(48, 48, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(back);
                    IntPtr dc = g.GetHdc();
                    bool drawn = DrawIconEx(dc, 0, 0, cursor, 0, 0, 0, IntPtr.Zero, 3);
                    g.ReleaseHdc(dc);
                    if (!drawn) return false;   // 다른 프로그램이 막 지운 커서 등
                }
                var px = Reader.Pixels(b); int v = back.R;
                for (int i = 0; i < px.Length && blank; i++) if (i % 4 != 3 && px[i] != v) blank = false;
            }
        lastCursor = cursor; lastBlank = blank;
        return blank;
    }

    static bool Hidden()
    {
        var info = new CURSORINFO { Size = Marshal.SizeOf(typeof(CURSORINFO)) };
        return GetCursorInfo(ref info) && ((info.Flags & 1) == 0 || info.Cursor == IntPtr.Zero || Blank(info.Cursor));   // 숨김 처리했거나 빈 커서로 바꾼 경우
    }

    static bool Caged()
    {
        Native.RECT r;
        return GetClipCursor(out r) && (r.R - r.L < Tight || r.B - r.T < Tight);
    }

    // 커서를 숨기지 않고 한 자리로 계속 되돌리는 게임이 있다. 마우스는 움직이는데 커서가 제자리면 그런 경우다.
    bool Recentred(Point p, DateTime now)
    {
        if (held)
        {
            if (Math.Abs(p.X - heldAt.X) <= 12 && Math.Abs(p.Y - heldAt.Y) <= 12) return true;
            held = false;
        }
        if (Math.Abs(p.X - still.X) > 3 || Math.Abs(p.Y - still.Y) > 3)
        {
            still = p; moved = 0; windowStart = now;
            Listen(false);   // 자유롭게 움직이는 동안에는 들을 필요가 없다
            return false;
        }
        Listen(true);
        if (moved > Pushed && !AtEdge(p)) { held = true; heldAt = p; moved = 0; return true; }
        if ((now - windowStart).TotalMilliseconds > 500) { moved = 0; windowStart = now; }
        return false;
    }

    // 화면이나 게임 창 끝으로 밀고 있을 때도 커서는 제자리다. 고정된 것이 아니다.
    static bool AtEdge(Point p)
    {
        var s = Screen.FromPoint(p).Bounds;
        Native.RECT r;
        if (GetClipCursor(out r)) s.Intersect(Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
        return p.X <= s.Left + 2 || p.Y <= s.Top + 2 || p.X >= s.Right - 3 || p.Y >= s.Bottom - 3;
    }

    void Listen(bool want)
    {
        if (want == listening) return;
        var d = new RAWINPUTDEVICE { Page = 1, Usage = 2, Flags = want ? 0x100u : 1u, Target = want ? Handle : IntPtr.Zero };   // INPUTSINK 또는 REMOVE
        if (RegisterRawInputDevices(new[] { d }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)))) listening = want;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xFF)
        {
            uint size = (uint)raw.Length;
            // 64비트에서 머리글은 24바이트이고, 그 뒤 12바이트와 16바이트 자리에 움직인 양이 있다.
            if (GetRawInputData(m.LParam, 0x10000003, raw, ref size, 24) != uint.MaxValue && BitConverter.ToInt32(raw, 0) == 0 && (raw[24] & 1) == 0)
                moved += Math.Abs(BitConverter.ToInt32(raw, 36)) + Math.Abs(BitConverter.ToInt32(raw, 40));
        }
        base.WndProc(ref m);
    }

    public void Dispose() { Listen(false); DestroyHandle(); }
}
