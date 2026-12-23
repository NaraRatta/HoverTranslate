// 깃허브 Releases에서 새 버전을 확인하고, 사용자가 좋다고 하면 설치 파일을 받아 덮어 설치한다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Release { public Version Version; public string Url, Sha; public long Size; }

static class Updater
{
    const string Repo = "NaraRatta/HoverTranslate", File = "HoverTranslate-Setup.exe";
    public const string Page = "https://github.com/" + Repo + "/releases/latest";
    public static string TestServer;   // 시험용: 이 PC의 서버
    static bool busy;

    static string Folder { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }
    static bool FromInstaller { get { return System.IO.File.Exists(Path.Combine(Folder, Installed.List)); } }

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HoverTranslate");
        return http;
    }

    // 새 버전이 있으면 돌려주고, 없으면 null. 버전 번호를 물어볼 뿐 아무것도 보내지 않는다.
    static async Task<Release> Newer()
    {
        string json;
        using (var http = Client()) json = await http.GetStringAsync(TestServer != null ? TestServer + "/latest" : "https://api.github.com/repos/" + Repo + "/releases/latest");
        var d = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 1 << 24 }.DeserializeObject(json);
        Version v; if (!Version.TryParse(((string)d["tag_name"]).TrimStart('v', 'V'), out v) || v <= new Version(Installed.Version)) return null;
        foreach (Dictionary<string, object> a in (object[])d["assets"])
        {
            object digest; a.TryGetValue("digest", out digest); string sha = digest as string ?? "", url = (string)a["browser_download_url"];
            if ((string)a["name"] != File || !sha.StartsWith("sha256:") || !url.StartsWith(TestServer != null ? TestServer + "/" : "https://github.com/" + Repo + "/")) continue;
            return new Release { Version = v, Url = url, Sha = sha.Substring(7).ToLowerInvariant(), Size = Convert.ToInt64(a["size"]) };
        }
        return null;   // 설치 파일을 아직 올리지 않은 버전
    }

    // asked: 사용자가 직접 확인을 눌렀다. 그때만 "최신입니다"나 오류를 알린다.
    // quiet: 컴퓨터를 켤 때 저절로 실행된 경우. 하던 일을 막지 않게 창 대신 알림만 띄운다.
    public static async Task Check(bool asked, bool quiet, Action quit)
    {
        if (busy) return;
        busy = true;
        try
        {
            Release r;
            try { r = await Newer(); }
            catch (Exception) { if (asked) Say("새 버전을 확인하지 못했습니다. 인터넷 연결을 확인하고 잠시 후 다시 해 보세요.", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (r == null) { if (asked) Say("지금 쓰는 " + Installed.Version + "이 최신 버전입니다.", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (quiet) { Notice.Show("새 버전 " + r.Version + "이 나왔습니다", "작업 표시줄 오른쪽 '번' 아이콘을 오른쪽 클릭하고 [업데이트 확인]을 누르면 설치할 수 있습니다."); return; }
            if (!FromInstaller)
            {
                if (Say("새 버전 " + r.Version + "이 있습니다. (지금 " + Installed.Version + ")\n\n이 앱은 설치 프로그램으로 설치한 것이 아니어서 직접 받아야 합니다. 내려받는 곳을 열까요?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Process.Start(Page);
                return;
            }
            if (Say("새 버전 " + r.Version + "이 있습니다. 업데이트할까요? (지금 " + Installed.Version + ")\n\n설정, 용어집, 번역 기록, 번역 모델은 그대로 남습니다.", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string setup;
            using (var f = new UpdateForm(r)) { if (f.ShowDialog() != DialogResult.OK) { if (f.Error != null) Say(f.Error, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; } setup = f.Saved; }
            Process.Start(new ProcessStartInfo(setup, "--silent --run --dir \"" + Folder + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            quit();
        }
        catch (System.ComponentModel.Win32Exception) { Say("업데이트를 시작하지 못했습니다. 잠시 후 다시 해 보세요.", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { busy = false; }
    }

    static DialogResult Say(string text, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        using (var top = new Form { TopMost = true, ShowInTaskbar = false }) return MessageBox.Show(top, text, "마우스 번역기 업데이트", buttons, icon);
    }

    // 크기와 SHA-256이 깃허브가 알려준 것과 같아야만 쓴다.
    public static async Task<string> Download(Release r, Action<int> progress, CancellationToken stop)
    {
        string dir = Path.Combine(Path.GetTempPath(), "HoverTranslate-update-" + Guid.NewGuid().ToString("N")), to = Path.Combine(dir, File);
        Directory.CreateDirectory(dir);
        bool ok = false;
        try
        {
            using (var http = Client())
            using (var res = await http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, stop))
            {
                res.EnsureSuccessStatusCode();
                using (var input = await res.Content.ReadAsStreamAsync()) using (var output = System.IO.File.Create(to)) using (var sha = SHA256.Create())
                {
                    var buf = new byte[1 << 16]; long got = 0;
                    for (; ; )
                    {
                        // 연결이 멈춘 채 끝없이 기다리지 않는다.
                        var read = input.ReadAsync(buf, 0, buf.Length, stop);
                        if (await Task.WhenAny(read, Task.Delay(30000, stop)) != read) { stop.ThrowIfCancellationRequested(); throw new IOException("연결이 끊겼습니다."); }
                        int n = await read; if (n == 0) break;
                        got += n; if (got > r.Size) break;
                        output.Write(buf, 0, n); sha.TransformBlock(buf, 0, n, null, 0); progress((int)(got * 1000 / r.Size));
                    }
                    sha.TransformFinalBlock(buf, 0, 0);
                    ok = got == r.Size && BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant() == r.Sha;
                }
            }
            if (!ok) throw new InvalidDataException("받은 설치 파일이 온전하지 않아 지웠습니다. 다시 시도해 주세요.");
            return to;
        }
        finally { if (!ok) Remove(dir); }
    }

    static void Remove(string dir) { try { System.IO.File.Delete(Path.Combine(dir, File)); Directory.Delete(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    // 업데이트를 마치고 다시 켜졌을 때 받아 둔 설치 파일을 치운다.
    public static async Task Finished()
    {
        Notice.Show("업데이트했습니다", "마우스 번역기 " + Installed.Version + "을 쓰고 있습니다.");
        await Task.Delay(5000);
        foreach (var d in Directory.GetDirectories(Path.GetTempPath(), "HoverTranslate-update-*")) Remove(d);
    }
}

class UpdateForm : Form
{
    public string Saved, Error;
    readonly CancellationTokenSource stop = new CancellationTokenSource();

    public UpdateForm(Release r)
    {
        float s = Native.ScaleAt(Cursor.Position); Func<float, int> S = v => (int)(v * s);
        Text = "마우스 번역기 업데이트"; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); AutoScaleMode = AutoScaleMode.None; BackColor = Color.White; TopMost = true;
        Font = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(S(420), S(120));
        var bar = new ProgressBar { Maximum = 1000, Bounds = new Rectangle(S(20), S(46), S(380), S(12)) };
        var no = new Button { Text = "취소", FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(S(306), S(74), S(94), S(32)) };
        Controls.Add(new Label { Text = r.Version + " 버전을 받는 중입니다. 다 받으면 앱이 꺼졌다가 다시 켜집니다.", Bounds = new Rectangle(S(20), S(16), S(390), S(22)) });
        Controls.Add(bar); Controls.Add(no);
        no.Click += (o, e) => Close();
        FormClosing += (o, e) => stop.Cancel();
        Shown += async (o, e) =>
        {
            try { Saved = await Updater.Download(r, v => bar.Value = Math.Min(1000, v), stop.Token); }
            catch (OperationCanceledException) { if (!stop.IsCancellationRequested) Error = "서버가 응답하지 않습니다. 잠시 후 다시 해 보세요."; }
            catch (InvalidDataException x) { Error = x.Message; }
            catch (Exception) { Error = "설치 파일을 받지 못했습니다. 인터넷 연결을 확인하고 다시 해 보세요."; }
            if (!IsDisposed && !stop.IsCancellationRequested) DialogResult = Saved != null ? DialogResult.OK : DialogResult.Cancel;
        };
    }
}
