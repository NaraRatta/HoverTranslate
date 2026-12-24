// 번역 기록과 자동 실행. 설정 파일과 같은 폴더에 글자 파일로 저장하고, 밖으로 보내지 않는다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

static class Table
{
    static string Pack(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n").Replace("\t", "\\t"); }
    static string Unpack(string s) { return Regex.Replace(s, @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value == "t" ? "\t" : m.Groups[1].Value); }
    public static string[] Cells(string row) { return row.Split('\t').Select(Unpack).ToArray(); }
    public static string Row(params string[] cells) { return string.Join("\t", cells.Select(Pack)); }

    public static List<string[]> Load(string file)
    {
        try { return File.ReadAllLines(file, Encoding.UTF8).Select(Cells).ToList(); }
        catch (IOException) { return new List<string[]>(); }
        catch (UnauthorizedAccessException) { return new List<string[]>(); }
    }

    // 쓰다가 꺼져도 원래 파일이 남도록 새 파일에 다 쓴 뒤 바꾼다.
    public static bool Save(string file, IEnumerable<string> rows)
    {
        try
        {
            string temp = file + ".new";
            File.WriteAllLines(temp, rows, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

class Record { public DateTime At; public string Lang, Source, Target, Before = ""; public bool Edited; }

static class History
{
    const int Most = 5000;
    public static List<Record> All = new List<Record>();   // 오래된 것부터
    static bool dirty; static DateTime dirtyAt;
    static string FilePath { get { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Settings.FilePath)), "history.txt"); } }

    public static void Load()
    {
        All = new List<Record>();
        foreach (var c in Table.Load(FilePath))
        {
            long at;
            if (c.Length >= 6 && long.TryParse(c[0], out at) && at > 0 && at < DateTime.MaxValue.Ticks) All.Add(new Record { At = new DateTime(at), Lang = c[1], Edited = c[2] == "edit", Source = c[3], Target = c[4], Before = c[5] });
        }
    }

    // 같은 글을 다시 번역하면 새로 쌓지 않고 맨 위로 올린다.
    public static void Add(string lang, string source, string target, Func<string, string, bool> alike)
    {
        All.RemoveAll(r => !r.Edited && r.Lang == lang && r.Source == source);
        var last = All.LastOrDefault(r => !r.Edited);
        if (last != null && last.Lang == lang && DateTime.Now - last.At < TimeSpan.FromMinutes(1) && alike(last.Source, source)) All.Remove(last);
        All.Add(new Record { At = DateTime.Now, Lang = lang, Source = source, Target = target });
        if (All.Count > Most) All.RemoveRange(0, All.Count - Most);
        Touch();
    }

    public static void Put(Record r) { r.At = DateTime.Now; All.Remove(r); All.Add(r); Touch(); }
    public static void Remove(ICollection<Record> gone) { var set = new HashSet<Record>(gone); All.RemoveAll(set.Contains); Touch(); Flush(true); }

    static void Touch() { if (!dirty) dirtyAt = DateTime.UtcNow; dirty = true; }

    // 번역할 때마다 디스크에 쓰지 않도록 몇 초씩 모아서 저장한다.
    public static void Flush(bool now)
    {
        if (!dirty || (!now && DateTime.UtcNow - dirtyAt < TimeSpan.FromSeconds(5))) return;
        dirtyAt = DateTime.UtcNow;
        if (Table.Save(FilePath, All.Select(r => Table.Row(r.At.Ticks.ToString(), r.Lang, r.Edited ? "edit" : "auto", r.Source, r.Target, r.Before)))) dirty = false;
    }
}

// 컴퓨터를 켤 때 함께 실행하기. 설정 창 없이 바로 번역을 켠다.
static class AutoStart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Entry = "HoverTranslate";
    static string Command { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --background"; } }

    public static bool On
    {
        get { try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue(Entry) != null; } catch (Exception) { return false; } }
    }

    public static bool Set(bool on)
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key)) { if (on) k.SetValue(Entry, Command); else k.DeleteValue(Entry, false); }
            return true;
        }
        catch (Exception) { return false; }
    }

    // 앱 폴더를 옮겨서 등록해 둔 파일이 없어졌으면 새 위치로 고친다.
    public static void Repair()
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key))
            {
                string v = k == null ? null : k.GetValue(Entry) as string;
                if (v != null && !File.Exists(v.Split('"').ElementAtOrDefault(1) ?? "")) Set(true);
            }
        }
        catch (Exception) { }
    }
}
