// 저장 위치를 고르고 번역 엔진과 모델을 내려받는 창. 끊기면 이어받고, 받은 파일이 온전한지 확인한다.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

class SetupForm : Form
{
    class Item { public string Title, Url, Sha, File; public long Size; }

    public static string Mirror;   // 시험용
    static readonly Item Runtime = new Item
    {
        Title = "번역 엔진", File = "llama.zip", Size = 31158533,
        Url = "https://github.com/ggml-org/llama.cpp/releases/download/b13645/llama-b13645-bin-win-vulkan-x64.zip",
        Sha = "00ff8919d09e9f883834a8419f58ccb6dccffd7f8125cbb8732381411fb1ef13"
    };

    public string Dir { get; private set; }   // 고른 저장 위치
    readonly string oldDir;
    readonly Action stopEngines;
    readonly ProgressBar bar = new ProgressBar { Maximum = 1000 };
    readonly Label title = new Label(), detail = new Label(), room = new Label();
    readonly TextBox path = new TextBox { ReadOnly = true, BackColor = Color.White };
    readonly CheckBox[] picks;
    readonly Button browse = new Button(), go = new Button(), cancel = new Button();
    CancellationTokenSource stop;
    long doneBefore, total;
    readonly Stopwatch clock = new Stopwatch(); long clockBytes; double speed;

    public static bool HasRuntime(string dir) { return File.Exists(Path.Combine(dir, "llama-server.exe")); }
    public static bool Ready(string dir) { return dir.Length > 0 && HasRuntime(dir) && ModelInfo.All.Any(m => m.InstalledIn(dir)); }

    // current: 지금 쓰는 저장 위치(처음이면 기본 위치). stopEngines: 파일을 옮기기 전에 엔진을 끈다.
    public SetupForm(string current, bool first, Icon icon, Action stopEngines)
    {
        oldDir = first ? "" : current; Dir = current; this.stopEngines = stopEngines;
        float s = Native.ScaleAt(Cursor.Position);
        Func<float, int> S = v => (int)(v * s);
        Text = first ? "마우스 번역기 - 처음 설치" : "마우스 번역기 - 번역 모델"; Icon = icon;
        AutoScaleMode = AutoScaleMode.None; BackColor = Color.White;
        Font = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(580), S(412));
        var grey = Color.FromArgb(95, 99, 104);

        title.Font = new Font("Malgun Gothic", 17 * s, FontStyle.Bold, GraphicsUnit.Pixel);
        title.Text = first ? "번역 모델을 어디에 저장할까요?" : "번역 모델 저장 위치와 내려받기";
        title.Bounds = new Rectangle(S(20), S(16), S(540), S(28));
        path.Bounds = new Rectangle(S(20), S(54), S(436), S(26)); path.AccessibleName = "저장 위치";
        browse.Text = "찾아보기…"; browse.Bounds = new Rectangle(S(464), S(52), S(96), S(28)); browse.FlatStyle = FlatStyle.Flat;
        room.Bounds = new Rectangle(S(20), S(84), S(540), S(20)); room.ForeColor = grey;

