// PP-OCRv6 글자 인식(ONNX Runtime). 글이 있는 자리를 찾는 모델과, 한 줄을 읽는 모델을 차례로 쓴다.
// 관리형 라이브러리 여러 개를 따로 붙이지 않으려고 onnxruntime.dll의 C 함수를 직접 부른다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

static class Ort
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);

    delegate IntPtr GetApiBaseFn();
    delegate IntPtr GetApiFn(uint version);
    delegate IntPtr GetErrorFn(IntPtr status);
    delegate IntPtr CreateEnvFn(int level, byte[] name, out IntPtr env);
    delegate IntPtr CreateSessionFn(IntPtr env, [MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr options, out IntPtr session);
    delegate IntPtr RunFn(IntPtr session, IntPtr options, IntPtr[] inNames, IntPtr[] inputs, UIntPtr inCount, IntPtr[] outNames, UIntPtr outCount, IntPtr[] outputs);
    delegate IntPtr NewFn(out IntPtr made);
    delegate IntPtr SetIntFn(IntPtr options, int value);
    delegate IntPtr OnFn(IntPtr options);
    delegate IntPtr TensorFn(IntPtr memory, IntPtr data, UIntPtr bytes, long[] shape, UIntPtr rank, int type, out IntPtr value);
    delegate IntPtr GetFn(IntPtr of, out IntPtr result);
    delegate IntPtr DimsFn(IntPtr info, long[] dims, UIntPtr count);
    delegate IntPtr MemoryFn(int allocator, int type, out IntPtr memory);
    delegate void FreeFn(IntPtr it);

    static IntPtr api, env, memory;
    static RunFn run; static TensorFn tensor; static GetFn data, shapeOf; static DimsFn dims; static FreeFn freeValue, freeShape;
    static readonly IntPtr inName = Marshal.StringToHGlobalAnsi("x"), outName = Marshal.StringToHGlobalAnsi("fetch_name_0");

    // OrtApi는 함수 주소가 정해진 순서로 놓인 표다. 순서는 버전이 올라가도 바뀌지 않는다.
    static T Fn<T>(int index) { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(api, index * IntPtr.Size), typeof(T)); }

    static void Check(IntPtr status)
    {
        if (status == IntPtr.Zero) return;
        string why = Marshal.PtrToStringAnsi(Fn<GetErrorFn>(2)(status));
        Fn<FreeFn>(93)(status);
        throw new InvalidOperationException(why);
    }

    public static void Load(string dll)
    {
        if (api != IntPtr.Zero) return;
        // Windows에도 옛 버전의 같은 파일이 있어서, 반드시 전체 경로로 연다.
        IntPtr lib = LoadLibraryEx(dll, IntPtr.Zero, 0x1100);
        if (lib == IntPtr.Zero) throw new InvalidOperationException("onnxruntime.dll을 열지 못했습니다. (" + Marshal.GetLastWin32Error() + ")");
        var getBase = (GetApiBaseFn)Marshal.GetDelegateForFunctionPointer(GetProcAddress(lib, "OrtGetApiBase"), typeof(GetApiBaseFn));
        api = ((GetApiFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(getBase()), typeof(GetApiFn)))(17);
        if (api == IntPtr.Zero) throw new InvalidOperationException("onnxruntime.dll 버전이 맞지 않습니다.");
        Check(Fn<CreateEnvFn>(3)(3, Encoding.ASCII.GetBytes("ocr\0"), out env));
        Check(Fn<MemoryFn>(69)(1, 0, out memory));
        run = Fn<RunFn>(9); tensor = Fn<TensorFn>(49); data = Fn<GetFn>(51); shapeOf = Fn<GetFn>(65); dims = Fn<DimsFn>(62); freeValue = Fn<FreeFn>(96); freeShape = Fn<FreeFn>(99);
    }

    public static IntPtr Open(string model)
    {
        IntPtr options, session;
        Check(Fn<NewFn>(10)(out options));
        try
        {
            Check(Fn<SetIntFn>(24)(options, Math.Max(1, Math.Min(6, Environment.ProcessorCount / 2))));
            Check(Fn<OnFn>(17)(options));   // 입력 크기가 매번 달라서 메모리 배치를 외워 두지 않는다
            Check(Fn<OnFn>(19)(options));   // 쓴 메모리를 붙들고 있지 않는다
            Check(Fn<CreateSessionFn>(7)(env, model, options, out session));
            return session;
        }
        finally { Fn<FreeFn>(100)(options); }
    }

    // 결과를 복사하지 않고 use에 바로 넘긴다.
    public static void Run(IntPtr session, float[] input, long[] shape, Action<IntPtr, long[]> use)
    {
        var pin = GCHandle.Alloc(input, GCHandleType.Pinned);
        IntPtr value = IntPtr.Zero, info = IntPtr.Zero; var output = new IntPtr[1];
        try
        {
            Check(tensor(memory, pin.AddrOfPinnedObject(), (UIntPtr)(input.Length * 4L), shape, (UIntPtr)shape.Length, 1, out value));
            Check(run(session, IntPtr.Zero, new[] { inName }, new[] { value }, (UIntPtr)1, new[] { outName }, (UIntPtr)1, output));
            Check(shapeOf(output[0], out info));
            var size = new long[session == PaddleOcr.Finder ? 4 : 3];
            Check(dims(info, size, (UIntPtr)size.Length));
            IntPtr p; Check(data(output[0], out p));
            use(p, size);
        }
        finally
        {
            if (info != IntPtr.Zero) freeShape(info);
            if (output[0] != IntPtr.Zero) freeValue(output[0]);
            if (value != IntPtr.Zero) freeValue(value);
            pin.Free();
        }
    }
}

