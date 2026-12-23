// 마우스 아래 화면이 영상처럼 계속 움직이는지 알아낸다. 움직이는 동안에는 되풀이해 읽어도 그대로인 글자만 번역한다.
// 영상 바로 옆의 멈춘 글자, 깜빡이는 커서, 움직이는 이모티콘 옆 글자는 막지 않도록 마우스 둘레의 바뀐 넓이를 본다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

class MotionGuard
{
    const int Across = 6, Down = 4;      // 둘레를 나누는 칸
    const int Shade = 16;                // 이보다 적게 바뀐 색은 압축 잡음으로 본다
    byte[] before; Rectangle at;
    readonly List<DateTime> changes = new List<DateTime>();
    DateTime sampled, since, latest;
    int compared;

    public bool Moving { get; private set; }
    public bool Ready { get { return compared >= 4; } }   // 움직이는지 판단할 만큼 지켜봤는지

    // 짧은 간격으로 계속 부른다. idle: 이미 읽은 자리라 천천히 지켜봐도 된다.
    public void Watch(Point p, float scale, DateTime now, bool idle)
    {
        int w = (int)(240 * scale), h = (int)(120 * scale);
        var area = Rectangle.Intersect(new Rectangle(p.X - w / 2, p.Y - h / 2, w, h), SystemInformation.VirtualScreen);
        if (area != at) { at = area; before = null; compared = 0; changes.Clear(); Moving = false; }
        if (area.Width < 24 || area.Height < 16) { compared = 4; return; }
        if (idle && !Moving && changes.Count == 0 && (now - sampled).TotalMilliseconds < 240) return;
        sampled = now;
        byte[] px; using (var shot = Reader.Capture(area)) px = Reader.Pixels(shot);
        if (before != null)
        {
            compared++;
            // 눈에 띄게 달라졌을 때만 기준 화면을 바꿔, 아주 천천히 움직이는 화면도 쌓여서 드러나게 한다.
            if (Changed(before, area.Width, Point.Empty, px, area.Width, area.Size, true)) { changes.Add(now); before = px; }
        }
        else before = px;
        changes.RemoveAll(t => (now - t).TotalMilliseconds > 800);
        bool just = changes.Count > 0 && changes[changes.Count - 1] == now;
        // 한두 번 바뀐 것은 마우스를 올려 색이 변한 단추 같은 것이다.
        if (!Moving && changes.Count >= 3) { Moving = true; since = latest = now; }
        else if (Moving && just) latest = now;
        // 오래 움직인 화면은 잠깐 멈춘 장면에서 번역이 깜빡이지 않게 더 기다린다.
        if (Moving && (now - latest).TotalMilliseconds > ((latest - since).TotalMilliseconds > 1000 ? 1000 : 500)) { Moving = false; changes.Clear(); }
    }

    // 글자를 읽는 사이에 그 글자 자리가 바뀌었다.
    public void Mark(DateTime now) { if (!Moving) { Moving = true; since = now; } latest = now; }

    // a의 from 자리에서 시작하는 size 넓이와 b를 비교해, 열에 넷 넘는 칸이 바뀌었으면 true
    // around: 가운데(마우스 자리) 네 칸 중 셋도 바뀌어야 한다. 영상 바로 옆에 있는 글자를 구별한다.
    public static bool Changed(byte[] a, int aw, Point from, byte[] b, int bw, Size size, bool around = false)
    {
        var seen = new int[Across * Down]; var diff = new int[Across * Down];
        for (int y = 0; y < size.Height; y += 3)
            for (int x = 0; x < size.Width; x += 3)
            {
                int i = ((y + from.Y) * aw + x + from.X) * 4, j = (y * bw + x) * 4, c = y * Down / size.Height * Across + x * Across / size.Width;
                seen[c]++;
                if (Math.Abs(a[i] - b[j]) > Shade || Math.Abs(a[i + 1] - b[j + 1]) > Shade || Math.Abs(a[i + 2] - b[j + 2]) > Shade) diff[c]++;
            }
        Func<int, bool> on = c => diff[c] > 0 && diff[c] * 20 >= seen[c];
        if (around && new[] { 8, 9, 14, 15 }.Count(on) < 3) return false;
        return Enumerable.Range(0, seen.Length).Count(on) * 10 >= seen.Count(n => n > 0) * 4;
    }
}