        picks = new CheckBox[ModelInfo.All.Length];
        for (int i = 0; i < picks.Length; i++)
        {
            var m = ModelInfo.All[i];
            picks[i] = new CheckBox { Checked = true, Font = new Font("Malgun Gothic", 14 * s, FontStyle.Bold, GraphicsUnit.Pixel), Bounds = new Rectangle(S(20), S(114 + i * 56), S(540), S(24)) };
            picks[i].CheckedChanged += (o, e) => Total();
            Controls.Add(picks[i]);
            Controls.Add(new Label { Text = m.About, ForeColor = grey, Font = new Font("Malgun Gothic", 12 * s, GraphicsUnit.Pixel), Bounds = new Rectangle(S(38), S(138 + i * 56), S(522), S(30)) });
        }
        const string terms = "TranslateGemma를 받으면 Gemma 이용 약관에 동의하는 것이 됩니다.";
        var link = new LinkLabel { Text = terms, Bounds = new Rectangle(S(20), S(236), S(540), S(20)), LinkArea = new LinkArea(terms.IndexOf("Gemma 이용"), "Gemma 이용 약관".Length) };
        link.LinkClicked += (o, e) => { try { Process.Start("https://gemma.ai/resources/terms/"); } catch (System.ComponentModel.Win32Exception) { } };
        detail.Bounds = new Rectangle(S(20), S(266), S(540), S(42));
        bar.Bounds = new Rectangle(S(20), S(316), S(540), S(18));
        go.Bounds = new Rectangle(S(410), S(360), S(150), S(36)); cancel.Bounds = new Rectangle(S(310), S(360), S(90), S(36));
        go.FlatStyle = cancel.FlatStyle = FlatStyle.Flat; go.BackColor = Color.FromArgb(26, 115, 232); go.ForeColor = Color.White; go.FlatAppearance.BorderSize = 0;
        cancel.Text = "취소";
        Controls.AddRange(new Control[] { title, path, browse, room, link, detail, bar, cancel, go });
        AcceptButton = go;
        browse.Click += (o, e) => Browse();
        go.Click += async (o, e) => await Run();
        cancel.Click += (o, e) => { if (stop != null) stop.Cancel(); else Close(); };
        FormClosing += (o, e) => { if (stop != null) { stop.Cancel(); e.Cancel = DialogResult != DialogResult.OK; } };
        ShowDir();
    }

    void Browse()
    {
        using (var d = new FolderBrowserDialog { Description = "번역 모델을 저장할 폴더를 고르세요.", SelectedPath = Dir })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            // 고른 폴더에 파일을 흩뿌리지 않게 전용 폴더를 하나 만든다.
            string p = d.SelectedPath;
            bool ours = HasRuntime(p) || ModelInfo.All.Any(m => m.InstalledIn(p)) || Same(p, oldDir) || Same(p, Settings.DefaultDir);
            Dir = ours ? p : Path.Combine(p, "마우스 번역기 모델");
        }
        ShowDir();
    }

    static bool Same(string a, string b) { return a.Length > 0 && b.Length > 0 && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
    bool Moving { get { return oldDir.Length > 0 && !Same(oldDir, Dir) && Directory.Exists(oldDir); } }
    bool Have(ModelInfo m) { return m.InstalledIn(Dir) || (Moving && m.InstalledIn(oldDir)); }
    bool HaveRuntime { get { return HasRuntime(Dir) || (Moving && HasRuntime(oldDir)); } }

    void ShowDir()
    {
        path.Text = Dir;
        try { room.Text = "이 드라이브의 남은 공간: " + Mb(new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Dir))).AvailableFreeSpace); }
        catch (Exception) { room.Text = "이 위치는 쓸 수 없습니다. 다른 폴더를 골라 주세요."; }
        for (int i = 0; i < picks.Length; i++)
        {
            var m = ModelInfo.All[i]; bool have = Have(m);
            picks[i].Text = m.Name + " (" + m.Maker + ", " + Mb(m.Size) + ")" + (have ? " - 받아 둠" : "");
            picks[i].Enabled = !have; picks[i].Checked = true;
        }
        Total();
    }

    void Total()
    {
        if (stop != null || picks.Any(p => p == null)) return;
        var get = ModelInfo.All.Where((m, i) => picks[i].Checked && !Have(m)).ToList();
        total = (HaveRuntime ? 0 : Runtime.Size) + get.Sum(m => m.Size);
        detail.Text = total == 0 ? (Moving ? "받아 둔 파일을 새 위치로 옮깁니다." : "필요한 파일이 모두 있습니다.") : "내려받을 크기: " + Mb(total) + (Moving ? "  (받아 둔 파일은 새 위치로 옮깁니다)" : "") + "\n한 번만 받으면 인터넷 없이 번역됩니다.";
        go.Text = total == 0 ? (Moving ? "옮기기" : "확인") : get.Contains(ModelInfo.Gemma) ? "동의하고 내려받기" : "내려받기";
        go.Enabled = ModelInfo.All.Any(Have) || get.Count > 0;
    }

    public static string Mb(long b) { return b >= 1000000000 ? (b / 1e9).ToString("0.00") + "GB" : (b / 1e6).ToString("0") + "MB"; }

    async Task Run()
    {
        go.Enabled = browse.Enabled = false; stop = new CancellationTokenSource();
        foreach (var p in picks) p.Enabled = false;
        string error = null, head = title.Text;
        try
        {
            Directory.CreateDirectory(Dir);
            if (Moving) { title.Text = "파일을 옮기는 중"; detail.Text = "받아 둔 파일을 새 위치로 옮깁니다."; stopEngines(); await Task.Run(() => MoveAll(stop.Token)); }
            var get = ModelInfo.All.Where((m, i) => picks[i].Checked && !m.InstalledIn(Dir)).ToList();
            bool runtime = !HasRuntime(Dir);
            total = (runtime ? Runtime.Size : 0) + get.Sum(m => m.Size); doneBefore = 0;
            long had = get.Select(m => new FileInfo(Path.Combine(Dir, m.File + ".part"))).Where(f => f.Exists).Sum(f => f.Length);
            if (total > 0 && new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Dir))).AvailableFreeSpace < total - had + 300000000)
                throw new IOException("저장 공간이 부족합니다. " + Mb(total - had + 300000000) + " 이상 비워 주세요.");
            if (runtime)
            {
                string zip = await Fetch(Runtime, stop.Token);
                Unpack(zip, Dir);
                File.Delete(zip);
            }
            foreach (var m in get)
            {
                // 약관이 요구하는 안내 파일을 모델과 함께 둔다.
                if (m == ModelInfo.Gemma) File.WriteAllText(Path.Combine(Dir, "GEMMA-NOTICE.txt"), "Gemma is provided under and subject to the Gemma Terms of Use found at gemma.ai/resources/terms\r\n");
                await Fetch(new Item { Title = m.Name, File = m.File, Size = m.Size, Url = m.Url, Sha = m.Sha }, stop.Token);
            }
            stop = null; DialogResult = DialogResult.OK; return;
        }
        catch (OperationCanceledException) { error = "멈췄습니다. 다시 누르면 받던 곳부터 이어받습니다."; }
        catch (UnauthorizedAccessException) { error = "이 폴더에 저장할 수 없습니다. 다른 폴더를 골라 주세요."; }
        catch (HttpRequestException) { error = "서버에 연결하지 못했습니다. 인터넷 연결을 확인하고 다시 시도하세요."; }
        catch (Exception e) { error = e.Message; }
        if (!stop.IsCancellationRequested) Notice.Show("번역 모델을 내려받지 못했습니다", error);
        stop = null;
        if (IsDisposed) return;
        var chosen = picks.Select(p => p.Checked).ToArray();
        ShowDir();
        for (int i = 0; i < picks.Length; i++) if (picks[i].Enabled) picks[i].Checked = chosen[i];
        title.Text = head; detail.Text = error; browse.Enabled = true;
    }

    // 우리가 받아 둔 파일만 새 위치로 옮긴다.
    void MoveAll(CancellationToken ct)
    {
        var files = new[] { "*.dll", "LICENSE*", "GEMMA-NOTICE.txt", "*.gguf.part", "llama-server.exe" }.SelectMany(p => Directory.GetFiles(oldDir, p))
            .Concat(ModelInfo.All.Select(m => Path.Combine(oldDir, m.File)).Where(File.Exists));
        foreach (var f in files.ToList())
        {
            ct.ThrowIfCancellationRequested();
            string to = Path.Combine(Dir, Path.GetFileName(f));
            if (File.Exists(to)) File.Delete(to);
            File.Move(f, to);
        }
        if (!Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir);
    }

    // 끊기면 몇 번까지 저절로 이어받는다. 확인까지 끝난 파일의 경로를 돌려준다.
    async Task<string> Fetch(Item it, CancellationToken ct)
    {
        string path = Path.Combine(Dir, it.File), part = path + ".part";
        title.Text = it.Title + " 받는 중";
        for (int failed = 0; ;)
        {
            long before = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (before > it.Size) { File.Delete(part); before = 0; }
            if (before == it.Size) break;
            try { await Pull(it, part, before, ct); }
            catch (Exception e)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException();
                if (!(e is HttpRequestException || e is IOException || e is WebException || e is TimeoutException || e is OperationCanceledException)) throw;
                bool moved = File.Exists(part) && new FileInfo(part).Length > before;
                failed = moved ? 1 : failed + 1;
                if (failed >= 4) throw new HttpRequestException(e.Message);
                detail.Text = "연결이 끊겨 다시 잇는 중…";
            }
            await Task.Delay(failed == 0 ? 0 : 1500, ct);
        }
        title.Text = it.Title + " 확인하는 중"; detail.Text = "받은 파일이 온전한지 검사합니다.";
        string sha = await Task.Run(() => { using (var h = SHA256.Create()) using (var f = File.OpenRead(part)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); });
        if (sha != it.Sha) { File.Delete(part); throw new InvalidDataException("받은 파일이 손상되어 지웠습니다. 다시 시도하세요."); }
        if (File.Exists(path)) File.Delete(path);
        File.Move(part, path);
        doneBefore += it.Size;
        return path;
    }

    async Task Pull(Item it, string part, long from, CancellationToken ct)
    {
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
        using (var req = new HttpRequestMessage(HttpMethod.Get, Mirror == null ? it.Url : Mirror + "/" + it.File))
        {
            if (from > 0) req.Headers.Range = new RangeHeaderValue(from, null);
            using (var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                bool resume = from > 0 && res.StatusCode == HttpStatusCode.PartialContent;
                long have = resume ? from : 0;
                using (var input = await res.Content.ReadAsStreamAsync())
                using (var output = new FileStream(part, resume ? FileMode.Append : FileMode.Create, FileAccess.Write))
                {
                    var buf = new byte[1 << 18];
                    clock.Restart(); clockBytes = 0; speed = 0;
                    var shown = Stopwatch.StartNew(); Show(have);
                    while (true)
                    {
                        var read = input.ReadAsync(buf, 0, buf.Length);
                        if (await Task.WhenAny(read, Task.Delay(30000, ct)) != read)
                        {
                            var ignored = read.ContinueWith(t => t.Exception);   // 버린 읽기의 오류는 무시
                            ct.ThrowIfCancellationRequested(); throw new TimeoutException();
                        }
                        int n = await read;
                        if (n == 0) break;
                        await output.WriteAsync(buf, 0, n);
                        have += n; clockBytes += n;
                        if (have > it.Size) throw new InvalidDataException("받은 파일의 크기가 예상과 다릅니다.");
                        if (shown.ElapsedMilliseconds > 200) { shown.Restart(); Show(have); }
                    }
                    Show(have);
                }
            }
        }
    }

    void Show(long have)
    {
        long all = doneBefore + have;
        bar.Value = (int)Math.Min(1000, all * 1000 / Math.Max(1, total));
        if (clock.Elapsed.TotalSeconds > 1)
        {
            double now = clockBytes / clock.Elapsed.TotalSeconds; speed = speed == 0 ? now : speed * 0.7 + now * 0.3;
            clock.Restart(); clockBytes = 0;
        }
        string left = "";
        if (speed > 1000) { var t = TimeSpan.FromSeconds((total - all) / speed); left = " · 남은 시간 " + (t.TotalMinutes >= 1 ? (int)Math.Ceiling(t.TotalMinutes) + "분" : (int)t.TotalSeconds + "초"); }
        detail.Text = Mb(all) + " / " + Mb(total) + "  (" + all * 100 / Math.Max(1, total) + "%)\n" + (speed > 0 ? "초당 " + (speed / 1e6).ToString("0.0") + "MB" + left : "");
    }

    // 번역에 쓰는 파일만 푼다. 실행 파일은 맨 마지막에 풀어, 중간에 꺼져도 설치가 끝난 것으로 오해하지 않게 한다.
    static void Unpack(string zip, string dir)
    {
        using (var f = File.OpenRead(zip))
        using (var z = new ZipArchive(f, ZipArchiveMode.Read))
        {
            ZipArchiveEntry exe = null;
            foreach (var e in z.Entries)
            {
                string n = e.Name;
                if (n == "llama-server.exe") exe = e;
                else if (n.StartsWith("LICENSE") || (n.EndsWith(".dll") && (!n.EndsWith("-impl.dll") || n == "llama-server-impl.dll"))) Put(e, dir);
            }
            if (exe == null) throw new InvalidDataException("번역 엔진 파일이 올바르지 않습니다.");
            Put(exe, dir);
        }
    }

    static void Put(ZipArchiveEntry e, string dir)
    {
        using (var i = e.Open()) using (var o = File.Create(Path.Combine(dir, e.Name))) i.CopyTo(o);
    }
}
