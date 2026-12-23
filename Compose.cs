// 입력 번역 창. 쓰던 입력창에서 단축키로 띄워 글을 적으면 번역문을 그 입력창에 넣는다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using Timer = System.Windows.Forms.Timer;

// 단축키를 누를 때 쓰던 창과, 거기에 글을 넣을 수 있는지
class InputTarget
{
    public enum Kind { Yes, No, Unknown }
    public IntPtr Window; public Kind State;

    [StructLayout(LayoutKind.Sequential)] struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Move, Caret; public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);

    // 창을 띄우면 포커스가 옮겨 가므로 그 전에 부른다.
    public static async Task<InputTarget> Now()
    {
        var t = new InputTarget { Window = Native.GetForegroundWindow(), State = Kind.Unknown };
        var name = new StringBuilder(64); GetClassName(t.Window, name, 64);
        if (t.Window == IntPtr.Zero || new[] { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" }.Contains(name.ToString())) { t.State = Kind.No; return t; }
        var g = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
        if (GetGUIThreadInfo(0, ref g) && g.Caret != IntPtr.Zero) { t.State = Kind.Yes; return t; }
        // 응답이 느린 프로그램 때문에 창이 늦게 뜨지 않게 한다.
        var ask = Task.Run(() => Ask());
        if (await Task.WhenAny(ask, Task.Delay(500)) == ask) t.State = ask.Result;
        return t;
    }

    static Kind Ask()
    {
        try
        {
            var e = AutomationElement.FocusedElement;
            if (e == null) return Kind.Unknown;
            var type = e.Current.ControlType; object p;
            bool value = e.TryGetCurrentPattern(ValuePattern.Pattern, out p);
            if (value && !((ValuePattern)p).Current.IsReadOnly && (type == ControlType.Edit || type == ControlType.Document || type == ControlType.ComboBox || type == ControlType.Group || type == ControlType.Custom)) return Kind.Yes;
            if (type == ControlType.Edit) return value ? Kind.No : Kind.Yes;
            if (type == ControlType.Document) return value ? Kind.No : Kind.Unknown;
            // 게임처럼 속을 알 수 없는 창은 모른다고 본다.
            return type == ControlType.Window || type == ControlType.Pane || type == ControlType.Custom || type == ControlType.Group ? Kind.Unknown : Kind.No;
        }
        catch (Exception) { return Kind.Unknown; }
    }

    // 원래 창으로 돌아가 붙여넣는다. 돌아가지 못하면 false.
    public async Task<bool> Paste()
    {
        Native.SetForegroundWindow(Window);
        for (int i = 0; i < 25 && Native.GetForegroundWindow() != Window; i++) await Task.Delay(20);
        if (Native.GetForegroundWindow() != Window) return false;
        // 누르고 있는 키가 섞이지 않게 뗄 때까지 기다리고, 안 떼면 뗀 것으로 알린다.
        var mods = new byte[] { 0xA2, 0xA3, 0xA0, 0xA1, 0xA4, 0xA5, 0x19, 0x0D };
        Func<byte, bool> down = k => (Native.GetAsyncKeyState(k) & 0x8000) != 0;
        for (int i = 0; i < 50 && mods.Any(down); i++) await Task.Delay(20);
        foreach (var k in mods.Where(down)) keybd_event(k, 0, 2u | (k == 0xA3 || k == 0xA5 ? 1u : 0u), IntPtr.Zero);
        await Task.Delay(60);
        if (Native.GetForegroundWindow() != Window) return false;
        keybd_event(0xA2, 0x1D, 0, IntPtr.Zero); keybd_event(0x56, 0x2F, 0, IntPtr.Zero);
        await Task.Delay(30);
        keybd_event(0x56, 0x2F, 2, IntPtr.Zero); keybd_event(0xA2, 0x1D, 2, IntPtr.Zero);
        return true;
    }
}

class ComposeForm : Form
{
    static readonly Color Back = Color.FromArgb(32, 33, 36), Field = Color.FromArgb(44, 46, 50), Dim = Color.FromArgb(189, 193, 198), Edge = Color.FromArgb(95, 99, 104);
    readonly bool capturable;
    readonly ComboBox from = Combo("쓰는 언어"), to = Combo("번역할 언어");
    readonly Button swap = new Button { Text = "⇄", FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Field, TabStop = false, AccessibleName = "언어 바꾸기" };
    readonly TextBox text = new TextBox { Multiline = true, AcceptsReturn = true, BorderStyle = BorderStyle.None, BackColor = Field, ForeColor = Color.White, ScrollBars = ScrollBars.None, AccessibleName = "번역할 글" };
    readonly TextBox result = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Back, ForeColor = Color.FromArgb(138, 180, 248), TabStop = false, AccessibleName = "번역문" };
    readonly Label note = new Label { AutoEllipsis = true, UseMnemonic = false };
    readonly Timer typing = new Timer { Interval = 500 };
    readonly Func<string, string, string, CancellationToken, Task<string>> translate;   // 글, 언어, 번역할 언어
    InputTarget target; string done;          // 번역을 마친 글(언어 포함)
    Task current; string running; CancellationTokenSource cancel;
    bool filling, sending;
    float scale;

    public event Action<string, string> LanguagesChosen;

    static ComboBox Combo(string name) { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Field, ForeColor = Color.White, TabStop = false, AccessibleName = name }; }

    public ComposeForm(bool capturable, Func<string, string, string, CancellationToken, Task<string>> translate)
    {
        this.capturable = capturable; this.translate = translate;
        Text = "입력 번역"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
        StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; BackColor = Back;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        foreach (var l in Languages.All) { from.Items.Add(l.Name); to.Items.Add(l.Name); }
        swap.FlatAppearance.BorderColor = Edge; note.ForeColor = Dim;
        Controls.AddRange(new Control[] { text, from, swap, to, result, note });
        text.TextChanged += (s, e) => { if (filling) return; typing.Stop(); typing.Start(); if (text.Text.Trim().Length == 0) { result.Text = ""; done = null; } };
        typing.Tick += (s, e) => { typing.Stop(); var ignored = Run(); };
        EventHandler pick = (s, e) =>
        {
            if (filling) return;
            if (from.SelectedIndex == to.SelectedIndex) { filling = true; if (s == from) to.SelectedIndex = lastFrom; else from.SelectedIndex = lastTo; filling = false; }
            Picked();
        };
        from.SelectedIndexChanged += pick; to.SelectedIndexChanged += pick;
        swap.Click += (s, e) => { filling = true; int a = from.SelectedIndex; from.SelectedIndex = to.SelectedIndex; to.SelectedIndex = a; filling = false; Picked(); };
        // 다른 곳을 누르면 닫는다. 적던 글은 남겨 두었다가 다음에 다시 보여준다.
        Deactivate += (s, e) => { if (Visible && !sending) CloseNow(); };
    }

    int lastFrom, lastTo;
    void Picked()
    {
        lastFrom = from.SelectedIndex; lastTo = to.SelectedIndex;
        if (LanguagesChosen != null) LanguagesChosen(Languages.All[lastFrom].Code, Languages.All[lastTo].Code);
        text.Focus(); typing.Stop(); var ignored = Run();
    }

    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (!capturable) Native.SetWindowDisplayAffinity(Handle, 0x11); }

    int S(float v) { return (int)(v * scale); }

    // place: 화면 배율을 받아 창 자리를 돌려준다.
    public void Open(InputTarget where, string a, string b, float s, Rectangle at)
    {
        target = where; sending = false;
        if (s != scale)
        {
            scale = s;
            from.Font = to.Font = note.Font = swap.Font = new Font("Malgun Gothic", 12 * s, GraphicsUnit.Pixel);
            text.Font = new Font("Malgun Gothic", 15 * s, GraphicsUnit.Pixel); result.Font = new Font("Malgun Gothic", 15 * s, GraphicsUnit.Pixel);
        }
        Bounds = at;
        int w = Width - S(24), h = (Height - S(92)) / 2;
        from.Bounds = new Rectangle(S(12), S(10), S(150), S(26)); swap.Bounds = new Rectangle(S(168), S(9), S(36), S(26)); to.Bounds = new Rectangle(S(210), S(10), S(150), S(26));
        text.Bounds = new Rectangle(S(18), S(48), w - S(12), h); result.Bounds = new Rectangle(S(18), S(60) + h, w - S(12), h);
        note.Bounds = new Rectangle(S(12), Height - S(26), w, S(20));
        filling = true;
        from.SelectedIndex = lastFrom = Math.Max(0, Array.FindIndex(Languages.All, l => l.Code == a)); to.SelectedIndex = lastTo = Math.Max(0, Array.FindIndex(Languages.All, l => l.Code == b));
        filling = false;
        Hint();
        Show(); Activate(); Native.SetForegroundWindow(Handle); text.Focus(); text.SelectAll();
        if (text.Text.Trim().Length > 0) { var ignored = Run(); }
        Invalidate();
    }

    void Hint()
    {
        note.Text = target.State == InputTarget.Kind.No ? "입력창을 선택하지 않아서, Ctrl + Enter를 누르면 클립보드에 복사돼요."
            : target.State == InputTarget.Kind.Yes ? "Enter 줄바꿈 · Ctrl + Enter 번역문 넣기 · Esc 닫기" : "Ctrl + Enter를 누르면 번역문을 넣어요. 안 들어가면 Ctrl + V로 붙여넣으세요.";
    }

    string Key { get { return from.SelectedIndex + ">" + to.SelectedIndex + ":" + text.Text.Trim(); } }

    // 지금 적힌 글을 번역한다. 같은 글을 이미 번역하는 중이면 그 결과를 함께 기다린다.
    Task Run()
    {
        string key = Key;
        if (key == done || text.Text.Trim().Length == 0) return Task.FromResult(0);
        if (running == key && current != null && !current.IsCompleted) return current;
        if (cancel != null) cancel.Cancel();
        cancel = new CancellationTokenSource(); running = key;
        return current = Work(key, text.Text.Trim(), Languages.All[from.SelectedIndex].Code, Languages.All[to.SelectedIndex].Code, cancel.Token);
    }

    async Task Work(string key, string source, string a, string b, CancellationToken stop)
    {
        note.Text = "번역 중…";
        try
        {
            // 줄바꿈이 그대로 남도록 줄마다 번역한다.
            var lines = new List<string>();
            foreach (var line in source.Replace("\r", "").Split('\n')) lines.Add(line.Trim().Length == 0 ? "" : (await translate(line.Trim(), a, b, stop)).Trim());
            if (stop.IsCancellationRequested || key != running) return;
            result.Text = string.Join("\r\n", lines); done = key; Hint();
        }
        catch (EngineException e) { if (key == running) note.Text = e.Message; }
        catch (Exception) { if (key == running && !stop.IsCancellationRequested) note.Text = "번역하지 못했습니다. 잠시 후 다시 해 보세요."; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseNow(); Native.SetForegroundWindow(target.Window); }
        else if (e.KeyCode == Keys.Enter && (e.Control || Hotkeys.RightDown)) { e.SuppressKeyPress = true; BeginInvoke((Action)(() => { var ignored = Send(); })); }
        else if (e.Control && e.KeyCode == Keys.A) { text.SelectAll(); e.SuppressKeyPress = true; }
        base.OnKeyDown(e);
    }

    async Task Send()
    {
        if (sending || text.Text.Trim().Length == 0) return;
        typing.Stop();
        string key = Key;
        await Run();
        if (!Visible || key != Key || done != key || sending) return;   // 그사이 닫거나 고쳤거나, 번역하지 못했다
        sending = true;
        string words = result.Text;
        try { Clipboard.SetText(words); }
        catch (ExternalException) { sending = false; note.Text = "클립보드를 다른 프로그램이 쓰고 있습니다. 다시 눌러 주세요."; return; }
        bool copyOnly = target.State == InputTarget.Kind.No;
        if (!copyOnly)
        {
            Hide();
            if (await target.Paste()) { Clear(); sending = false; return; }
            Show(); Activate();
        }
        note.Text = copyOnly ? "클립보드에 복사했어요. 원하는 곳에서 Ctrl + V를 누르세요." : "쓰던 창으로 돌아가지 못해 클립보드에 복사했어요. Ctrl + V로 붙여넣으세요.";
        await Task.Delay(1200);
        Clear(); sending = false; CloseNow();
    }

    void Clear() { filling = true; text.Text = result.Text = ""; done = null; filling = false; }

    public void CloseNow() { typing.Stop(); if (cancel != null) cancel.Cancel(); running = null; if (Visible) Hide(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var b = new SolidBrush(Field)) { var r = text.Bounds; r.Inflate(S(6), S(5)); e.Graphics.FillRectangle(b, r); }
        using (var p = new Pen(Edge)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing) { if (disposing) typing.Dispose(); base.Dispose(disposing); }
}
