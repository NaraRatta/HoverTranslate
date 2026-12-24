// 번역보조 묶음. 파일 하나에 낱말을 여러 개 적어 두고, 파일마다 켜고 끈다.
// 앱에 든 묶음은 basic 폴더(업데이트할 때 바뀐다), 사용자가 만들거나 가져온 묶음은 설정 옆 packs 폴더에 있다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

class Term
{
    public string Lang, Target, Source, Meaning; public bool Alone; public Pack From;
    Regex pattern; string key;

    // 알파벳 낱말은 다른 낱말의 일부가 아닐 때만, 한자와 가나는 들어 있기만 하면 찾은 것으로 본다. 따옴표로 묶은 말(Alone)은 앞뒤에 다른 글자가 없어야 한다.
    public Regex Pattern
    {
        get
        {
            if (pattern != null) return pattern;
            string p = Regex.Replace(Regex.Escape(Source), @"(\\ )+", @"\s*").Replace("-", "[-‐‑–—]").Replace("ー", "[ー一―—－-]");   // 긴소리표는 줄표나 한자 一로 잘못 읽힐 때가 많다
            if (Source.Length >= 4 && Regex.IsMatch(Source, "[a-rt-z]$")) p += "(?:e?s)?";   // 영어 복수형도 같은 낱말로 본다
            if (Alone) p = @"(?<![\p{L}\p{N}])" + p + @"(?![\p{L}\p{N}])";
            else
            {
                if (Latin(Source[0])) p = @"(?<![A-Za-z\u00C0-\u024F0-9])" + p;
                if (Latin(Source[Source.Length - 1])) p += @"(?![A-Za-z\u00C0-\u024F0-9])";
            }
            return pattern = new Regex(p, RegexOptions.IgnoreCase);
        }
    }
    static bool Latin(char c) { return char.IsLetterOrDigit(c) && c < 0x250; }

    // 글에 이 낱말이 있는지. 낱말에서 모양이 바뀌지 않는 가장 긴 토막이 없으면 바로 넘어가서, 낱말이 수만 개여도 정규식은 몇 개만 만든다.
    public bool In(string text)
    {
        if (key == null) key = Source.Split(' ', '-', 'ー').OrderByDescending(x => x.Length).First();
        return text.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 && Pattern.IsMatch(text);
    }
}

class Pack
{
    // English, Words: 더 받기에서 찾을 때 쓰는 영어 이름과 다른 이름들. From, FromMark: 깃허브에서 받은 묶음이면 그 파일 이름과 받았을 때의 내용 표시
    public string Id, FilePath, Text = "", Name, Note = "", English = "", Words = "", Target = "ko", From, FromMark; public bool Basic, On = true, Chat; public int Count;
    public readonly List<Term> Terms = new List<Term>();
    public readonly List<string> Problems = new List<string>();

    static string Plain(string s) { return s.Replace(" ", "").ToLowerInvariant(); }
    static string[] Codes(string name)
    {
        string n = Plain(name);
        if (n == "중국어" || n == "zh") return new[] { "zh-CN", "zh-TW" };
        return Languages.All.Where(l => Plain(l.Name) == n || l.Code.ToLowerInvariant() == n || Plain(l.English) == n).Select(l => l.Code).Take(1).ToArray();
    }

