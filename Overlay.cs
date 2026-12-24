// 번역 창들이 화면 캡처(녹화, 화면 공유, 스크린샷)에 나오게 할지와, 관리자 권한으로 실행 중인지를 다룬다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

static class Overlay
{
    static readonly List<Form> all = new List<Form>();
    public static bool Shown { get; private set; }   // 캡처에 나오는지

    // 창 핸들이 만들어질 때 부른다. 캡처에 나오게 두면 화면을 읽을 때 Over로 우리 창 자리를 뺀다.
    public static void Add(Form f)
    {
        if (!all.Contains(f)) { all.Add(f); f.Disposed += (s, e) => all.Remove(f); }
        Apply(f);
    }
    static void Apply(Form f) { Native.SetWindowDisplayAffinity(f.Handle, Shown ? 0u : 0x11u); }
    public static void Show(bool yes)
    {
        if (Shown == yes) return;
        Shown = yes;
        foreach (var f in all.Where(f => f.IsHandleCreated)) Apply(f);
    }

    // 캡처에 찍힌 우리 창들의 자리(area 기준). 테두리 창은 테두리만.
    public static List<Rectangle> Over(Rectangle area)
    {
        var list = new List<Rectangle>();
        if (!Shown) return list;
        foreach (var f in all.Where(f => f.Visible))
        {
            var b = f.Bounds; var parts = new[] { b };
            if (f is FocusFrame)
            {
                int n = ((FocusFrame)f).Line;
                parts = new[] { new Rectangle(b.X, b.Y, b.Width, n), new Rectangle(b.X, b.Bottom - n, b.Width, n), new Rectangle(b.X, b.Y, n, b.Height), new Rectangle(b.Right - n, b.Y, n, b.Height) };
            }
            foreach (var p in parts)
            {
                var r = Rectangle.Intersect(p, area); if (r.Width <= 0 || r.Height <= 0) continue;
                r.Offset(-area.X, -area.Y); list.Add(r);
            }
        }
        return list;
    }

    // 우리 창에 가린 곳을 빼고 두 화면이 같은지
    public static bool Same(byte[] a, byte[] b, Rectangle area)
    {
        var over = Over(area);
        if (over.Count == 0 || a.Length != b.Length) return a.SequenceEqual(b);
        for (int y = 0, i = 0; y < area.Height; y++)
            for (int x = 0; x < area.Width; x++, i += 4)
                if ((a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) && !over.Any(r => r.Contains(x, y))) return false;
        return true;
    }
}

// Windows는 관리자 권한 창이 앞에 있을 때 누른 키를 일반 권한 앱에 알려주지 않는다.
static class Admin
{
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int used);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    static bool? me;
    public static bool Me
    {
        get
        {
            if (me == null) using (var id = WindowsIdentity.GetCurrent()) me = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            return me.Value;
        }
    }

    // 관리자 권한으로 실행 중인 창이면 그 프로그램 이름, 아니면 null
    public static string Owner(IntPtr window)
    {
        uint pid; GetWindowThreadProcessId(window, out pid); if (pid == 0) return null;
        IntPtr p = OpenProcess(0x1000, false, pid), t = IntPtr.Zero; if (p == IntPtr.Zero) return null;
        try
        {
            int on, used;
            if (!OpenProcessToken(p, 8, out t) || !GetTokenInformation(t, 20, out on, 4, out used) || on == 0) return null;
            try { using (var q = Process.GetProcessById((int)pid)) return q.ProcessName; } catch (ArgumentException) { return null; } catch (InvalidOperationException) { return null; }
        }
        finally { if (t != IntPtr.Zero) CloseHandle(t); CloseHandle(p); }
    }

    // 관리자 권한으로 새로 켠다. Windows 확인 창에서 거절하면 false. 새 앱은 이 앱이 꺼지기를 기다렸다가 바로 번역을 시작한다.
    public static bool Restart()
    {
        try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--start --after " + Process.GetCurrentProcess().Id) { Verb = "runas", UseShellExecute = true, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory }); return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
