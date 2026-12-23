// 읽을 수 있는 언어 목록과, 읽은 글이 어느 언어인지 가려내는 부분.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Globalization;
using Windows.Media.Ocr;

class Lang
{
    public string Code, Ocr, Name, English, GemmaCode;
    public Lang(string code, string ocr, string name, string english, string gemma = null) { Code = code; Ocr = ocr; Name = name; English = english; GemmaCode = gemma ?? code; }

    // Windows 글자 인식의 이름은 zh-Hans-CN처럼 우리 이름과 다를 때가 있다.
    public bool Reads(string tag)
    {
        if (Code == "zh-CN") return tag.StartsWith("zh-Hans") || tag == "zh-CN";
        if (Code == "zh-TW") return tag.StartsWith("zh-Hant") || tag == "zh-TW" || tag == "zh-HK";
        return tag.Split('-')[0] == Code;
    }

    public bool Installed { get { return (PaddleOcr.Knows(Code) && PaddleOcr.Available) || InWindows; } }
    public bool InWindows { get { return OcrEngine.AvailableRecognizerLanguages.Any(l => Reads(l.LanguageTag)) || OcrEngine.IsLanguageSupported(new Language(Ocr)); } }
}

static class Languages
{
    public static readonly Lang[] All =
    {
        new Lang("en", "en-US", "영어", "English"), new Lang("ja", "ja-JP", "일본어", "Japanese"),
        new Lang("zh-CN", "zh-CN", "중국어 (간체)", "Chinese", "zh-Hans"), new Lang("zh-TW", "zh-TW", "중국어 (번체)", "Chinese", "zh-Hant"),
        new Lang("ko", "ko-KR", "한국어", "Korean"),
        new Lang("es", "es-ES", "스페인어", "Spanish"), new Lang("fr", "fr-FR", "프랑스어", "French"), new Lang("de", "de-DE", "독일어", "German"),
        new Lang("it", "it-IT", "이탈리아어", "Italian"), new Lang("pt", "pt-BR", "포르투갈어", "Portuguese"), new Lang("ru", "ru-RU", "러시아어", "Russian"),
        new Lang("nl", "nl-NL", "네덜란드어", "Dutch"), new Lang("pl", "pl-PL", "폴란드어", "Polish"), new Lang("tr", "tr-TR", "튀르키예어", "Turkish"),
        new Lang("cs", "cs-CZ", "체코어", "Czech"), new Lang("sv", "sv-SE", "스웨덴어", "Swedish"), new Lang("da", "da-DK", "덴마크어", "Danish"),
        new Lang("nb", "nb-NO", "노르웨이어", "Norwegian"), new Lang("fi", "fi-FI", "핀란드어", "Finnish"), new Lang("hu", "hu-HU", "헝가리어", "Hungarian"),
        new Lang("ro", "ro-RO", "루마니아어", "Romanian"), new Lang("el", "el-GR", "그리스어", "Greek")
    };

    public static Lang Get(string code) { return All.FirstOrDefault(l => l.Code == code) ?? All[0]; }
    public static Lang OfTag(string tag) { return All.FirstOrDefault(l => l.Reads(tag)); }
    public static bool Latin(string code) { return !(code == "ko" || code == "ja" || code.StartsWith("zh") || code == "ru" || code == "el"); }

    static bool Cyrillic(char c) { return c >= 0x400 && c <= 0x4FF; }
    static bool Greek(char c) { return c >= 0x370 && c <= 0x3FF; }

    // 글의 언어. 켜 둔 언어(on) 가운데서 고르고, 맞는 것이 없으면 null.
    public static string Detect(string text, Func<string, bool> on)
    {
        if (Script.Ratio(text, Script.Hangul) >= 0.3) return "ko";
        if (Script.Ratio(text, Script.Kana) >= 0.1) return on("ja") ? "ja" : null;
        if (Script.Ratio(text, Script.Han) >= 0.3) return DetectHan(text, on);
        if (Script.Ratio(text, Cyrillic) >= 0.5) return on("ru") ? "ru" : null;
        if (Script.Ratio(text, Greek) >= 0.5) return on("el") ? "el" : null;
        return DetectLatin(text, on);
    }

    public static string DetectHan(string text, Func<string, bool> on)
    {
        bool cn = on("zh-CN"), tw = on("zh-TW");
        if (cn && tw) return Guess(text).FirstOrDefault(t => t.StartsWith("zh-Han")) == "zh-Hant" ? "zh-TW" : "zh-CN";
        if (cn || tw) return cn ? "zh-CN" : "zh-TW";
        // 긴 글인데 가나가 거의 없으면 일본어가 아니라, 읽지 않기로 한 중국어다.
        return on("ja") && (text.Count(char.IsLetter) < 15 || Script.Ratio(text, Script.Kana) >= 0.06) ? "ja" : null;
    }

    // 알파벳을 쓰는 언어끼리는 Windows 언어 감지로 가린다. 너무 짧아 모르겠으면 영어로 본다.
    public static string DetectLatin(string text, Func<string, bool> on)
    {
        var mine = All.Where(l => Latin(l.Code) && on(l.Code)).Select(l => l.Code).ToList();
        if (mine.Count <= 1) return mine.FirstOrDefault();
        var guess = Guess(text);
        bool sure = guess.Count > 0 && (guess.Count <= 3 || text.Split(' ').Length >= 3);
        string hit = sure ? guess.FirstOrDefault(mine.Contains) : null;
        return hit ?? (mine.Contains("en") ? "en" : mine[0]);
    }

    // ---- Windows 언어 감지(ELS) ----
    [DllImport("elscore.dll")] static extern int MappingGetServices(IntPtr options, out IntPtr services, out uint count);
    [DllImport("elscore.dll", CharSet = CharSet.Unicode)] static extern int MappingRecognizeText(IntPtr service, string text, uint length, uint index, IntPtr options, IntPtr bag);
    [DllImport("elscore.dll")] static extern int MappingFreePropertyBag(IntPtr bag);
    static IntPtr service; static bool tried;

    static IntPtr Zeroed(int size) { var p = Marshal.AllocHGlobal(size); Marshal.Copy(new byte[size], 0, p, size); Marshal.WriteIntPtr(p, (IntPtr)size); return p; }

    static List<string> Guess(string text)
    {
        var list = new List<string>();
        try
        {
            if (!tried)
            {
                tried = true;
                IntPtr id = Marshal.AllocHGlobal(16), options = Zeroed(80); uint n;
                Marshal.StructureToPtr(new Guid("CF7E00B1-909B-4D95-A8F4-611F7C377702"), id, false);
                Marshal.WriteIntPtr(options, 64, id);
                if (MappingGetServices(options, out service, out n) != 0 || n == 0) service = IntPtr.Zero;
                Marshal.FreeHGlobal(options); Marshal.FreeHGlobal(id);
            }
            if (service == IntPtr.Zero || text.Length == 0) return list;
            var bag = Zeroed(64);
            if (MappingRecognizeText(service, text, (uint)text.Length, 0, IntPtr.Zero, bag) == 0)
            {
                var range = Marshal.ReadIntPtr(bag, 8);
                var data = range == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(range, 24);
                while (data != IntPtr.Zero)
                {
                    string s = Marshal.PtrToStringUni(data);
                    if (s.Length == 0) break;
                    list.Add(s); data += (s.Length + 1) * 2;
                }
                MappingFreePropertyBag(bag);
            }
            Marshal.FreeHGlobal(bag);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return list;
    }
}