    // 틀린 줄이 있어도 나머지는 쓴다. 틀린 줄은 Problems에 적는다.
    public static Pack Parse(string text, string name)
    {
        var p = new Pack { Text = text, Name = name }; string[] codes = null; bool section = false; int n = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            n++;
            string line = raw.Trim('\uFEFF', ' ', '\t'); int tab = line.IndexOf('\t');
            if (line.Length == 0 || line[0] == '#') continue;
            if (tab < 0)
            {
                var h = section ? Match.Empty : Regex.Match(line, @"^(이름|영어 이름|찾는 말|설명|번역|말투)\s*[:：]\s*(.*)$");
                if (h.Success)
                {
                    string v = h.Groups[2].Value.Trim();
                    if (h.Groups[1].Value == "이름") { if (v.Length > 0) p.Name = v.Length > 60 ? v.Substring(0, 60) : v; }
                    else if (h.Groups[1].Value == "설명") p.Note = v;
                    else if (h.Groups[1].Value == "영어 이름") p.English = v;
                    else if (h.Groups[1].Value == "찾는 말") p.Words = v;
                    else if (h.Groups[1].Value == "말투") p.Chat = v == "채팅";
                    else { var t = Codes(v); if (t.Length > 0) p.Target = t[0]; else p.Problems.Add(n + "번째 줄: '" + v + "'은(는) 모르는 언어입니다."); }
                    continue;
                }
                var s = Regex.Match(line, @"^\[(.+)\]$");
                if (s.Success)
                {
                    section = true; codes = Codes(s.Groups[1].Value);
                    if (codes.Length == 0) p.Problems.Add(n + "번째 줄: '" + s.Groups[1].Value + "'은(는) 모르는 언어입니다. 예: [일본어]");
                    continue;
                }
            }
            int cut = tab >= 0 ? tab : line.IndexOf(" = "), wide = 1;
            if (tab < 0) { if (cut >= 0) wide = 3; else cut = line.IndexOf('='); }
            string a = cut < 0 ? "" : line.Substring(0, cut).Trim(), b = cut < 0 ? "" : line.Substring(cut + wide).Trim(); bool alone = false;
            var q = Regex.Match(a, "^[\"“”](.+)[\"“”]$");
            if (q.Success) { alone = true; a = q.Groups[1].Value.Trim(); }
            else if (a.StartsWith("\\")) a = a.Substring(1);
            if (a.Length == 0 || b.Length == 0) { p.Problems.Add(n + "번째 줄: '원문 = 번역할 말' 모양으로 적어 주세요."); continue; }
            if (a.Length > 100 || b.Length > 100) { p.Problems.Add(n + "번째 줄: 너무 깁니다. 100글자까지 됩니다."); continue; }
            if (!section) { p.Problems.Add(n + "번째 줄: 위에 [일본어]처럼 원문의 언어를 먼저 적어 주세요."); continue; }
            if (codes.Length == 0) continue;
            if (p.Count >= Packs.MaxTerms) { p.Problems.Add("낱말은 " + Packs.MaxTerms + "개까지만 씁니다."); break; }
            p.Count++;
            foreach (var c in codes) if (c != p.Target) p.Terms.Add(new Term { Lang = c, Target = p.Target, Source = a, Meaning = b, Alone = alone, From = p });
        }
        return p;
    }
}