// 화면에서 찾은 글 한 덩어리. 읽기 전에는 Text가 null이다.
class PaddleBox { public RectangleF R; public string Text; public float[] X; }

static class PaddleOcr
{
    static readonly string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ocr");
    static readonly string[] Files = { "det.onnx", "rec.onnx", "chars.txt", "onnxruntime.dll" };
    static readonly object gate = new object();
    static string[] chars;
    static IntPtr reader;
    static bool broken;
    public static IntPtr Finder { get; private set; }

    // 한글, 키릴 문자, 그리스 문자는 이 모델이 배우지 않았다.
    public static bool Knows(string code) { return code != "ko" && code != "ru" && code != "el"; }
    public static bool Available { get { return !broken && Files.All(f => File.Exists(Path.Combine(Dir, f))); } }

    // 처음 한 번 모델을 읽어 들인다. 못 쓰는 PC면 false이고, 그때는 Windows 글자 인식만 쓴다.
    public static bool Start()
    {
        lock (gate)
        {
            if (reader != IntPtr.Zero) return true;
            if (!Available) return false;
            try
            {
                chars = File.ReadAllText(Path.Combine(Dir, "chars.txt"), Encoding.UTF8).Split('\n');
                Ort.Load(Path.Combine(Dir, "onnxruntime.dll"));
                Finder = Ort.Open(Path.Combine(Dir, "det.onnx"));
                reader = Ort.Open(Path.Combine(Dir, "rec.onnx"));
                return true;
            }
            catch (Exception) { broken = true; return false; }
        }
    }

