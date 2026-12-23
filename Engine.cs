// PC 안에서 돌아가는 번역 엔진(Hy-MT3 + llama.cpp). 화면 글자를 인터넷으로 보내지 않는다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

class Translation { public string Text = ""; public string Source = ""; public List<Segment> Segments = new List<Segment>();
    public string Main; public List<Mark> Marks = new List<Mark>();   // 주언어, 번역본에서 다른 언어였던 부분
}

class EngineException : Exception
{
    public readonly bool Starting;
    public EngineException(string message, bool starting = false) : base(message) { Starting = starting; }
}

class ModelInfo
{
    public string Id, Name, Maker, File, Url, Sha, Memory, About; public long Size;

    public static readonly ModelInfo Hy = new ModelInfo
    {
        Id = "hy", Name = "Hy-MT3", Maker = "텐센트", File = "Hy-MT3-1.8B-Q4_K_M.gguf", Size = 1348432160, Memory = "약 1.7GB",
        Url = "https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/main/Hy-MT3-1.8B-Q4_K_M.gguf",
        Sha = "bae6e591103654ff43ef0de7d1492f6e6df1f955505f6bb2cc52e86fc399a942",
        About = "빠르고 가볍습니다. 일본어와 중국어 대화를 자연스럽게 옮기고 반말도 잘 살립니다."
    };
    public static readonly ModelInfo Gemma = new ModelInfo
    {
        Id = "gemma", Name = "TranslateGemma", Maker = "구글", File = "translategemma-4b-it.Q4_K_M.gguf", Size = 2489909760, Memory = "약 3GB",
        Url = "https://huggingface.co/mradermacher/translategemma-4b-it-GGUF/resolve/main/translategemma-4b-it.Q4_K_M.gguf",
        Sha = "81200d03e843d2ec1ece6eeafe7d13cb6e5211e1fcd336ade55790b683a08330",
        About = "영어 문장과 게임 설명이 조금 더 매끄럽습니다. 대신 더 무겁고 느리며, 반말을 존댓말로 바꿀 때가 있습니다."
    };
    public static readonly ModelInfo[] All = { Hy, Gemma };
    public static ModelInfo Get(string id) { return id == "gemma" ? Gemma : Hy; }

    public bool InstalledIn(string dir) { var f = new FileInfo(Path.Combine(dir, File)); return f.Exists && f.Length == Size; }
}

// 모델 하나를 맡아 돌리는 엔진
class ModelEngine
{
    public readonly ModelInfo Model;
    readonly string dir, key = Guid.NewGuid().ToString("N");   // 다른 프로그램이나 웹페이지가 엔진을 쓰지 못하게 한다
    readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    readonly SemaphoreSlim gate = new SemaphoreSlim(1);
    readonly Action<Process> adopt;
    Process server;
    string url, failure;
    volatile bool ready, stopped;
    bool missingRuntime;
    int waiting;

    public bool Busy { get { return waiting > 0; } }
    public bool Ready { get { return ready; } }
    public bool Failed { get { return failure != null; } }

    public ModelEngine(ModelInfo model, string dir, Action<Process> adopt)
    {
        Model = model; this.dir = dir; this.adopt = adopt;
        Task.Run(() => StartAsync());
    }

    async Task StartAsync()
    {
        try
        {
            // 그래픽카드로 먼저 시도하고, 안 되면 CPU로 돌린다.
            if (await TryStart(true) || await TryStart(false)) { ready = true; return; }
        }
        catch (Exception) { }
        failure = missingRuntime ? "Microsoft Visual C++ 재배포 패키지(x64)를 설치한 뒤 다시 실행하세요." : Model.Name + " 엔진을 켜지 못했습니다. 앱을 다시 실행해 보세요.";
    }

