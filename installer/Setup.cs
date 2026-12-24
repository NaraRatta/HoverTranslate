// 설치 프로그램. 더 새로운 버전이 나와 있으면 그것을 받아 설치하고, 인터넷이 안 되면 안에 든 버전을 설치한다.
// 관리자 권한 없이 지금 사용자에게만 설치한다. 이미 있으면 앱 파일만 새것으로 바꾸고 설정, 용어집, 기록, 모델은 둔다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

class Setup : Form
{
    readonly TextBox path = new TextBox { AccessibleName = "설치 위치" };
    readonly CheckBox desktop = new CheckBox { Text = "바탕 화면에 바로가기 만들기", Checked = true };
    readonly Button browse = new Button { Text = "찾아보기…" }, go = new Button(), close = new Button { Text = "취소" };
    readonly Label title = new Label(), info = new Label();
    readonly ProgressBar bar = new ProgressBar { Maximum = 1000, Visible = false };
    readonly bool update; bool working, finished;
    Task<Release> latest;

    static string Default { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "HoverTranslate"); } }

    Setup()
    {
        float s; using (var g = CreateGraphics()) s = g.DpiX / 96f;
        Func<float, float, float, float, Rectangle> R = (x, y, w, h) => new Rectangle((int)(x * s), (int)(y * s), (int)(w * s), (int)(h * s));
        string old = Installed.Location;
        update = old.Length > 0 && File.Exists(Path.Combine(old, Installed.Exe));
        Text = "마우스 번역기 설치"; Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        AutoScaleMode = AutoScaleMode.None; BackColor = Color.White; Font = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = R(0, 0, 540, 262).Size;
        title.Font = new Font("Malgun Gothic", 18 * s, FontStyle.Bold, GraphicsUnit.Pixel); title.Bounds = R(20, 16, 500, 30);
        title.Text = "마우스 번역기 " + Installed.Version + (update ? " 업데이트" : " 설치");
        info.ForeColor = Color.FromArgb(95, 99, 104); info.Bounds = R(20, 50, 500, 40);
        info.Text = update ? "앱만 새 버전으로 바꿉니다. 설정, 용어집, 번역 기록, 번역 모델은 그대로 둡니다." : "앱은 약 60MB입니다. 번역 모델(1.4GB부터)은 설치한 뒤 앱을 처음 켤 때 고른 곳에 내려받습니다.";
        var where = new Label { Text = "설치 위치", Bounds = R(20, 98, 200, 20) };
        path.Text = update ? old : Default; path.Bounds = R(20, 120, 396, 26); path.ReadOnly = update; browse.Bounds = R(424, 118, 96, 28); browse.Enabled = !update;
        desktop.Bounds = R(20, 156, 400, 24); if (update) desktop.Checked = File.Exists(Installed.DesktopLink);
        bar.Bounds = R(20, 190, 500, 10);
        go.Text = update ? "업데이트" : "설치"; go.Bounds = R(300, 214, 110, 34); close.Bounds = R(418, 214, 102, 34);
        foreach (var b in new[] { browse, go, close }) b.FlatStyle = FlatStyle.Flat;
        go.BackColor = Color.FromArgb(26, 115, 232); go.ForeColor = Color.White;
        Controls.AddRange(new Control[] { title, info, where, path, browse, desktop, bar, go, close }); AcceptButton = go;
        browse.Click += (o, e) =>
        {
            using (var d = new FolderBrowserDialog { Description = "설치할 폴더를 고르세요. 그 안에 HoverTranslate 폴더를 만듭니다." })
                if (d.ShowDialog(this) == DialogResult.OK) path.Text = string.Equals(Path.GetFileName(d.SelectedPath), "HoverTranslate", StringComparison.OrdinalIgnoreCase) ? d.SelectedPath : Path.Combine(d.SelectedPath, "HoverTranslate");
        };
        close.Click += (o, e) => Close();
        FormClosing += (o, e) => { if (working) e.Cancel = true; };
        go.Click += async (o, e) => await Go();
        latest = Find();
        Shown += async (o, e) => { var r = await latest; if (r != null && !working && !finished && !IsDisposed) title.Text = "마우스 번역기 " + r.Version + (update ? " 업데이트" : " 설치"); };
    }

    // 이 설치 파일보다 새로운 버전. 없거나 확인하지 못하면 null
    static async Task<Release> Find()
    {
        try { var ask = Latest.Newer(); return await Task.WhenAny(ask, Task.Delay(8000)) == ask ? await ask : null; }
        catch (Exception) { return null; }
    }

    // 최신 설치 파일을 받아 창 없이 설치한다. 안 되면 false
    async Task<bool> InstallLatest(string dir, bool link)
    {
        var r = await latest; if (r == null) return false;
        string file = null, note = info.Text;
        try
        {
            info.Text = "최신 버전 " + r.Version + "을 내려받는 중입니다. (" + r.Size / 1000000 + "MB)";
            file = await Latest.Download(r, v => bar.Value = Math.Min(900, v * 9 / 10), CancellationToken.None);
            info.Text = "설치하는 중입니다…";
            var p = Process.Start(new ProcessStartInfo(file, "--silent --dir \"" + dir + "\"" + (link ? " --desktop" : "")) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            using (p) { await Task.Run(() => p.WaitForExit()); return p.ExitCode == 0; }
        }
        catch (Exception) { return false; }
        finally { info.Text = note; if (file != null) Latest.Remove(Path.GetDirectoryName(file)); }
    }

    async Task Go()
    {
        if (finished) { Start(path.Text, ""); Close(); return; }
        string dir;
        try { dir = Path.GetFullPath(path.Text.Trim()).TrimEnd('\\'); if (dir.Length <= 3) throw new ArgumentException(); }
        catch (Exception) { MessageBox.Show(this, "설치할 폴더를 다시 골라 주세요.", Text); return; }
        if (Installed.Running(dir).Count > 0)
        {
            if (MessageBox.Show(this, "마우스 번역기가 실행 중입니다. 끄고 계속할까요?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        }
        path.Text = dir; working = true; go.Enabled = close.Enabled = browse.Enabled = desktop.Enabled = false; path.ReadOnly = true; bar.Visible = true;
        bool link = desktop.Checked; string error = null;
        try { if (!await InstallLatest(dir, link)) await Task.Run(() => Install(dir, link, v => BeginInvoke((Action)(() => bar.Value = v)))); }
        catch (Exception x) { error = x.Message; }
        working = false; go.Enabled = close.Enabled = true;
        if (error != null)
        {
            bar.Visible = false; browse.Enabled = desktop.Enabled = true; path.ReadOnly = update; go.Text = "다시 시도";
            MessageBox.Show(this, "설치하지 못했습니다.\n" + error, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return;
        }
        bar.Value = 1000; finished = true; title.Text = update ? "업데이트했습니다" : "설치했습니다"; go.Text = "실행"; close.Text = "닫기";
        info.Text = "시작 메뉴에서 '마우스 번역기'를 찾을 수 있습니다. 제거는 Windows 설정의 앱 목록에서 합니다.";
        if (!HasRuntime && MessageBox.Show(this, "번역 엔진을 켜려면 Microsoft Visual C++ 재배포 패키지(x64)가 필요한데, 이 컴퓨터에 없습니다.\n\n지금 Microsoft에서 내려받을까요? 받은 파일을 실행해 설치하면 됩니다.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            try { Process.Start("https://aka.ms/vs/17/release/vc_redist.x64.exe"); } catch (System.ComponentModel.Win32Exception) { }
    }

    static bool HasRuntime { get { return new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" }.All(f => File.Exists(Path.Combine(Environment.SystemDirectory, f))); } }

    static void Start(string dir, string args) { Process.Start(new ProcessStartInfo(Path.Combine(dir, Installed.Exe), args) { WorkingDirectory = dir, UseShellExecute = false }); }

    static void Install(string dir, bool link, Action<int> progress)
    {
        Directory.CreateDirectory(dir);
        if (Installed.Locked()) throw new IOException(Installed.LockedText);
        Installed.Stop(dir);
        string list = Path.Combine(dir, Installed.List);
        var old = File.Exists(list) ? File.ReadAllLines(list).ToList() : new List<string>();
        var names = new List<string>();
        using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip")))
        {
            var files = zip.Entries.Where(e => e.Name.Length > 0).ToList(); long total = files.Sum(e => e.Length), done = 0;
            // 중간에 멈춰도 제거할 수 있도록 목록부터 적는다.
            names = files.Select(e => e.FullName.Replace('/', '\\')).ToList();
            File.WriteAllLines(list, names.Union(old));
            // 모두 풀어 놓은 다음에 바꾼다. 자리가 모자라거나 하면 쓰던 앱이 그대로 남는다.
            try
            {
                foreach (var e in files)
                {
                    string to = Installed.Inside(dir, e.FullName); if (to == null) throw new InvalidDataException(e.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    using (var from = e.Open()) using (var f = File.Create(to + ".new"))
                    {
                        var buf = new byte[1 << 17]; int n;
                        while ((n = from.Read(buf, 0, buf.Length)) > 0) { f.Write(buf, 0, n); done += n; progress((int)(done * 950 / total)); }
                    }
                }
                foreach (var n in names) { string to = Path.Combine(dir, n); Installed.Retry(() => { File.Delete(to); File.Move(to + ".new", to); }); }
            }
            finally { foreach (var n in names) try { File.Delete(Path.Combine(dir, n) + ".new"); } catch (IOException) { } }
        }
        foreach (var n in old.Except(names, StringComparer.OrdinalIgnoreCase)) { string f = Installed.Inside(dir, n); if (f != null) File.Delete(f); }   // 새 버전에 없는 옛 파일
        File.WriteAllLines(list, names);

        string exe = Path.Combine(dir, Installed.Exe);
        Directory.CreateDirectory(Path.GetDirectoryName(Installed.StartLink));
        Installed.Shortcut(Installed.StartLink, exe);
        if (link) Installed.Shortcut(Installed.DesktopLink, exe);
        using (var k = Registry.CurrentUser.CreateSubKey(Installed.Key))
        {
            k.SetValue("DisplayName", Installed.Name); k.SetValue("DisplayVersion", Installed.Version); k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", dir); k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
            k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --silent");
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1); k.SetValue("EstimatedSize", (int)(names.Sum(n => new FileInfo(Path.Combine(dir, n)).Length) / 1024));
        }
    }

    // --silent [--dir 폴더] [--run]: 창 없이 설치한다. 나중에 앱이 스스로 업데이트할 때 쓴다.
    [STAThread]
    static int Main(string[] args)
    {
        int build; using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) int.TryParse(k.GetValue("CurrentBuild") as string, out build);
        bool silent = args.Contains("--silent");
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        int ts = Array.IndexOf(args, "--update-server");   // 시험용: 이 PC의 서버
        if (ts >= 0 && ts + 1 < args.Length && args[ts + 1].StartsWith("http://127.0.0.1:")) Latest.TestServer = args[ts + 1];
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        if (build < 19041 || !Environment.Is64BitOperatingSystem) { if (!silent) MessageBox.Show("Windows 10 버전 2004 이상(64비트)에서만 쓸 수 있습니다.", "마우스 번역기 설치"); return 2; }
        if (!silent) { Application.Run(new Setup()); return 0; }
        int d = Array.IndexOf(args, "--dir"); string dir = d >= 0 && d + 1 < args.Length ? args[d + 1] : Installed.Location.Length > 0 ? Installed.Location : Default;
        try { Install(Path.GetFullPath(dir), args.Contains("--desktop"), v => { }); }
        catch (Exception x)
        {
            // 앱이 스스로 업데이트하던 중이면 까닭을 알리고 쓰던 앱을 다시 켠다.
            if (args.Contains("--run"))
            {
                MessageBox.Show("업데이트하지 못했습니다. 쓰던 버전을 다시 켭니다.\n" + x.Message, "마우스 번역기 업데이트", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (File.Exists(Path.Combine(dir, Installed.Exe))) Start(dir, "--background");
            }
            return 1;
        }
        if (args.Contains("--run")) Start(dir, "--updated");
        return 0;
    }
}
