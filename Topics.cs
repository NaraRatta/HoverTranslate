// 글에 나온 용어를 세어 어느 분야의 글인지 알아본다. 이 PC 안에서만 하고, 글은 밖으로 보내지 않는다.
// 용어 목록(library/topics.tsv)에는 묶음마다 언어별로 그 분야의 말이 적혀 있다. 내려받지 않은 묶음도 알아볼 수 있다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

class Topics
{
    public const string Head = "HoverTranslate topics 1";
    const int MostWords = 5, MostChars = 14, Shared = 3;   // 영어는 다섯 낱말, 한자와 가나는 14글자까지 본다. 네 묶음 넘게 나오는 말은 세지 않는다.
    readonly Dictionary<string, List<string>> words = new Dictionary<string, List<string>>();   // 언어와 말 → 묶음 파일 이름들

    public static string LangKey(string lang) { return lang.StartsWith("zh") ? "zh" : lang; }
    static bool Asian(string lang) { return lang == "ja" || lang == "zh"; }

    public static Topics Parse(string text)
    {
        var rows = text.Replace("\r", "").Split('\n'); if (rows[0] != Head) throw new InvalidDataException("분야 목록을 읽지 못했습니다.");
        var t = new Topics();
        foreach (var c in rows.Skip(1).Select(r => r.Split('\t')).Where(c => c.Length == 3))
            foreach (var w in c[2].Split('|'))
            {
                string k = c[1] + " " + w; List<string> packs;
                if (!t.words.TryGetValue(k, out packs)) t.words[k] = packs = new List<string>(1);
                if (!packs.Contains(c[0])) packs.Add(c[0]);
            }
        return t;
    }

    // 목록에 적는 모양: 소문자, 낱말 사이는 한 칸. 쓸 수 없는 말이면 null
    public static string Plain(string term, string lang)
    {
        if (Asian(lang)) { string s = new string(term.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); return s.Length < 2 || s.Length > MostChars || s.All(c => c < 0x250) ? null : s; }
        var w = Split(term); string t = string.Join(" ", w); return w.Count == 0 || w.Count > MostWords || t.Length < 4 || !t.Any(char.IsLetter) ? null : t;
    }

    // 묶음의 낱말로 만든 줄. 따옴표로 묶은 말은 다른 뜻으로도 흔히 쓰이므로 뺀다.
    public static IEnumerable<string> Rows(string file, IEnumerable<Term> terms)
    {
        foreach (var g in terms.Where(t => !t.Alone && (t.Lang == "en" || Asian(LangKey(t.Lang)))).GroupBy(t => LangKey(t.Lang)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var w = g.Select(t => Plain(t.Source, g.Key)).Where(t => t != null).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToList();
            if (w.Count > 0) yield return file + "\t" + g.Key + "\t" + string.Join("|", w);
        }
    }

    static List<string> Split(string text)
    {
        var list = new List<string>(); int from = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool on = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (on && from < 0) from = i;
            if (!on && from >= 0) { list.Add(text.Substring(from, i - from).ToLowerInvariant()); from = -1; }
        }
        return list;
    }

    // 글에 나온 용어들. 긴 것부터 찾고, 찾은 자리는 다시 보지 않는다. (container ship을 찾았으면 ship은 세지 않는다)
    public HashSet<string> Find(string text, string lang)
    {
        lang = LangKey(lang); var found = new HashSet<string>();
        if (Asian(lang))
        {
            string s = new string(text.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray());   // 글자 인식이 넣은 빈칸은 뺀다
            for (int i = 0; i < s.Length; i++)
                for (int n = Math.Min(MostChars, s.Length - i); n >= 2; n--)
                    if (Take(found, lang + " " + s.Substring(i, n))) { i += n - 1; break; }
            return found;
        }
        var w = Split(text);
        for (int i = 0; i < w.Count; i++)
            for (int n = Math.Min(MostWords, w.Count - i); n >= 1; n--)
            {
                string k = lang + " " + string.Join(" ", w.Skip(i).Take(n));
                if (Take(found, k) || (k.EndsWith("s") && Take(found, k.Substring(0, k.Length - 1))) || (k.EndsWith("es") && Take(found, k.Substring(0, k.Length - 2)))) { i += n - 1; break; }
            }
        return found;
    }
    bool Take(HashSet<string> found, string k) { if (!words.ContainsKey(k)) return false; found.Add(k); return true; }

    // 글의 길이. 한자와 가나는 한 글자가 영어 두세 글자만큼의 뜻을 담는다.
    public static int Size(string text, string lang) { return Asian(LangKey(lang)) ? text.Length * 5 / 2 : text.Length; }

    // 찾은 용어로 분야를 고른다. 용어가 적거나 두 분야가 비슷하면 null. 글이 길수록 용어가 더 많이 나와야 한다.
    public string Guess(IEnumerable<string> found, int size)
    {
        var score = new Dictionary<string, double>();
        foreach (var k in found)
        {
            List<string> packs; if (!words.TryGetValue(k, out packs) || packs.Count > Shared) continue;
            foreach (var p in packs) { double n; score.TryGetValue(p, out n); score[p] = n + 1.0 / packs.Count; }
        }
        var top = score.OrderByDescending(x => x.Value).Take(2).ToList();
        return top.Count == 0 || top[0].Value < Math.Max(Least, size / Each) || (top.Count > 1 && top[0].Value < top[1].Value * Lead) ? null : top[0].Key;
    }
    public static double Least = 4, Each = 700, Lead = 1.5;
}
