// 깃허브 Releases에서 새 버전을 확인하고, 사용자가 좋다고 하면 설치 파일을 받아 덮어 설치한다.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class Updater
{
    static bool busy;

    static string Folder { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }
    static bool FromInstaller { get { return System.IO.File.Exists(Path.Combine(Folder, Installed.List)); } }

    // asked: 사용자가 직접 확인을 눌렀다. 그때만 "최신입니다"나 오류를 알린다.
    // quiet: 컴퓨터를 켤 때 저절로 실행된 경우. 하던 일을 막지 않게 창 대신 알림만 띄운다.
    public static async Task Check(bool asked, bool quiet, Action quit)
    {
        if (busy) return;
        busy = true;
        try
        {
            Release r;
            try { r = await Latest.Newer(); }
            catch (Exception) { if (asked) Say("새 버전을 확인하지 못했습니다. 인터넷 연결을 확인하고 잠시 후 다시 해 보세요.", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (r == null) { if (asked) Say("지금 쓰는 " + Installed.Version + "이 최신 버전입니다.", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (quiet) { Notice.Show("새 버전 " + r.Version + "이 나왔습니다", "작업 표시줄 오른쪽 '번' 아이콘을 오른쪽 클릭하고 [업데이트 확인]을 누르면 설치할 수 있습니다."); return; }
            if (!FromInstaller)
            {
                if (Say("새 버전 " + r.Version + "이 있습니다. (지금 " + Installed.Version + ")\n\n이 앱은 설치 프로그램으로 설치한 것이 아니어서 직접 받아야 합니다. 내려받는 곳을 열까요?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Process.Start(Latest.Page);
                return;
            }
            if (Say("새 버전 " + r.Version + "이 있습니다. 업데이트할까요? (지금 " + Installed.Version + ")\n\n설정, 번역보조, 번역 기록, 번역 모델은 그대로 남습니다.", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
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

    // 업데이트를 마치고 다시 켜졌을 때 받아 둔 설치 파일을 치운다.
    public static async Task Finished()
    {
        await Task.Delay(5000);
        foreach (var d in Directory.GetDirectories(Path.GetTempPath(), Latest.Temp + "*")) Latest.Remove(d);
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
            try { Saved = await Latest.Download(r, v => bar.Value = Math.Min(1000, v), stop.Token); }
            catch (OperationCanceledException) { if (!stop.IsCancellationRequested) Error = "서버가 응답하지 않습니다. 잠시 후 다시 해 보세요."; }
            catch (InvalidDataException x) { Error = x.Message; }
            catch (Exception) { Error = "설치 파일을 받지 못했습니다. 인터넷 연결을 확인하고 다시 해 보세요."; }
            if (!IsDisposed && !stop.IsCancellationRequested) DialogResult = Saved != null ? DialogResult.OK : DialogResult.Cancel;
        };
    }
}
