// 번역용 마우스. 실제 마우스는 제자리에 붙잡아 두고(게임의 설명 창이 그대로 떠 있게), 손으로 움직이는 만큼 그림만 움직여 그 아래 글을 읽게 한다.
// 좌클릭이나 우클릭을 하면 실제 마우스가 그림 자리로 옮겨 와 다시 하나가 된다. 붙잡는 동안에만 마우스 신호를 받고, 다른 프로그램은 건드리지 않는다.
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

class SecondMouse : IDisposable
{
    const int Move = 0x200, LeftDown = 0x201, RightDown = 0x204, Key = 0x312;

    [StructLayout(LayoutKind.Sequential)] struct MouseInfo { public Point At; public uint Data, Flags, Time; public IntPtr Extra; }
    delegate IntPtr HookProc(int code, IntPtr msg, ref MouseInfo info);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, ref MouseInfo info);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

    readonly object gate = new object();
    Point spot; bool on, landing, moving; int waitUp; DateTime waitFrom;   // waitUp: 합칠 때 누른 단추를 떼는 신호. 이것까지 막아야 게임이 클릭으로 알지 않는다
    Arrow arrow; IntPtr hook, front; HookProc proc; System.Windows.Forms.Timer watch; int lost;

    public bool On { get { lock (gate) return on || landing; } }
    public Point Spot { get { lock (gate) return spot; } }

    // 화면이 바쁠 때도 마우스가 끊기지 않게, 신호를 받는 일과 그림은 따로 도는 스레드가 맡는다.
    void Prepare()
    {
        if (arrow != null) return;
        var ready = new ManualResetEvent(false);
        var t = new Thread(() =>
        {
            arrow = new Arrow(); var h = arrow.Handle; proc = OnMouse;
            arrow.Escaped += Stop;
            watch = new System.Windows.Forms.Timer { Interval = 100 }; watch.Tick += (s, e) => Watch();
            ready.Set(); Application.Run();
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "SecondMouse" };
        t.SetApartmentState(ApartmentState.STA); t.Start(); ready.WaitOne(); ready.Dispose();
    }

    public bool Start()
    {
        Prepare();
        return (bool)arrow.Invoke((Func<bool>)(() =>
        {
            lock (gate)
            {
                if (on || landing || waitUp != 0) return on;
                Point p; if (!GetCursorPos(out p) || !Hook()) return false;
                spot = p; on = true;
            }
            front = Native.GetForegroundWindow(); lost = 0;
            arrow.Open(spot, Native.ScaleAt(spot)); watch.Start();
            return true;
        }));
    }

    // 그림만 치운다. 실제 마우스는 붙잡아 둔 자리에 그대로 있다.
    public void Stop()
    {
        lock (gate) { if (!on) return; on = false; }
        arrow.BeginInvoke((Action)Close);
    }

    bool Hook()
    {
        if (hook == IntPtr.Zero) hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);
        return hook != IntPtr.Zero;
    }

    void Close()
    {
        lock (gate)
        {
            if (on) return;
            arrow.Close2();
            if (waitUp != 0) return;
            watch.Stop();
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        }
    }

    IntPtr OnMouse(int code, IntPtr msg, ref MouseInfo info)
    {
        Point real;
        if (code == 0 && GetCursorPos(out real) && Take(msg.ToInt32(), info.At, real)) return (IntPtr)1;
        return CallNextHookEx(hook, code, msg, ref info);
    }

    // 마우스 신호 하나를 처리한다. at: 이 신호대로라면 실제 마우스가 갈 자리, real: 지금 자리. true면 게임에 전하지 않는다.
    bool Take(int msg, Point at, Point real)
    {
        lock (gate)
        {
            if (waitUp != 0)
            {
                if (msg != waitUp) return false;
                waitUp = 0; Post(Close); return true;
            }
            if (!on) return false;
            if (msg == Move)
            {
                spot = Inside(new Point(spot.X + at.X - real.X, spot.Y + at.Y - real.Y));
                if (!moving) { moving = true; Post(Follow); }
                return true;
            }
            if (msg != LeftDown && msg != RightDown) return false;   // 휠과 다른 단추는 그대로 게임으로 간다
            on = false; landing = true; waitUp = msg + 1; waitFrom = DateTime.UtcNow; Post(Land);
            return true;
        }
    }

    void Post(Action a) { if (arrow != null) arrow.BeginInvoke(a); }

    void Follow() { Point p; lock (gate) { moving = false; if (!on) return; p = spot; } arrow.Put(p); }

    // 실제 마우스를 그림 자리로 옮기고 그림을 치운다.
    void Land()
    {
        Point p = Spot; SetCursorPos(p.X, p.Y);
        lock (gate) landing = false;
        Close();
    }

    // 화면 밖으로 나가지 않게 한다.
    static Point Inside(Point p)
    {
        var all = Screen.AllScreens; if (all.Any(s => s.Bounds.Contains(p))) return p;
        var b = Screen.FromPoint(p).Bounds;
        return new Point(Math.Max(b.Left, Math.Min(p.X, b.Right - 1)), Math.Max(b.Top, Math.Min(p.Y, b.Bottom - 1)));
    }

    // 다른 창으로 넘어가면 저절로 푼다. 단추를 떼는 신호를 놓쳤을 때도 오래 기다리지 않는다.
    void Watch()
    {
        lock (gate) if (waitUp != 0 && (DateTime.UtcNow - waitFrom).TotalSeconds > 5) waitUp = 0;
        if (!On) { Close(); return; }
        var now = Native.GetForegroundWindow(); uint pid = 0; if (now != IntPtr.Zero) GetWindowThreadProcessId(now, out pid);
        lost = now == front || pid == GetCurrentProcessId() ? 0 : now == IntPtr.Zero ? lost + 1 : 99;
        if (lost > 5) { Stop(); return; }
        arrow.Raise();
    }

    public void Dispose()
    {
        if (arrow == null) return;
        lock (gate) { on = landing = false; waitUp = 0; }
        try { arrow.Invoke((Action)(() => { Close(); watch.Dispose(); arrow.Dispose(); Application.ExitThread(); })); } catch (InvalidOperationException) { }
        arrow = null;
    }

    // 마우스 그림. 클릭은 통과하고, 글자를 읽을 때 방해되지 않게 화면 캡처에는 늘 나오지 않는다.
    class Arrow : Form
    {
        static readonly Color Clear = Color.FromArgb(255, 0, 254);
        const int Edge = 2; float size = 1;
        public event Action Escaped;

        public Arrow()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            BackColor = TransparencyKey = Clear; DoubleBuffered = true; Text = "번역용 마우스";
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x8 | 0x20 | 0x80 | 0x08000000; return cp; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.SetWindowDisplayAffinity(Handle, 0x11u); }

        public void Open(Point p, float scale)
        {
            size = scale * 1.5f; Bounds = new Rectangle(p.X - Edge, p.Y - Edge, (int)(14 * size) + Edge * 2, (int)(22 * size) + Edge * 2);
            Native.RegisterHotKey(Handle, 1, 0x4000u, 0x1B);
            Invalidate(); Show(); Raise();
        }
        public void Close2() { if (!Visible) return; Hide(); Native.UnregisterHotKey(Handle, 1); }
        public void Put(Point p) { Native.SetWindowPos(Handle, IntPtr.Zero, p.X - Edge, p.Y - Edge, 0, 0, 0x15); }
        public void Raise() { Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var at = new[] { new PointF(0, 0), new PointF(0, 17), new PointF(4, 13.4f), new PointF(6.8f, 20), new PointF(9.6f, 18.8f), new PointF(6.9f, 12.4f), new PointF(12, 12.4f) }.Select(p => new PointF(p.X * size + Edge, p.Y * size + Edge)).ToArray();
            using (var fill = new SolidBrush(Color.FromArgb(26, 115, 232))) e.Graphics.FillPolygon(fill, at);
            using (var line = new Pen(Color.White, Math.Max(1, (float)Math.Round(size)))) e.Graphics.DrawPolygon(line, at);
        }
        protected override void WndProc(ref Message m) { if (m.Msg == Key && Escaped != null) { Escaped(); return; } base.WndProc(ref m); }
    }
}
