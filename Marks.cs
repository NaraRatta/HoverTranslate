// 여러 언어가 섞인 글: 번역본에서 어느 부분이 어느 언어였는지 찾아 색을 나눈다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

class Mark { public int At, Len; public string Lang; }
class Tint { public int At, Len; public Color Color; }

static class LangMarks
{
    static readonly Regex LatinRun = new Regex(@"[A-Za-z\u00C0-\u024F][A-Za-z0-9\u00C0-\u024F'’-]*(?:[ ][A-Za-z\u00C0-\u024F][A-Za-z0-9\u00C0-\u024F'’-]*)*"), AsianRun = new Regex(@"[\u3005\u3041-\u30FF\u4E00-\u9FFF]+");
    static bool Asian(string code) { return code == "ja" || code.StartsWith("zh"); }

    // 글의 양. 알파벳은 한 낱말이 여러 글자라 한 글자의 무게를 줄인다.
    public static double Weight(string s) { return s.Where(char.IsLetter).Sum(c => Script.Han(c) || Script.Kana(c) || Script.Hangul(c) ? 1.0 : 0.4); }

    // 이 문장의 언어. 주언어와 다르다고 확실히 말할 수 없으면 주언어로 본다.
    public static string LangOf(string text, string main, Func<string, bool> on)
    {
        string t = Mixed.WithoutLinks(text); int n = t.Count(char.IsLetter);
        if (n == 0) return main;
        double han = Script.Ratio(t, Script.Han), kana = Script.Ratio(t, Script.Kana), latin = (double)t.Count(c => char.IsLetter(c) && c < 0x250) / n;
        if (Asian(main) ? latin > 0.7 : han + kana > 0.5) return Languages.Detect(t, on) ?? (Asian(main) ? "en" : kana > 0 ? "ja" : "zh-CN");
        if (main.StartsWith("zh") && kana >= 0.15) return "ja";
        if (main == "ja" && kana == 0 && n >= 10 && (on("zh-CN") || on("zh-TW"))) return on("zh-CN") ? "zh-CN" : "zh-TW";
        return main;
    }

    // 문장 번역의 색 구분. word: 낱말 하나의 번역을 구하는 함수
    public static async Task<List<Mark>> Find(string whole, List<Segment> segs, string main, Func<string, bool> on, Func<string, string, Task<string>> word)
    {
        var marks = new List<Mark>(); int pos = 0, asked = 0;
        foreach (var s in segs)
        {
            int at = whole.IndexOf(s.Target, pos, StringComparison.Ordinal);
            if (s.Target.Length == 0 || at < 0) continue;
            pos = at + s.Target.Length;
            string lang = LangOf(s.Source, main, on);
            if (lang != main) { marks.Add(new Mark { At = at, Len = s.Target.Length, Lang = lang }); continue; }
            // 문장 속에 낀 다른 글자의 낱말: 번역본에 그대로 남았거나, 따로 번역한 말이 들어 있으면 그 자리다.
            var runs = (Asian(main) ? LatinRun : AsianRun).Matches(Mixed.WithoutLinks(s.Source)).Cast<Match>().Select(m => m.Value.Trim()).Where(v => v.Count(char.IsLetter) >= 2).ToList();
            int from = 0;
            foreach (var run in runs)
            {
                string l = Languages.Detect(run, on) ?? (Asian(main) ? "en" : AsianRun.IsMatch(run) && run.Any(Script.Kana) ? "ja" : "zh-CN");
                if (l == main) continue;
                string found = Has(s.Target, run) ? run : null;
                if (found == null && word != null && asked < 5)
                {
                    asked++;
                    string w = ((await word(run, l)) ?? "").Trim(" .,!?。".ToCharArray());
                    if (w.Length >= 2 && Has(s.Target, w)) found = w;
                }
                if (found == null) continue;
                int i = s.Target.IndexOf(found, from, StringComparison.OrdinalIgnoreCase);
                if (i < 0) i = s.Target.IndexOf(found, StringComparison.OrdinalIgnoreCase);
                if (marks.Any(m => m.At < at + i + found.Length && at + i < m.At + m.Len)) continue;
                marks.Add(new Mark { At = at + i, Len = found.Length, Lang = l }); from = i + found.Length;
            }
        }
        return marks.OrderBy(m => m.At).ToList();
    }
    static bool Has(string text, string part) { return text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }

