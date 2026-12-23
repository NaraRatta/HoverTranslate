// 용어집과 번역 기록. 설정 파일과 같은 폴더에 글자 파일로 저장하고, 밖으로 보내지 않는다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

static class Table
{
    static string Pack(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n").Replace("\t", "\\t"); }
    static string Unpack(string s) { return Regex.Replace(s, @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value == "t" ? "\t" : m.Groups[1].Value); }
    public static string Row(params string[] cells) { return string.Join("\t", cells.Select(Pack)); }

    public static List<string[]> Load(string file)
    {
        try { return File.ReadAllLines(file, Encoding.UTF8).Select(l => l.Split('\t').Select(Unpack).ToArray()).ToList(); }
        catch (IOException) { return new List<string[]>(); }
        catch (UnauthorizedAccessException) { return new List<string[]>(); }
    }

    // 쓰다가 꺼져도 원래 파일이 남도록 새 파일에 다 쓴 뒤 바꾼다.
    public static bool Save(string file, IEnumerable<string> rows)
    {
        try
        {
            string temp = file + ".new";
            File.WriteAllLines(temp, rows, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

class Term { public string Lang, Target, Source, Meaning; }

static class Glossary
{
    public static List<Term> All = new List<Term>();
    public static int Version;   // 바뀔 때마다 늘어나서, 옛 번역을 다시 쓰지 않게 한다
    static string FilePath { get { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)), "glossary.txt"); } }

    public static void Load() { All = Table.Load(FilePath).Where(c => c.Length >= 4 && c[2].Length > 0).Select(c => new Term { Lang = c[0], Target = c[1], Source = c[2], Meaning = c[3] }).ToList(); Version++; }
    static bool Save() { Version++; return Table.Save(FilePath, All.Select(t => Table.Row(t.Lang, t.Target, t.Source, t.Meaning))); }

    // 같은 언어의 같은 낱말이 있으면 바꾼다.
    public static bool Put(Term t, Term old)
    {
        All.RemoveAll(x => x == old || (x.Lang == t.Lang && x.Target == t.Target && string.Equals(x.Source, t.Source, StringComparison.OrdinalIgnoreCase)));
        All.Add(t);
        return Save();
    }
    public static bool Remove(ICollection<Term> gone) { All.RemoveAll(gone.Contains); return Save(); }

    // 알파벳 낱말은 다른 낱말의 일부가 아닐 때만, 한자와 가나는 들어 있기만 하면 찾은 것으로 본다.
    static Regex Pattern(string term)
    {
        string p = Regex.Replace(Regex.Escape(term), @"(\\ )+", @"\s*");
        if (Latin(term[0])) p = @"(?<![A-Za-z\u00C0-\u024F0-9])" + p;
        if (Latin(term[term.Length - 1])) p += @"(?![A-Za-z\u00C0-\u024F0-9])";
        return new Regex(p, RegexOptions.IgnoreCase);
    }
    static bool Latin(char c) { return char.IsLetterOrDigit(c) && c < 0x250; }
    static bool Asian(string code) { return code == "ja" || code.StartsWith("zh"); }

    // 글에 용어집 낱말이 있으면 그 낱말에 정해 둔 언어. 글자 종류가 다른 언어(중국어 글 속 영어 낱말)로는 바꾸지 않는다.
    public static string LangOf(string text, string guess, string target, Func<string, bool> on)
    {
        bool asian = Script.Ratio(text, Script.Han) + Script.Ratio(text, Script.Kana) >= 0.3;
        var hit = All.Where(t => t.Target == target && on(t.Lang) && Asian(t.Lang) == asian && Languages.Latin(t.Lang) != asian && Pattern(t.Source).IsMatch(text)).OrderByDescending(t => t.Source.Length).ToList();
        return hit.Count == 0 || hit.Any(t => t.Lang == guess) ? guess : hit[0].Lang;
    }

    // 이 글에 쓸 낱말들. 긴 것부터 찾고, 이미 찾은 낱말의 일부는 뺀다.
    public static List<Term> For(string text, string lang, string target)
    {
        var list = new List<Term>(); string rest = text;
        foreach (var t in All.Where(t => t.Target == target && (t.Lang == lang || (Asian(lang) && Languages.Latin(t.Lang)))).OrderByDescending(t => t.Source.Length))
        {
            var p = Pattern(t.Source);
            if (!p.IsMatch(rest)) continue;
            rest = p.Replace(rest, "\u0001"); list.Add(t);
            if (list.Count == 30) break;
        }
        return list;
    }

    public static string Exact(string text, string lang, string target)
    {
        string s = text.Trim(" .,:;!?。、！？".ToCharArray());
        var t = All.FirstOrDefault(x => x.Lang == lang && x.Target == target && string.Equals(x.Source, s, StringComparison.OrdinalIgnoreCase));
        return t == null ? null : t.Meaning;
    }

    // 모델이 원문 낱말을 그대로 남겨 두었으면 정해 둔 말로 바꾼다.
    public static string Enforce(string result, List<Term> used)
    {
        foreach (var t in used) { string m = t.Meaning; if (!result.Contains(m)) result = Pattern(t.Source).Replace(result, x => m); }
        return result;
    }
}

class Record { public DateTime At; public string Lang, Source, Target, Before = ""; public bool Edited; }

static class History
{
    const int Most = 5000;
    public static List<Record> All = new List<Record>();   // 오래된 것부터
    static bool dirty; static DateTime dirtyAt;
    static string FilePath { get { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)), "history.txt"); } }

    public static void Load()
    {
        All = new List<Record>();
        foreach (var c in Table.Load(FilePath))
        {
            long at;
            if (c.Length >= 6 && long.TryParse(c[0], out at) && at > 0 && at < DateTime.MaxValue.Ticks) All.Add(new Record { At = new DateTime(at), Lang = c[1], Edited = c[2] == "edit", Source = c[3], Target = c[4], Before = c[5] });
        }
    }

    // 같은 글을 다시 번역하면 새로 쌓지 않고 맨 위로 올린다.
    public static void Add(string lang, string source, string target, Func<string, string, bool> alike)
    {
        All.RemoveAll(r => !r.Edited && r.Lang == lang && r.Source == source);
        var last = All.LastOrDefault(r => !r.Edited);
        if (last != null && last.Lang == lang && DateTime.Now - last.At < TimeSpan.FromMinutes(1) && alike(last.Source, source)) All.Remove(last);
        All.Add(new Record { At = DateTime.Now, Lang = lang, Source = source, Target = target });
        if (All.Count > Most) All.RemoveRange(0, All.Count - Most);
        Touch();
    }

    public static void Put(Record r) { r.At = DateTime.Now; All.Remove(r); All.Add(r); Touch(); }
    public static void Remove(ICollection<Record> gone) { var set = new HashSet<Record>(gone); All.RemoveAll(set.Contains); Touch(); Flush(true); }

    static void Touch() { if (!dirty) dirtyAt = DateTime.UtcNow; dirty = true; }

    // 번역할 때마다 디스크에 쓰지 않도록 몇 초씩 모아서 저장한다.
    public static void Flush(bool now)
    {
        if (!dirty || (!now && DateTime.UtcNow - dirtyAt < TimeSpan.FromSeconds(5))) return;
        dirtyAt = DateTime.UtcNow;
        if (Table.Save(FilePath, All.Select(r => Table.Row(r.At.Ticks.ToString(), r.Lang, r.Edited ? "edit" : "auto", r.Source, r.Target, r.Before)))) dirty = false;
    }
}

// 컴퓨터를 켤 때 함께 실행하기. 설정 창 없이 바로 번역을 켠다.
static class AutoStart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Entry = "HoverTranslate";
    static string Command { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --background"; } }

    public static bool On
    {
        get { try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Entry) != null; } catch (Exception) { return false; } }
    }

    public static bool Set(bool on)
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key)) { if (on) k.SetValue(Entry, Command); else k.DeleteValue(Entry, false); }
            return true;
        }
        catch (Exception) { return false; }
    }

    // 앱 폴더를 옮겨서 등록해 둔 파일이 없어졌으면 새 위치로 고친다.
    public static void Repair()
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key))
            {
                string v = k == null ? null : k.GetValue(Entry) as string;
                if (v != null && !File.Exists(v.Split('"').ElementAtOrDefault(1) ?? "")) Set(true);
            }
        }
        catch (Exception) { }
    }
}
