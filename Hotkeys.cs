// 단축키. 처음에는 입력 번역(오른쪽 Ctrl + /)과 번역용 마우스(Pause)만 있고, 나머지는 사용자가 정해야 생긴다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Hotkey
{
    public const int Alt = 1, Ctrl = 2, Shift = 4, Win = 8, RightCtrl = 16;
    public int Mods, Key;

    public static Hotkey Parse(string s)
    {
        var p = s.Split(','); int m, k;
        return p.Length == 2 && int.TryParse(p[0], out m) && int.TryParse(p[1], out k) && k > 0 && k < 255 ? new Hotkey { Mods = m & 31, Key = k } : null;
    }
    public override string ToString() { return Mods + "," + Key; }
    public bool Same(Hotkey o) { return o != null && o.Key == Key && o.Mods == Mods; }

    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    public string Name
    {
        get
        {
            var k = (Keys)Key; uint c = MapVirtualKey((uint)Key, 2) & 0xFFFF;
            string name = k >= Keys.F1 && k <= Keys.F24 ? k.ToString() : k == Keys.Space ? "Space" : k >= Keys.NumPad0 && k <= Keys.NumPad9 ? "숫자패드 " + (Key - 96) : c > 32 && c != 127 ? ((char)c).ToString().ToUpperInvariant() : k.ToString();
            return ((Mods & RightCtrl) != 0 ? "오른쪽 Ctrl + " : "") + ((Mods & Ctrl) != 0 ? "Ctrl + " : "") + ((Mods & Alt) != 0 ? "Alt + " : "") + ((Mods & Shift) != 0 ? "Shift + " : "") + ((Mods & Win) != 0 ? "Win + " : "") + name;
        }
    }
}

// 단축키를 Windows에 등록하고 눌린 것을 알려준다.
// Windows는 좌우 Ctrl을 구별해 등록해 주지 않는다. 그래서 오른쪽 Ctrl을 누르고 있는 동안에만 등록해, 왼쪽 Ctrl 조합은 쓰던 프로그램으로 그대로 가게 한다.
class Hotkeys : NativeWindow, IDisposable
{
    public static readonly string[] Actions = { "compose", "area", "toggle", "copy", "again", "second" };
    public static readonly string[] Names = { "입력 번역 창 열기", "끌어서 번역", "번역 켜기/끄기", "마지막 번역 복사", "다른 모델로 번역", "번역용 마우스 꺼내기" };
    Dictionary<string, Hotkey> keys = new Dictionary<string, Hotkey>();
    readonly HashSet<int> live = new HashSet<int>();
    bool held, on;
    public event Action<string> Pressed;

    [StructLayout(LayoutKind.Sequential)] struct RawDevice { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RawDevice[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint header);

    public Hotkeys() { CreateHandle(new CreateParams { Parent = (IntPtr)(-3) }); }   // 보이지 않는 메시지 전용 창

    bool Register(int id, int mods, int key)
    {
        if (!Native.RegisterHotKey(Handle, id, 0x4000u | (uint)(mods & 15), (uint)key)) return false;
        live.Add(id); return true;
    }
    void Drop(Func<int, bool> which) { foreach (var id in live.Where(which).ToList()) { Native.UnregisterHotKey(Handle, id); live.Remove(id); } }

    // 등록하지 못한(다른 프로그램이 쓰는) 단축키의 이름들을 돌려준다.
    public List<string> Set(Dictionary<string, Hotkey> next)
    {
        Stop(); keys = next; on = true;
        var failed = new List<string>();
        for (int i = 0; i < Actions.Length; i++)
        {
            Hotkey k; if (!keys.TryGetValue(Actions[i], out k) || k == null || (k.Mods & Hotkey.RightCtrl) != 0) continue;
            if (!Register(i + 1, k.Mods, k.Key)) failed.Add(Names[i] + " (" + k.Name + ")");
        }
        Watch(keys.Values.Any(k => k != null && (k.Mods & Hotkey.RightCtrl) != 0));
        return failed;
    }

    public void Stop() { on = false; held = false; Drop(id => true); Watch(false); }

    bool watching;
    void Watch(bool yes)
    {
        if (yes == watching) return;
        watching = yes;
        RegisterRawInputDevices(new[] { new RawDevice { Page = 1, Usage = 6, Flags = yes ? 0x100u : 1u, Target = yes ? Handle : IntPtr.Zero } }, 1, (uint)Marshal.SizeOf(typeof(RawDevice)));
    }

    // 떼는 신호를 놓쳤을 때(잠금 화면 등)를 위해 가끔 확인한다. 한국어 자판에서는 오른쪽 Ctrl이 한자 키일 수도 있다.
    public void Check() { if (held && !RightDown) Release(); }
    public static bool RightDown { get { return (Native.GetAsyncKeyState(0xA3) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x19) & 0x8000) != 0; } }