    // 줄바꿈이나 빈칸만 다른 같은 글로 자리를 옮긴다.
    public static List<Mark> Move(List<Mark> marks, string from, string to)
    {
        if (marks.Count == 0 || from == to) return marks;
        var a = Enumerable.Range(0, from.Length).Where(i => !char.IsWhiteSpace(from[i])).ToList(); var b = Enumerable.Range(0, to.Length).Where(i => !char.IsWhiteSpace(to[i])).ToList();
        if (a.Count != b.Count) return new List<Mark>();
        var map = new Dictionary<int, int>(); for (int i = 0; i < a.Count; i++) map[a[i]] = b[i];
        return marks.Select(m =>
        {
            var inside = Enumerable.Range(m.At, m.Len).Where(map.ContainsKey).Select(i => map[i]).ToList();
            return inside.Count == 0 ? null : new Mark { At = inside[0], Len = inside[inside.Count - 1] - inside[0] + 1, Lang = m.Lang };
        }).Where(m => m != null).ToList();
    }
}

// 여러 색이 섞인 글을 줄바꿈해 그린다. 색이 하나뿐이면 Windows가 그리게 둔다.
static class Tinted
{
    public static readonly List<Tint> None = new List<Tint>();
    const TextFormatFlags One = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    class Line { public int At, Len; }
    static readonly Graphics Ruler = Graphics.FromHwnd(IntPtr.Zero);   // 화면 기준으로 재야 여백 없는 폭이 나온다

    static bool Breaks(char c) { return Script.NoSpace(c) || Script.Hangul(c); }

    static List<Line> Layout(string text, Font f, int width)
    {
        var size = new Dictionary<char, int>();
        Func<char, int> W = c => { int w; if (!size.TryGetValue(c, out w)) size[c] = w = TextRenderer.MeasureText(Ruler, c.ToString(), f, Size.Empty, One).Width; return w; };
        var lines = new List<Line>(); int start = 0, x = 0, cut = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n') { lines.Add(new Line { At = start, Len = i - start }); start = i + 1; x = 0; cut = -1; continue; }
            if (i > start && (text[i - 1] == ' ' || (Breaks(c) && !",.!?。、，．！？)」』”’…".Contains(c)) || (Breaks(text[i - 1]) && char.IsLetterOrDigit(c)))) cut = i;
            x += W(c);
            if (x > width && c != ' ' && i > start)
            {
                int to = cut > start ? cut : i;
                lines.Add(new Line { At = start, Len = to - start }); start = to; cut = -1;
                x = 0; for (int j = start; j <= i; j++) x += W(text[j]);
            }
        }
        lines.Add(new Line { At = start, Len = text.Length - start });
        return lines;
    }

    static int Wide(string t, Font f) { return t.Length == 0 ? 0 : TextRenderer.MeasureText(Ruler, t, f, Size.Empty, One).Width; }

    public static Size Measure(string text, Font f, int width, TextFormatFlags flags, List<Tint> tints)
    {
        if (tints.Count == 0) return TextRenderer.MeasureText(text.Length == 0 ? " " : text, f, new Size(width, 0), flags);
        var lines = Layout(text, f, width - f.Height / 2);
        return new Size(Math.Min(width, lines.Max(l => Wide(text.Substring(l.At, l.Len).TrimEnd(), f)) + f.Height / 2 + 2), lines.Count * f.Height);
    }

    public static void Draw(Graphics g, string text, Font f, Rectangle r, Color color, TextFormatFlags flags, List<Tint> tints)
    {
        if (tints.Count == 0) { TextRenderer.DrawText(g, text, f, r, color, flags); return; }
        int side = f.Height / 4;   // Windows가 그릴 때 양옆에 두는 여백
        var lines = Layout(text, f, r.Width - side * 2);
        int room = Math.Max(1, (r.Height + 2) / f.Height);
        for (int n = 0; n < lines.Count && n < room; n++)
        {
            var l = lines[n]; int len = text.Substring(l.At, l.Len).TrimEnd().Length; bool more = n == room - 1 && lines.Count > room;
            int dots = more ? Wide("…", f) : 0;
            while (more && len > 0 && Wide(text.Substring(l.At, len), f) + dots > r.Width - side * 2) len--;
            int x = r.Left + side;
            if ((flags & TextFormatFlags.HorizontalCenter) != 0) x = r.Left + (r.Width - Wide(text.Substring(l.At, len), f) - dots) / 2;
            for (int i = l.At, end = l.At + len; i < end;)
            {
                var t = tints.FirstOrDefault(m => i >= m.At && i < m.At + m.Len);
                int to = t != null ? Math.Min(end, t.At + t.Len) : tints.Where(m => m.At > i && m.At < end).Select(m => m.At).DefaultIfEmpty(end).Min();
                string part = text.Substring(i, to - i);
                TextRenderer.DrawText(g, part, f, new Point(x, r.Top + n * f.Height), t != null ? t.Color : color, One);
                x += Wide(part, f); i = to;
            }
            if (more) TextRenderer.DrawText(g, "…", f, new Point(x, r.Top + n * f.Height), color, One);
        }
    }
}
