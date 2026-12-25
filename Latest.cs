// 깃허브 Releases의 최신 버전을 확인하고 설치 파일을 받는다. 앱의 업데이트와 설치 프로그램이 함께 쓴다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

class Release { public Version Version; public string Url, Sha; public long Size; }

static class Latest
{
    public const string Repo = "NaraRatta/HoverTranslate"; public const string File = "HoverTranslate-Setup.exe", Temp = "HoverTranslate-update-";
    public const string Page = "https://github.com/" + Repo + "/releases/latest";
    public static string TestServer;   // 시험용: 이 PC의 서버

    // zip: 큰 글자 파일을 받을 때 줄여서 받는다. 설치 파일은 크기를 견주어야 하므로 그대로 받는다.
    public static HttpClient Client(bool zip = false)
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = zip ? DecompressionMethods.GZip : DecompressionMethods.None }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HoverTranslate");
        return http;
    }

    // 새 버전이 있으면 돌려주고, 없으면 null. 버전 번호를 물어볼 뿐 아무것도 보내지 않는다.
    public static async Task<Release> Newer()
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

    // 크기와 SHA-256이 깃허브가 알려준 것과 같아야만 쓴다.
    public static async Task<string> Download(Release r, Action<int> progress, CancellationToken stop)
    {
        string dir = Path.Combine(Path.GetTempPath(), Temp + Guid.NewGuid().ToString("N")), to = Path.Combine(dir, File);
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

    public static void Remove(string dir) { try { System.IO.File.Delete(Path.Combine(dir, File)); Directory.Delete(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