    void Release() { held = false; Drop(id => id > 10); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xFF && on)
        {
            var b = new byte[64]; uint size = 64; int head = IntPtr.Size == 8 ? 24 : 16;
            // 오른쪽 Ctrl 말고 다른 키는 보지 않는다.
            if (GetRawInputData(m.LParam, 0x10000003, b, ref size, (uint)head) < 64 && BitConverter.ToInt32(b, 0) == 1 && BitConverter.ToUInt16(b, head) == 0x1D && (b[head + 2] & 2) != 0)
            {
                bool up = (b[head + 2] & 1) != 0;
                if (up) Release();
                else if (!held)
                {
                    held = true;
                    for (int i = 0; i < Actions.Length; i++)
                    {
                        Hotkey k; if (!keys.TryGetValue(Actions[i], out k) || k == null || (k.Mods & Hotkey.RightCtrl) == 0) continue;
                        Register(11 + i, k.Mods | Hotkey.Ctrl, k.Key); Register(21 + i, k.Mods & ~Hotkey.Ctrl, k.Key);
                    }
                }
            }
        }
        if (m.Msg == 0x312) { int i = m.WParam.ToInt32() % 10 - 1; if (i >= 0 && i < Actions.Length && Pressed != null) Pressed(Actions[i]); return; }
        base.WndProc(ref m);
    }

    // 다른 프로그램이 이미 쓰고 있는지
    public static bool Free(Hotkey k, IntPtr window)
    {
        int mods = (k.Mods & Hotkey.RightCtrl) != 0 ? k.Mods | Hotkey.Ctrl : k.Mods;
        if (!Native.RegisterHotKey(window, 99, 0x4000u | (uint)(mods & 15), (uint)k.Key)) return false;
        Native.UnregisterHotKey(window, 99); return true;
    }

    public void Dispose() { Stop(); DestroyHandle(); }
}