    async Task<bool> TryStart(bool gpu)
    {
        if (stopped) return false;
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        url = "http://127.0.0.1:" + port;
        var info = new ProcessStartInfo(Path.Combine(dir, "llama-server.exe"), "-m \"" + Path.Combine(dir, Model.File) + "\" --host 127.0.0.1 --port " + port + " -c 4096 -np 1 --jinja " + (gpu ? "-ngl 99" : "-ngl 0 --device none"))
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir };
        info.EnvironmentVariables["LLAMA_API_KEY"] = key;
        var p = Process.Start(info);
        adopt(p); server = p;
        if (stopped) Kill();
        for (var until = DateTime.UtcNow.AddSeconds(90); DateTime.UtcNow < until && !p.HasExited && !stopped; await Task.Delay(150))
        {
            try
            {
                using (var r = await http.GetAsync(url + "/health"))
                    if (r.IsSuccessStatusCode) { await Ask(Prompt("Hello, nice to meet you.", "en", "ko", null, new List<Term>()), 32); return true; }   // 첫 번역이 느리지 않게 미리 한 번 돌린다
            }
            catch (HttpRequestException) { }
        }
        if (p.HasExited && p.ExitCode == unchecked((int)0xC0000135)) missingRuntime = true;   // 필요한 DLL 없음
        Kill();
        return false;
    }

    void Kill() { try { if (server != null && !server.HasExited) { server.Kill(); server.WaitForExit(3000); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
    public void Stop() { stopped = true; Kill(); }

    public async Task<string> TranslateAsync(string text, string lang, string target, string context, List<Term> terms, CancellationToken stop)
    {
        if (failure != null) throw new EngineException(failure);
        if (!ready) throw new EngineException("번역 엔진을 준비하는 중입니다…", true);
        if (stopped || server.HasExited) throw new EngineException("번역 엔진이 멈췄습니다. 앱을 다시 실행해 보세요.");
        Interlocked.Increment(ref waiting);
        try
        {
            await gate.WaitAsync(stop);
            try { return await Ask(Prompt(text, lang, target, context, terms), context != null ? 32 : Math.Min(2400, text.Length * 2 + 64), stop); }
            finally { gate.Release(); }
        }
        finally { Interlocked.Decrement(ref waiting); }
    }

    string Prompt(string text, string lang, string target, string context, List<Term> terms)
    {
        if (Model == ModelInfo.Gemma)
        {
            Lang a = Languages.Get(lang), b = Languages.Get(target);
            string head = "You are a professional " + a.English + " (" + a.GemmaCode + ") to " + b.English + " (" + b.GemmaCode + ") translator. ";
            if (context != null) return head + "The word \"" + text + "\" appears in this " + a.English + " text: \"" + context + "\"\nProduce only the " + b.English + " dictionary meaning of the single word \"" + text + "\" as used there, without translating the whole text and without any explanations.";
            return head + "Your goal is to accurately convey the meaning and nuances of the original " + a.English + " text while adhering to " + b.English + " grammar, vocabulary, and cultural sensitivities." + (terms.Count == 0 ? "" : " Always use these fixed translations: " + string.Join("; ", terms.Select(t => "\"" + t.Source + "\" = \"" + t.Meaning + "\"")) + ".") + (terms.Any(t => t.From.Chat) ? " The text is a casual chat message between gamers, so use natural casual " + b.English + " chat style." : "") + "\nProduce only the " + b.English + " translation, without any additional explanations or commentary. Please translate the following " + a.English + " text into " + b.English + ":\n\n\n" + text;
        }
        string to = target == "ko" ? "韩语" : target == "ja" ? "日语" : target.StartsWith("zh") ? "中文" : target == "en" ? "英语" : Languages.Get(target).English;
        if (context != null) return "【背景信息】\n" + context + "\n\n请结合背景信息将以下文本翻译为" + to + "。\n\n【待翻译文本】\n" + text;
        return (terms.Count == 0 ? "" : "参考下面的翻译：\n" + string.Join("\n", terms.Select(t => t.Source + " 翻译成 " + t.Meaning)) + "\n\n") + "将以下文本翻译为" + to + "，注意只需要输出翻译后的结果，不要额外解释：\n\n" + text;
    }

    async Task<string> Ask(string prompt, int max, CancellationToken stop = default(CancellationToken))
    {
        var json = new JavaScriptSerializer();
        bool gemma = Model == ModelInfo.Gemma;
        var body = new Dictionary<string, object> { { "temperature", 0 } };
        if (gemma)
        {
            // 모델에 든 대화 틀은 언어 이름을 따로 요구해서, 같은 모양을 직접 만들어 보낸다.
            body["prompt"] = "<start_of_turn>user\n" + prompt.Replace("<start_of_turn>", "").Replace("<end_of_turn>", "") + "<end_of_turn>\n<start_of_turn>model\n";
            body["n_predict"] = max; body["stop"] = new[] { "<end_of_turn>" };
        }
        else
        {
            body["messages"] = new[] { new Dictionary<string, string> { { "role", "user" }, { "content", prompt } } };
            body["repeat_penalty"] = 1.05; body["max_tokens"] = max;
        }
        using (var req = new HttpRequestMessage(HttpMethod.Post, url + (gemma ? "/completion" : "/v1/chat/completions")) { Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json") })
        {
            req.Headers.Add("Authorization", "Bearer " + key);
            using (var res = await http.SendAsync(req, stop))
            {
                res.EnsureSuccessStatusCode();
                var root = (Dictionary<string, object>)json.DeserializeObject(await res.Content.ReadAsStringAsync());
                if (gemma) return (root["content"] as string ?? "").Trim();
                var choice = (Dictionary<string, object>)((object[])root["choices"])[0];
                return (((Dictionary<string, object>)choice["message"])["content"] as string ?? "").Trim();
            }
        }
    }
}

// 언어마다 정해 둔 모델로 번역을 보낸다. 쓰는 모델만 켠다.
class Translator : IDisposable
{
    readonly Dictionary<string, ModelEngine> engines = new Dictionary<string, ModelEngine>();
    readonly Dictionary<string, Translation> cache = new Dictionary<string, Translation>();
    Settings cfg;
    string dir;
    IntPtr job;

    public bool Busy { get { return engines.Values.Any(e => e.Busy); } }

    public Translator()
    {
        job = CreateJobObject(IntPtr.Zero, null);
        var info = new ExtendedLimit(); info.Basic.LimitFlags = 0x2000;   // 앱이 어떻게 꺼지든 엔진도 함께 꺼진다
        SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(info));
    }

    public void Configure(Settings settings)
    {
        cfg = settings;
        if (dir != cfg.ModelDir) StopAll();
        dir = cfg.ModelDir;
        var need = Languages.All.Where(l => l.Code != cfg.Target && cfg.IsOn(l.Code)).Select(l => ModelFor(l.Code)).Where(m => m != null).Distinct().ToList();
        foreach (var id in engines.Keys.Where(k => !need.Any(m => m.Id == k)).ToList()) { engines[id].Stop(); engines.Remove(id); }
        if (extra != null && need.Contains(extra.Model)) StopExtra();
        foreach (var m in need) if (!engines.ContainsKey(m.Id)) engines[m.Id] = new ModelEngine(m, dir, p => AssignProcessToJobObject(job, p.Handle));
    }

    // 평소에 쓰지 않는 모델로 한 번 더 번역해 볼 때만 잠깐 켠다. 3분 동안 다시 쓰지 않으면 꺼서 메모리를 돌려준다.
    ModelEngine extra; DateTime extraAt;
    async Task<ModelEngine> Extra(ModelInfo m, CancellationToken stop)
    {
        if (extra != null && (extra.Model != m || extra.Failed)) StopExtra();
        if (extra == null) extra = new ModelEngine(m, dir, p => AssignProcessToJobObject(job, p.Handle));
        var e = extra; var at = extraAt = DateTime.UtcNow;
        while (!e.Ready && !e.Failed && e == extra) await Task.Delay(150, stop);
        if (e != extra) throw new OperationCanceledException();
        var ignored = Rest(at);
        return e;
    }
    async Task Rest(DateTime at) { await Task.Delay(TimeSpan.FromMinutes(3)); if (at == extraAt) StopExtra(); }
    void StopExtra() { if (extra != null) extra.Stop(); extra = null; }

    // 이 언어에 쓰지 않는, 받아 둔 다른 모델. 없으면 null
    public ModelInfo Other(string lang) { var now = ModelFor(lang); return ModelInfo.All.FirstOrDefault(m => m != now && m.InstalledIn(cfg.ModelDir)); }

    public void StopAll() { StopExtra(); foreach (var e in engines.Values) e.Stop(); engines.Clear(); }

    // 고른 모델이 아직 없으면 있는 모델로 대신한다.
    ModelInfo ModelFor(string lang)
    {
        var m = ModelInfo.Get(cfg.Model(lang));
        return m.InstalledIn(cfg.ModelDir) ? m : ModelInfo.All.FirstOrDefault(x => x.InstalledIn(cfg.ModelDir));
    }

    // 글 전체 번역. 한국어로 옮길 때 섞여 있는 한국어와 링크는 그대로 둔다.
    public async Task<Translation> TranslateTextAsync(string text, string lang, string target, CancellationToken stop = default(CancellationToken), ModelInfo force = null)
    {
        bool mixed = target == "ko" && lang != "ko" && Mixed.HasHangul(text);
        if (!mixed && target == cfg.Target)
        {
            // 언어가 다른 문장이 이어진 글은 언어별로 나눠 각각 번역한다.
            var groups = new List<KeyValuePair<string, string>>();
            foreach (var x in Sentences(text))
            {
                string l = LangMarks.LangOf(x, lang, cfg.Reads); int n = groups.Count - 1;
                if (n >= 0 && groups[n].Key == l) groups[n] = new KeyValuePair<string, string>(l, Script.Join(new[] { groups[n].Value, x })); else groups.Add(new KeyValuePair<string, string>(l, x));
            }
            if (groups.Select(g => g.Key).Distinct().Count() > 1)
            {
                var all = new Translation { Source = lang, Main = groups.GroupBy(g => g.Key).OrderByDescending(g => g.Sum(x => LangMarks.Weight(x.Value))).First().Key };
                foreach (var g in groups)
                {
                    var part = await TranslateTextAsync(g.Value, g.Key, target, stop, force);
                    if (all.Text.Length > 0) all.Text += " ";
                    if (g.Key != all.Main) all.Marks.Add(new Mark { At = all.Text.Length, Len = part.Text.Length, Lang = g.Key });
                    all.Text += part.Text; all.Segments.AddRange(part.Segments);
                }
                return all;
            }
        }
        if (!mixed && !Mixed.HasLink(text)) return await TranslateAsync(text, lang, target, null, stop, force);
        Func<string, Task<string>> one = async x => (await TranslateAsync(x, lang, target, null, stop, force)).Text;
        var done = new List<Mark>();
        string result = mixed ? await Mixed.TranslateForeign(text, one, done) : await Mixed.TranslateAroundLinks(text, one);
        var t = new Translation { Text = result, Source = lang, Main = lang, Segments = Pair(text, result) };
        if (mixed && done.Count > 0)
        {
            // 한국어가 더 많으면 옮긴 외국어를, 외국어가 더 많으면 원래 있던 한국어를 다른 언어로 본다.
            double hangul = text.Count(Script.Hangul);
            if (hangul >= LangMarks.Weight(text) - hangul) { t.Main = "ko"; foreach (var m in done) m.Lang = lang; t.Marks = done; }
            else for (int i = 0, pos = 0; i <= done.Count; i++)
            {
                int end = i < done.Count ? done[i].At : result.Length;
                if (end > pos && result.Substring(pos, end - pos).Any(Script.Hangul)) t.Marks.Add(new Mark { At = pos, Len = end - pos, Lang = "ko" });
                if (i < done.Count) pos = done[i].At + done[i].Len;
            }
        }
        return t;
    }

    // 번역본에서 주언어가 아니었던 부분을 찾아 둔다. 낱말을 따로 번역해 봐야 할 때도 있어 잠깐만 기다린다.
    public async Task MarkAsync(Translation t, string target, CancellationToken stop)
    {
        if (t.Main != null && (t.Main != t.Source || t.Marks.Count > 0)) return;
        t.Main = t.Source;
        var find = LangMarks.Find(t.Text, t.Segments, t.Source, cfg.Reads, async (w, l) => { try { return Glossary.Exact(w, l, target) ?? (await TranslateAsync(w, l, target, null, stop)).Text; } catch (Exception) { return ""; } });
        if (await Task.WhenAny(find, Task.Delay(800)) == find && find.Status == TaskStatus.RanToCompletion) t.Marks = find.Result;
        else { var quick = LangMarks.Find(t.Text, t.Segments, t.Source, cfg.Reads, null); t.Marks = await quick; }
    }

    // context: 단어 뜻을 물을 때 그 단어가 든 글
    public async Task<Translation> TranslateAsync(string text, string lang, string target, string context = null, CancellationToken stop = default(CancellationToken), ModelInfo force = null)
    {
        var model = force ?? ModelFor(lang == cfg.Target ? target : lang);   // 거꾸로 옮길 때는 상대 언어의 모델을 쓴다
        if (model == null) throw new EngineException("번역 모델이 없습니다. 설정에서 내려받아 주세요.");
        string id = Glossary.Version + "\n" + model.Id + "\n" + lang + "\n" + target + "\n" + text + "\n" + context;
        Translation t;
        if (cache.TryGetValue(id, out t)) return t;
        string mine = Glossary.Exact(text, lang, target);
        string known = target == "ko" ? MenuWords.Find(text) : null;
        if (mine != null) t = new Translation { Text = mine };
        else if (known != null && (context == null || context.Trim() == text.Trim())) t = new Translation { Text = known };
        else
        {
            ModelEngine e;
            if (!engines.TryGetValue(model.Id, out e)) e = force != null ? await Extra(force, stop) : engines.Values.FirstOrDefault();
            if (e == null) throw new EngineException("번역 엔진이 꺼져 있습니다. 설정에서 언어를 켜 주세요.");
            var terms = context == null ? Glossary.For(text, lang, target) : new List<Term>();
            t = new Translation { Text = Glossary.Enforce(await e.TranslateAsync(text, lang, target, context, terms, stop), terms) };
        }
        t.Source = lang;
        t.Segments = Pair(text, t.Text);
        if (cache.Count > 2000) cache.Clear();
        cache[id] = t;
        return t;
    }

    // 원문과 번역의 문장 수가 같으면 문장끼리 짝짓고, 아니면 통째로 하나로 둔다.
    static List<Segment> Pair(string source, string target)
    {
        var a = Sentences(source); var b = Sentences(target);
        if (a.Count == b.Count) return a.Zip(b, (x, y) => new Segment { Source = x, Target = y }).ToList();
        return new List<Segment> { new Segment { Source = source.Trim(), Target = target.Trim() } };
    }

    static List<string> Sentences(string s)
    {
        return Regex.Split(s, @"(?<=[.!?][""'”’)]?)\s+|(?<=[。！？][」』”]?)(?![」』”。！？])").Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
    }

    public void Dispose()
    {
        StopAll();
        if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimit
    {
        public BasicLimit Basic; public ulong R1, R2, R3, R4, R5, R6;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref ExtendedLimit info, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