static class Packs
{
    // 받아 두는 묶음 수에는 제한이 없고, 한꺼번에 켜는 수만 제한한다.
    public const int MaxOn = 5, MaxTerms = 20000, MaxBytes = 4 << 20;
    public static string Limit { get { return "이미 " + MaxOn + "개를 켜 두어서 꺼 두었습니다. 쓰려면 다른 묶음을 끄고 켜 주세요."; } }
    public static bool Full { get { return All.Count(p => p.On) >= MaxOn; } }
    public static List<Pack> All = new List<Pack>();
    static string Home { get { return Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)); } }
    public static string Dir { get { return Path.Combine(Home, "packs"); } }
    static string BasicDir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "basic"); } }
    static string GotList { get { return Path.Combine(Dir, "got.list"); } }
    static string OffList { get { return Path.Combine(Dir, "off.list"); } }

    // 메모장에서 옛 방식(ANSI)으로 저장한 파일도 읽는다.
    public static string Read(string file)
    {
        if (new FileInfo(file).Length > MaxBytes) throw new InvalidDataException("파일이 너무 큽니다. 4MB까지 됩니다.");
        var b = File.ReadAllBytes(file);
        if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))) return (b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(b).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.Default.GetString(b); }
    }

    public static void Load()
    {
        Migrate();
        HashSet<string> off;
        try { off = new HashSet<string>(File.ReadAllLines(OffList, Encoding.UTF8), StringComparer.OrdinalIgnoreCase); }
        catch (IOException) { off = new HashSet<string>(); } catch (UnauthorizedAccessException) { off = new HashSet<string>(); }
        var got = Table.Load(GotList).Where(c => c.Length >= 3).ToList();
        var list = new List<Pack>();
        foreach (bool basic in new[] { false, true })
        {
            string dir = basic ? BasicDir : Dir;
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.txt").OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
                try
                {
                    var p = Pack.Parse(Read(f), Path.GetFileNameWithoutExtension(f));
                    p.FilePath = f; p.Basic = basic; p.Id = (basic ? "basic/" : "") + Path.GetFileName(f); p.On = !off.Contains(p.Id); list.Add(p);
                    var g = basic ? null : got.FirstOrDefault(c => string.Equals(c[0], p.Id, StringComparison.OrdinalIgnoreCase)); if (g != null) { p.From = g[1]; p.FromMark = g[2]; }
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        // 너무 많이 켜져 있으면 지금까지 켜 두었던 것을 먼저 남기고 나머지는 끈다.
        var extra = list.Where(p => p.On).OrderBy(p => All.Any(x => x.On && x.Id == p.Id) ? 0 : 1).Skip(MaxOn).ToList();
        foreach (var p in extra) p.On = false;
        All = list; if (extra.Count > 0) SaveOff();
        Glossary.Rebuild();
    }

    // 예전 용어집(glossary.txt)을 묶음 파일로 옮긴다. 원래 파일은 이름만 바꿔 남겨 둔다.
    static void Migrate()
    {
        string old = Path.Combine(Home, "glossary.txt");
        if (!File.Exists(old)) return;
        var rows = Table.Load(old).Where(c => c.Length >= 4 && c[2].Trim().Length > 0 && c[3].Trim().Length > 0).ToList();
        foreach (var g in rows.GroupBy(c => c[1]))
        {
            var t = new StringBuilder("이름: 내 용어집" + (g.Key == "ko" ? "" : " (" + Languages.Get(g.Key).Name + "로)") + "\n번역: " + Languages.Get(g.Key).Name + "\n");
            foreach (var l in g.GroupBy(c => c[0]))
            {
                t.Append("\n[" + Languages.Get(l.Key).Name + "]\n");
                foreach (var c in l) { string a = OneLine(c[2]), b = OneLine(c[3]); t.Append((a[0] == '#' || a[0] == '"' || a[0] == '“' || a[0] == '”' || a[0] == '\\' || a[0] == '[' ? "\\" : "") + a + (a.Contains("=") ? "\t" : " = ") + b + "\n"); }
            }
            if (Create(t.ToString(), false) == null) return;   // 쓸 수 없으면 원래 파일을 그대로 둔다
        }
        try { string keep = old + ".old"; if (File.Exists(keep)) File.Delete(keep); File.Move(old, keep); }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    static string OneLine(string s) { return Regex.Replace(s, @"\s+", " ").Trim(); }

    static bool Write(string file, string text)
    {
        try { Directory.CreateDirectory(Dir); } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        return Table.Save(file, text.Replace("\r", "").TrimEnd('\n').Split('\n'));
    }

    // 새 묶음 파일을 만든다. 이미 켤 수 있는 만큼 켜 두었으면 꺼진 채로 만든다. 쓸 수 없으면 null
    public static Pack Create(string text, bool loaded = true)
    {
        var p = Pack.Parse(text, "새 묶음");
        string name = new string(p.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (name.Length == 0 || Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) name = "묶음 " + name;
        string file = Path.Combine(Dir, name + ".txt");
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(Dir, name + " (" + i + ").txt");
        if (!Write(file, text)) return null;
        p.FilePath = file; p.Id = Path.GetFileName(file); p.On = !Full;
        All.Insert(All.Count(x => !x.Basic), p); if (loaded) { SaveOff(); SaveGot(); } Glossary.Rebuild();
        return p;
    }

    public static bool Save(Pack p, string text)
    {
        if (p.Basic || !Write(p.FilePath, text)) return false;
        var n = Pack.Parse(text, Path.GetFileNameWithoutExtension(p.FilePath));
        n.FilePath = p.FilePath; n.Id = p.Id; n.On = p.On; n.From = p.From; n.FromMark = p.FromMark; All[All.IndexOf(p)] = n; Glossary.Rebuild();
        return true;
    }

    public static bool Delete(Pack p)
    {
        if (p.Basic) return false;
        try { File.Delete(p.FilePath); } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        All.Remove(p); SaveOff(); SaveGot(); Glossary.Rebuild(); return true;
    }

    public static bool Turn(Pack p, bool on) { if (on && !p.On && Full) return false; p.On = on; Glossary.Rebuild(); return SaveOff(); }
    static bool SaveOff() { return Write(OffList, string.Join("\n", All.Where(p => !p.On).Select(p => p.Id))); }

    static bool SaveGot() { return Write(GotList, string.Join("\n", All.Where(p => p.From != null).Select(p => Table.Row(p.Id, p.From, p.FromMark)))); }

    // 내용이 같은지 견주는 표시. 줄바꿈 방식과 끝의 빈 줄은 따지지 않는다.
    public static string Mark(string text)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.Replace("\r", "").TrimEnd('\n')))).Replace("-", "").ToLowerInvariant();
    }

    // 깃허브에서 받은 묶음을 넣는다. 전에 받은 것이 있으면 내용만 바꾼다. 쓸 수 없으면 null
    public static Pack Receive(string text, string from, string mark)
    {
        var p = All.FirstOrDefault(x => x.From == from);
        if (p == null) p = Create(text);
        else { int i = All.IndexOf(p); p = Save(p, text) ? All[i] : null; }
        if (p != null) { p.From = from; p.FromMark = mark; SaveGot(); }
        return p;
    }

    // 다른 사람이 준 파일을 검사하고 들여온다. 안 되면 까닭을 던진다.
    public static Pack Import(string file)
    {
        string text = Read(file); var p = Pack.Parse(text, Path.GetFileNameWithoutExtension(file));
        if (p.Count == 0) throw new InvalidDataException("번역보조 파일이 아니거나 낱말이 없습니다.");
        Func<Pack, string> words = x => string.Join("\n", x.Terms.Select(t => t.Lang + "\t" + t.Target + "\t" + t.Source + "\t" + t.Meaning + t.Alone));
        if (All.Any(x => words(x) == words(p))) throw new InvalidDataException("이미 있는 묶음입니다.");
        if (!Regex.IsMatch(text, @"^\s*이름\s*[:：]\s*\S", RegexOptions.Multiline)) text = "이름: " + p.Name + "\n" + text;
        p = Create(text);
        if (p == null) throw new IOException("앱 폴더에 저장하지 못했습니다.");
        return p;
    }
}

