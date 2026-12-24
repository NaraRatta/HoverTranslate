// 설치와 제거에 함께 쓰는 것들. 설치한 파일 목록(installed.txt)에 있는 것만 지운다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Installed
{
    public const string Name = "마우스 번역기", Exe = "HoverTranslate.exe", List = "installed.txt";
    public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HoverTranslate", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string StartLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); } }
    public static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }
    public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(4); } }   // 연.월.일.그날 몇 번째

    public static string Location
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k == null ? "" : k.GetValue("InstallLocation") as string ?? ""; }
    }

    public static bool Same(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); } catch (Exception) { return false; }
    }

    // 이 폴더에서 실행 중인 앱. 다른 폴더에 있는 같은 이름의 앱은 건드리지 않는다.
    public static List<Process> Running(string dir)
    {
        int me = Process.GetCurrentProcess().Id; var found = new List<Process>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
        {
            try { if (p.Id != me && Same(p.MainModule.FileName, Path.Combine(dir, Exe))) { found.Add(p); continue; } }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
            p.Dispose();
        }
        return found;
    }

    // 관리자 권한으로 켜 둔 앱은 일반 권한으로 닫을 수 없다.
    public static bool Locked()
    {
        // 꺼지는 중인 앱도 잠깐 이렇게 보이므로 조금 기다려 본다.
        for (int i = 0; i < 10; i++) { if (!Denied()) return false; Thread.Sleep(300); }
        return true;
    }
    static bool Denied()
    {
        int me = Process.GetCurrentProcess().Id;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
            using (p) try { if (p.Id != me) p.MainModule.ToString(); } catch (System.ComponentModel.Win32Exception x) { if (x.NativeErrorCode == 5) return true; } catch (InvalidOperationException) { }
        return false;
    }
    public const string LockedText = "마우스 번역기가 관리자 권한으로 켜져 있어 닫지 못했습니다. 작업 표시줄 오른쪽의 '번' 아이콘을 오른쪽 클릭해 [종료]한 뒤 다시 해 주세요.";

    public static void Stop(string dir)
    {
        foreach (var p in Running(dir)) using (p) try { p.Kill(); p.WaitForExit(10000); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
    }

    // 막 꺼진 프로그램이나 백신이 잠깐 잡고 있을 수 있어 몇 번 더 해 본다.
    public static void Retry(Action a)
    {
        for (int i = 0; ; i++)
            try { a(); return; }
            catch (IOException) { if (i >= 20) throw; Thread.Sleep(250); }
            catch (UnauthorizedAccessException) { if (i >= 20) throw; Thread.Sleep(250); }
    }

    // 폴더 밖을 가리키는 이름은 쓰지 않는다.
    public static string Inside(string dir, string name)
    {
        string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\", full = Path.GetFullPath(Path.Combine(root, name));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length ? full : null;
    }

    public static void Shortcut(string link, string target)
    {
        var l = (IShellLinkW)new ShellLink();
        l.SetPath(target); l.SetWorkingDirectory(Path.GetDirectoryName(target)); l.SetDescription("마우스를 올린 글자를 번역합니다"); l.SetIconLocation(target, 0);
        ((IPersistFile)l).Save(link, true);
    }

    // 다른 폴더에 설치한 앱의 바로가기는 지우지 않는다.
    static void RemoveShortcut(string link, string dir)
    {
        if (!File.Exists(link)) return;
        var l = (IShellLinkW)new ShellLink(); ((IPersistFile)l).Load(link, 0);
        var b = new StringBuilder(1024); l.GetPath(b, b.Capacity, IntPtr.Zero, 0);
        if (Same(b.ToString(), Path.Combine(dir, Exe))) File.Delete(link);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr list); void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key); void SetHotkey(short key);
        void GetShowCmd(out int cmd); void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int icon); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    // ---------- 제거 ----------
    // 실행 중인 파일은 스스로 지울 수 없어서, 임시 폴더에 복사한 것이 이어서 지운다.
    public static void Uninstall(bool silent, bool all)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        if (!File.Exists(Path.Combine(dir, List))) { if (!silent) MessageBox.Show("설치 프로그램으로 설치한 앱이 아니어서 제거할 수 없습니다. 폴더를 직접 지워 주세요.", Name); return; }
        if (Locked()) { if (!silent) MessageBox.Show(LockedText, Name); return; }
        if (!silent)
            using (var f = new AskForm(dir)) { if (f.ShowDialog() != DialogResult.OK) return; all = f.All; }
        string temp = Path.Combine(Path.GetTempPath(), "HoverTranslate-uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, temp);
        Process.Start(new ProcessStartInfo(temp, "--uninstall-now " + Process.GetCurrentProcess().Id + (all ? " all" : " keep") + (silent ? " silent" : " show") + " \"" + dir + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    public static void Finish(string[] a)
    {
        bool all = a[2] == "all", silent = a[3] == "silent"; string dir = a[4], left = null;
        try { Process.GetProcessById(int.Parse(a[1])).WaitForExit(15000); } catch (ArgumentException) { }
        try
        {
            if (!File.Exists(Path.Combine(dir, List))) return;
            Stop(dir);
            string models = Models(dir);
            var gone = File.ReadAllLines(Path.Combine(dir, List)).Where(n => n.Length > 0).ToList();
            if (all)
            {
                gone.AddRange(new[] { "settings.txt", "glossary.txt", "history.txt", "error.txt", "glossary.txt.new", "glossary.txt.old", "history.txt.new" });
                if (Directory.Exists(Path.Combine(dir, "packs"))) gone.AddRange(new[] { "*.txt", "*.list", "*.new" }.SelectMany(p => Directory.GetFiles(Path.Combine(dir, "packs"), p)).Select(f => "packs\\" + Path.GetFileName(f)));
                if (Directory.Exists(Path.Combine(dir, "engine")))
                    gone.AddRange(new[] { "*.gguf", "*.gguf.part", "ggml*.dll", "llama*.dll", "llama*.zip*", "llama-server.exe", "libomp.dll", "mtmd.dll", "LICENSE*", "GEMMA-NOTICE.txt" }.SelectMany(p => Directory.GetFiles(Path.Combine(dir, "engine"), p)).Select(f => "engine\\" + Path.GetFileName(f)));
            }
            foreach (var n in gone) { string f = Inside(dir, n); if (f != null) Retry(() => File.Delete(f)); }
            File.Delete(Path.Combine(dir, List));
            foreach (var d in new[] { Path.Combine(dir, "ocr"), Path.Combine(dir, "basic"), Path.Combine(dir, "packs"), Path.Combine(dir, "engine"), dir }) if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            if (all && models.Length > 0 && !Same(models, Path.Combine(dir, "engine")) && Directory.Exists(models)) left = models;
            RemoveShortcut(StartLink, dir); RemoveShortcut(DesktopLink, dir);
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                string run = k == null ? null : k.GetValue("HoverTranslate") as string;
                if (run != null && run.StartsWith("\"" + Path.Combine(dir, Exe) + "\"", StringComparison.OrdinalIgnoreCase)) k.DeleteValue("HoverTranslate", false);
            }
            if (Same(Location, dir)) Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            if (!silent) MessageBox.Show("제거했습니다." + (left != null ? "\n\n번역 모델은 따로 고른 폴더에 있어 남겨 두었습니다. 필요 없으면 직접 지워 주세요.\n" + left : ""), Name);
        }
        catch (Exception e) { if (!silent) MessageBox.Show("일부 파일을 지우지 못했습니다.\n" + e.Message, Name); }
        finally
        {
            // 임시 복사본은 꺼진 뒤 지운다.
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Assembly.GetExecutingAssembly().Location + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
        }
    }

    static string Models(string dir)
    {
        string f = Path.Combine(dir, "settings.txt");
        return File.Exists(f) ? File.ReadAllLines(f).Where(l => l.StartsWith("modelDir=")).Select(l => l.Substring(9)).FirstOrDefault() ?? "" : "";
    }

    class AskForm : Form
    {
        readonly CheckBox all;
        public bool All { get { return all.Checked; } }
        public AskForm(string dir)
        {
            float s; using (var g = CreateGraphics()) s = g.DpiX / 96f;
            Func<float, int> S = v => (int)(v * s);
            Text = Name + " 제거"; Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            AutoScaleMode = AutoScaleMode.None; BackColor = Color.White; Font = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(S(460), S(170));
            Controls.Add(new Label { Text = "마우스 번역기를 제거할까요?", Font = new Font("Malgun Gothic", 16 * s, FontStyle.Bold, GraphicsUnit.Pixel), Bounds = new Rectangle(S(20), S(16), S(420), S(28)) });
            Controls.Add(new Label { Text = dir, AutoEllipsis = true, ForeColor = Color.Gray, Bounds = new Rectangle(S(20), S(46), S(420), S(20)) });
            all = new CheckBox { Text = "번역 모델, 용어집, 번역 기록, 설정도 지우기 (되돌릴 수 없음)", Bounds = new Rectangle(S(20), S(76), S(420), S(26)) };
            var ok = new Button { Text = "제거", DialogResult = DialogResult.OK, Bounds = new Rectangle(S(240), S(122), S(96), S(32)) };
            var no = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(S(344), S(122), S(96), S(32)) };
            Controls.AddRange(new Control[] { all, ok, no }); AcceptButton = no; CancelButton = no;
        }
    }
}
