// 한국어가 섞인 글과 링크: 번역할 부분만 골라내고 나머지는 원래 글자로 둔다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

static class Mixed
{
    // 글자 인식이 https:// 의 기호를 빠뜨리거나 점을 빈칸으로 읽는 경우까지 받아 준다.
    static readonly Regex Link = new Regex(@"(?:https?\s?:?\s?[/〃]{1,2}\s?|www\.)[^\s가-힣]+(?:\s(?:com|net|org|io|kr|jp|cn|dev|gg|co)(?![a-z])[^\s가-힣]*)*|[\w.+-]+@[\w-]+\.[a-z.]+|(?<![\w.])(?:[a-z0-9-]+\.)+(?:com|net|org|io|kr|jp|cn|dev|gg|tv|app|ai|edu|gov)(?:/[^\s가-힣]*)?(?![\w가-힣]{2})", RegexOptions.IgnoreCase);
    static readonly Regex HangulWord = new Regex("[가-힣]{2,}");
    static readonly Regex Foreign = new Regex(@"[^\s가-힣ㄱ-ㅎㅏ-ㅣ](?:[^가-힣ㄱ-ㅎㅏ-ㅣ]*[^\s가-힣ㄱ-ㅎㅏ-ㅣ(\[{""'“‘])?");
    static readonly Regex LatinWord = new Regex(@"[A-Za-z\u00C0-\u024F][A-Za-z\u00C0-\u024F'’]+");

    public static bool HasHangul(string s) { return HangulWord.IsMatch(s); }
    public static bool HasLink(string s) { return Link.IsMatch(s); }
    public static string WithoutLinks(string s) { return Link.Replace(s, " "); }
    public static bool InLink(string text, string word) { return Link.Matches(text).Cast<Match>().Any(m => m.Value.Contains(word)); }

    static readonly Regex Tight = new Regex(@"(?<=[\u3041-\u30FF\u4E00-\u9FFF])(?=(?:https?://|www\.))|(?<=(?:https?://|www\.)[\x21-\x7E]+)(?=[\u3041-\u30FF\u4E00-\u9FFF])", RegexOptions.IgnoreCase);
    public static string SpaceLinks(string text) { return Tight.Replace(text, " "); }
    static readonly Regex PlainWord = new Regex(@"^[(\[""'“‘]*[A-Za-z\u00C0-\u024F][a-z\u00DF-\u024F'’-]{2,}[)\].,;:!?""'”’]*$");
    static readonly Regex HangulToken = new Regex(@"^[(\[]*[가-힣]{2,}[)\].,;:!?]*$");

    // 알파벳 인식기의 결과가 진짜 글인지, 다른 문자를 억지로 읽은 것인지 본다. 진짜 글이면 온전한 낱말 수, 아니면 0.
    public static int ReadableWords(string text)
    {
        var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var good = words.Where(w => PlainWord.IsMatch(w)).ToList();
        return good.Count >= 3 && good.Sum(w => w.Length) >= words.Sum(w => w.Length) * 0.5 ? good.Count : 0;
    }

    public static int HangulWords(string line) { return line.Split(' ').Count(w => HangulToken.IsMatch(w)); }

    // 한국어 인식기의 결과에 진짜 한국어가 섞여 있는지. 긴 영어 글에 한두 개 낀 것은 잘못 읽은 것으로 본다.
    public static bool ReallyHangul(string korean, int latinWords)
    {
        int n = korean.Split(' ').Count(w => HangulToken.IsMatch(w));
        return latinWords == 0 ? HasHangul(korean) : n > 0 && (latinWords < 8 || n * 6 >= latinWords);
    }

    // PC, Windows처럼 한 단어만 섞인 것은 번역하지 않는다.
    static bool Worth(string run) { return LatinWord.Matches(WithoutLinks(run)).Count >= 2; }

    // 한국어 글 안에서 번역할 외국어 토막 가운데 가장 긴 것. 없으면 null.
    public static string Longest(string text)
    {
        return Foreign.Matches(text).Cast<Match>().Select(m => m.Value).Where(Worth).OrderByDescending(v => v.Length).FirstOrDefault();
    }

    // 한국어는 그대로 두고 외국어 토막만 바꾼다.
    public static async Task<string> TranslateForeign(string text, Func<string, Task<string>> translate, List<Mark> done = null)
    {
        var sb = new StringBuilder(); int pos = 0;
        foreach (Match m in Foreign.Matches(text))
        {
            sb.Append(text, pos, m.Index - pos); pos = m.Index + m.Length;
            if (!Worth(m.Value)) { sb.Append(m.Value); continue; }
            string t = await TranslateAroundLinks(m.Value, translate);
            // 문장 토막에 모델이 붙인 마침표는 뺀다.
            if (!".!?".Contains(m.Value[m.Value.Length - 1])) t = t.TrimEnd('.');
            if (done != null) done.Add(new Mark { At = sb.Length, Len = t.Length });
            sb.Append(t);
        }
        return sb.Append(text, pos, text.Length - pos).ToString();
    }

    // 링크가 번역 뒤에도 그대로면 그 결과를 쓰고, 바뀌었으면 링크를 빼고 앞뒤만 따로 번역한다.
    public static async Task<string> TranslateAroundLinks(string text, Func<string, Task<string>> translate)
    {
        var links = Link.Matches(text).Cast<Match>().Select(m => new { m.Index, Value = m.Value.TrimEnd(".,!?;:)]}\"'".ToCharArray()) }).ToList();
        if (links.Count == 0) return await translate(text);
        if (WithoutLinks(text).Any(char.IsLetter))
        {
            string whole = await translate(text);
            if (links.All(l => whole.Contains(l.Value))) return whole;
        }
        var sb = new StringBuilder(); int pos = 0;
        foreach (var l in links.Concat(new[] { new { Index = text.Length, Value = "" } }))
        {
            string part = text.Substring(pos, l.Index - pos), core = part.Trim();
            sb.Append(core.Any(char.IsLetter) ? part.Replace(core, await translate(core)) : part).Append(l.Value);
            pos = l.Index + l.Value.Length;
        }
        return sb.ToString();
    }

    // 한국어 인식기가 읽은 글의 영어 단어를, 영어 인식기가 읽은 비슷한 단어로 바로잡는다. (Fnday → Friday)
    public static string Correct(string text, string latin)
    {
        var words = LatinWord.Matches(latin).Cast<Match>().Select(m => m.Value).Distinct().ToList();
        var links = Link.Matches(text).Cast<Match>().ToList();
        return LatinWord.Replace(text, m =>
        {
            if (m.Length < 4 || words.Contains(m.Value) || links.Any(l => m.Index >= l.Index && m.Index < l.Index + l.Length)) return m.Value;
            int limit = Math.Min(2, m.Length / 3);
            var best = words.Where(w => Math.Abs(w.Length - m.Length) <= limit).Select(w => new { w, d = Distance(w, m.Value) }).OrderBy(x => x.d).FirstOrDefault();
            return best != null && best.d <= limit ? best.w : m.Value;
        });
    }

    static int Distance(string a, string b)
    {
        var d = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int prev = d[0]; d[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int keep = d[j];
                d[j] = Math.Min(Math.Min(d[j], d[j - 1]) + 1, prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = keep;
            }
        }
        return d[b.Length];
    }
}