// 켜 둔 묶음의 낱말을 모아 번역에 쓴다.
static class Glossary
{
    public static List<Term> All = new List<Term>();
    public static int Version;   // 바뀔 때마다 늘어나서, 옛 번역을 다시 쓰지 않게 한다

    // 같은 낱말이 여러 묶음에 있으면 사용자의 묶음이, 그다음은 목록에서 위에 있는 묶음이 이긴다.
    public static void Rebuild()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        All = Packs.All.Where(p => p.On).SelectMany(p => p.Terms).Where(t => seen.Add(t.Lang + "\n" + t.Target + "\n" + t.Source)).OrderByDescending(t => t.Source.Length).ToList();
        Version++;
    }

    static bool Asian(string code) { return code == "ja" || code.StartsWith("zh"); }

    // 글에 용어집 낱말이 있으면 그 낱말에 정해 둔 언어. 글자 종류가 다른 언어(중국어 글 속 영어 낱말)로는 바꾸지 않는다.
    // 앱에 든 묶음과 깃허브에서 받은 묶음의 흔한 말로는 언어를 정하지 않는다. (독일어 글의 lol 등)
    public static string LangOf(string text, string guess, string target, Func<string, bool> on)
    {
        bool asian = Script.Ratio(text, Script.Han) + Script.Ratio(text, Script.Kana) >= 0.3;
        var hit = All.Where(t => !t.From.Basic && t.From.From == null && t.Target == target && on(t.Lang) && Asian(t.Lang) == asian && Languages.Latin(t.Lang) != asian && t.In(text)).ToList();
        return hit.Count == 0 || hit.Any(t => t.Lang == guess) ? guess : hit[0].Lang;
    }

    // 이 글에 쓸 낱말들. 긴 것부터 찾고, 이미 찾은 낱말의 일부는 뺀다.
    public static List<Term> For(string text, string lang, string target)
    {
        var list = new List<Term>(); string rest = text;
        foreach (var t in All.Where(t => t.Target == target && (t.Lang == lang || (Asian(lang) && Languages.Latin(t.Lang)))))
        {
            if (!t.In(rest)) continue;
            rest = t.Pattern.Replace(rest, "\u0001"); list.Add(t);
            if (list.Count == 30) break;
        }
        return list;
    }

    public static string Exact(string text, string lang, string target)
    {
        string s = text.Trim(" .,:;!?。、！？".ToCharArray());
        var t = All.FirstOrDefault(x => x.Lang == lang && x.Target == target && s.Length > 0 && x.In(s) && x.Pattern.Match(s).Length == s.Length);
        return t == null ? null : t.Meaning;
    }

    // 모델이 원문 낱말을 그대로 남겨 두었으면 정해 둔 말로 바꾼다.
    public static string Enforce(string result, List<Term> used)
    {
        foreach (var t in used) { string m = t.Meaning; if (!result.Contains(m)) result = t.Pattern.Replace(result, x => m); }
        return result;
    }
}