    static Bitmap Scale(Bitmap src, RectangleF part, int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(b))
        using (var edge = new ImageAttributes())
        {
            edge.SetWrapMode(WrapMode.TileFlipXY);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new[] { new PointF(0, 0), new PointF(w, 0), new PointF(0, h) }, part, GraphicsUnit.Pixel, edge);
        }
        return b;
    }

    // 글이 있는 자리를 모두 찾는다. 읽지는 않는다.
    public static List<PaddleBox> Find(Bitmap shot)
    {
        double zoom = Math.Min(1.5, Math.Sqrt(2.2e6 / (shot.Width * (double)shot.Height)));
        int W = Math.Max(1, (int)Math.Round(shot.Width * zoom / 32)) * 32, H = Math.Max(1, (int)Math.Round(shot.Height * zoom / 32)) * 32;
        byte[] px;
        using (var b = Scale(shot, new RectangleF(0, 0, shot.Width, shot.Height), W, H)) px = Reader.Pixels(b);
        var x = new float[3 * W * H];
        float[] mean = { .485f, .456f, .406f }, std = { .229f, .224f, .225f };
        for (int c = 0; c < 3; c++)
            for (int i = 0, o = c * W * H; i < W * H; i++) x[o + i] = (px[i * 4 + c] / 255f - mean[c]) / std[c];
        var map = new float[W * H];
        lock (gate) Ort.Run(Finder, x, new long[] { 1, 3, H, W }, (p, size) => Marshal.Copy(p, map, 0, map.Length));

        var found = new List<PaddleBox>();
        var seen = new bool[W * H]; var stack = new Stack<int>();
        for (int s = 0; s < map.Length; s++)
        {
            if (seen[s] || map[s] <= .2f) continue;
            int l = W, t = H, r = 0, b = 0;
            seen[s] = true; stack.Push(s);
            while (stack.Count > 0)
            {
                int k = stack.Pop(), kx = k % W, ky = k / W;
                l = Math.Min(l, kx); r = Math.Max(r, kx + 1); t = Math.Min(t, ky); b = Math.Max(b, ky + 1);
                for (int ny = Math.Max(0, ky - 1); ny <= Math.Min(H - 1, ky + 1); ny++)
                    for (int nx = Math.Max(0, kx - 1); nx <= Math.Min(W - 1, kx + 1); nx++)
                    {
                        int n = ny * W + nx;
                        if (!seen[n] && map[n] > .2f) { seen[n] = true; stack.Push(n); }
                    }
            }
            if (r - l < 3 || b - t < 3) continue;
            double sum = 0;
            for (int y = t; y < b; y++) for (int i = l; i < r; i++) sum += map[y * W + i];
            if (sum / ((r - l) * (b - t)) < .4) continue;
            float e = (r - l) * (b - t) * 1.4f / (2 * (r - l + b - t)), fx = shot.Width / (float)W, fy = shot.Height / (float)H;   // 모델은 글자보다 좁게 칠하므로 되넓힌다
            found.Add(new PaddleBox { R = RectangleF.FromLTRB(Math.Max(0, (l - e) * fx), Math.Max(0, (t - e) * fy), Math.Min(shot.Width, (r + e) * fx), Math.Min(shot.Height, (b + e) * fy)) });
        }
        return found;
    }

    // 고른 덩어리들을 읽는다. 너비가 비슷한 것끼리 묶어 한 번에 넣는다.
    public static void Read(Bitmap shot, IEnumerable<PaddleBox> boxes)
    {
        const int H = 48, Max = 3200;
        Func<PaddleBox, int> width = q => Math.Max(8, Math.Min(Max, (int)Math.Ceiling(H * q.R.Width / q.R.Height)));
        var todo = boxes.Where(q => q.Text == null).OrderBy(width).ToList();
        for (int from = 0; from < todo.Count; from += 6)
        {
            var group = todo.Skip(from).Take(6).ToList();
            int W = Math.Max(320, group.Max(width));
            var x = new float[group.Count * 3 * H * W];
            for (int n = 0; n < group.Count; n++)
            {
                int w = width(group[n]);
                byte[] px;
                using (var b = Scale(shot, group[n].R, w, H)) px = Reader.Pixels(b);
                for (int c = 0; c < 3; c++)
                    for (int y = 0; y < H; y++)
                        for (int i = 0, o = ((n * 3 + c) * H + y) * W; i < w; i++) x[o + i] = px[(y * w + i) * 4 + c] / 127.5f - 1;
            }
            lock (gate) Ort.Run(reader, x, new long[] { group.Count, 3, H, W }, (p, size) =>
            {
                int steps = (int)size[1], kinds = (int)size[2];
                var row = new float[kinds];
                for (int n = 0; n < group.Count; n++)
                {
                    var text = new StringBuilder(); var at = new List<float>(); int last = 0;
                    float scale = group[n].R.Width / width(group[n]) * W / steps;
                    for (int s = 0; s < steps; s++)
                    {
                        Marshal.Copy(IntPtr.Add(p, (n * steps + s) * kinds * 4), row, 0, kinds);
                        int best = 0;
                        for (int k = 1; k < kinds; k++) if (row[k] > row[best]) best = k;
                        if (best != 0 && best != last)
                        {
                            string c = best <= chars.Length ? chars[best - 1] : " ";
                            text.Append(c);
                            for (int k = 0; k < c.Length; k++) at.Add(group[n].R.Left + (s + .5f) * scale);
                        }
                        last = best;
                    }
                    group[n].Text = text.ToString(); group[n].X = at.ToArray();
                }
            });
        }
    }
}