// 단축키를 정하는 창
class HotkeyForm : Form
{
    class KeyBox : TextBox
    {
        public Hotkey Value; public Action<Hotkey> Chosen;
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        public void Set(Hotkey k) { Value = k; Text = k == null ? "없음" : k.Name; }
        protected override bool ProcessCmdKey(ref Message m, Keys data)
        {
            var key = data & Keys.KeyCode;
            if (key == Keys.Tab || (data == Keys.Escape)) return base.ProcessCmdKey(ref m, data);
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.HanjaMode || key == Keys.ProcessKey || key == Keys.HangulMode) return true;
            if (data == Keys.Back || data == Keys.Delete) { Chosen(null); return true; }
            bool right = Hotkeys.RightDown, left = GetKeyState(0xA2) < 0;
            int mods = (right && !left ? Hotkey.RightCtrl : (data & Keys.Control) != 0 ? Hotkey.Ctrl : 0) | ((data & Keys.Alt) != 0 ? Hotkey.Alt : 0) | ((data & Keys.Shift) != 0 ? Hotkey.Shift : 0) | (GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0 ? Hotkey.Win : 0);
            Chosen(new Hotkey { Mods = mods, Key = (int)key });
            return true;
        }
    }

    readonly KeyBox[] boxes = new KeyBox[Hotkeys.Actions.Length];
    readonly Label note = new Label();
    public Dictionary<string, Hotkey> Result { get { return Enumerable.Range(0, boxes.Length).ToDictionary(i => Hotkeys.Actions[i], i => boxes[i].Value); } }

    public HotkeyForm(Dictionary<string, Hotkey> keys, float s, Icon icon)
    {
        Func<float, int> S = v => (int)(v * s);
        Text = "단축키"; Icon = icon; AutoScaleMode = AutoScaleMode.None; BackColor = Color.White; Font = new Font("Malgun Gothic", 13 * s, GraphicsUnit.Pixel);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(S(520), S(388));
        Controls.Add(new Label { Text = "칸을 누르고 쓰고 싶은 키를 그대로 누르세요.\n눌러도 바뀌지 않으면 다른 프로그램이 이미 쓰는 키입니다.", ForeColor = Color.FromArgb(95, 99, 104), Bounds = new Rectangle(S(20), S(12), S(480), S(38)) });
        for (int i = 0; i < boxes.Length; i++)
        {
            int n = i; float y = 56 + i * 41;
            Controls.Add(new Label { Text = Hotkeys.Names[i], Bounds = new Rectangle(S(20), S(y + 4), S(150), S(22)) });
            var b = boxes[i] = new KeyBox { ReadOnly = true, ImeMode = ImeMode.Disable, BackColor = Color.White, TextAlign = HorizontalAlignment.Center, ShortcutsEnabled = false, AccessibleName = Hotkeys.Names[i], Bounds = new Rectangle(S(176), S(y), S(236), S(26)) };
            Hotkey k; keys.TryGetValue(Hotkeys.Actions[i], out k); b.Set(k);
            b.Chosen = v => Choose(n, v);
            var x = new Button { Text = "지우기", FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(S(420), S(y - 1), S(80), S(28)), AccessibleName = Hotkeys.Names[i] + " 지우기" };
            x.Click += (o, e) => Choose(n, null);
            Controls.Add(b); Controls.Add(x);
        }
        note.ForeColor = Color.FromArgb(197, 57, 41); note.Bounds = new Rectangle(S(20), S(300), S(480), S(38)); Controls.Add(note);
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(26, 115, 232), ForeColor = Color.White, Bounds = new Rectangle(S(306), S(344), S(94), S(32)) };
        var no = new Button { Text = "취소", DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(S(406), S(344), S(94), S(32)) };
        Controls.Add(ok); Controls.Add(no); CancelButton = no; ActiveControl = ok;
    }

    void Choose(int n, Hotkey k)
    {
        note.Text = "";
        if (k != null)
        {
            bool function = (k.Key >= 0x70 && k.Key <= 0x87) || k.Key == 0x13 || k.Key == 0x91;   // 글을 쓸 때 누르지 않는 키
            if (!function && (k.Mods & ~Hotkey.Shift) == 0) { note.Text = "글을 쓸 때 눌리지 않게 Ctrl, Alt, Win 가운데 하나와 함께 누르세요. (F1~F12, Pause, Scroll Lock은 혼자서도 됩니다)"; return; }
            for (int i = 0; i < boxes.Length; i++) if (i != n && k.Same(boxes[i].Value)) { note.Text = "'" + Hotkeys.Names[i] + "'에서 이미 쓰는 단축키입니다."; return; }
            if (!Hotkeys.Free(k, Handle)) { note.Text = k.Name + "은(는) 다른 프로그램이 쓰고 있습니다. 다른 키를 골라 주세요."; return; }
        }
        boxes[n].Set(k);
    }
}
