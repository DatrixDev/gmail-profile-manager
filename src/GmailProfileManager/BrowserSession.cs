using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GmailProfileManager;

public sealed class BrowserSession : IDisposable
{
    private readonly string directory;
    private readonly Process process;
    private readonly ProxyBridge? bridge;
    private readonly HttpClient http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(8) };
    private string endpoint = "";
    public BrowserSession(BrowserProfile profile, ProxyConfig? proxy, string? root = null)
    {
        ValidateUrl(profile.Url);
        if (!Regex.IsMatch(profile.Id, "^[a-f0-9]{32}$")) throw new ArgumentException("ID profile không hợp lệ.");
        if (!Regex.IsMatch(profile.Language, "^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$")) throw new ArgumentException("Ngôn ngữ không hợp lệ.");
        directory = Path.Combine(root ?? Path.Combine(Store.Root, "profiles"), profile.Id);
        Directory.CreateDirectory(directory);
        string activeFile = Path.Combine(directory, "DevToolsActivePort");
        if (File.Exists(activeFile)) File.Delete(activeFile);
        string binary = FindBrowser(profile.Browser);
        var start = new ProcessStartInfo(binary) { UseShellExecute = false };
        foreach (string arg in new[] { "--user-data-dir=" + directory, "--remote-debugging-port=0", "--remote-debugging-address=127.0.0.1",
            "--no-first-run", "--no-default-browser-check", "--lang=" + profile.Language,
            "--window-size=" + Math.Clamp(profile.Width, 640, 3840) + "," + Math.Clamp(profile.Height, 480, 2160) })
            start.ArgumentList.Add(arg);
        try
        {
            if (proxy != null)
            {
                bridge = new ProxyBridge(proxy);
                start.ArgumentList.Add("--proxy-server=http://127.0.0.1:" + bridge.Port);
                // Keep proxied web traffic on TCP; WebRTC/fingerprint parameters are untouched.
                start.ArgumentList.Add("--disable-quic");
            }
            start.ArgumentList.Add(profile.Url);
            process = Process.Start(start) ?? throw new IOException("Không mở được trình duyệt.");
        }
        catch { bridge?.Dispose(); throw; }
    }
    public static string FindBrowser(string browser)
    {
        string suffix = browser == "Edge" ? @"Microsoft\Edge\Application\msedge.exe" : @"Google\Chrome\Application\chrome.exe";
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
        {
            var path = Path.Combine(root, suffix); if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Chưa tìm thấy " + browser + ". Hãy cài trình duyệt hoặc chọn trình duyệt khác.");
    }
    public static void ValidateUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo != "")
            throw new ArgumentException("URL phải bắt đầu bằng http:// hoặc https://, không chứa mật khẩu.");
    }
    public async Task Ready()
    {
        for (int i = 0; i < 100; i++)
        {
            var path = Path.Combine(directory, "DevToolsActivePort");
            if (File.Exists(path))
            {
                try
                {
                    var lines = await File.ReadAllLinesAsync(path);
                    if (lines.Length >= 2 && int.TryParse(lines[0], out int port) && port > 0) { endpoint = "http://127.0.0.1:" + port; return; }
                }
                catch (IOException) { }
            }
            if (process.HasExited) throw new IOException("Trình duyệt đã đóng hoặc profile đang được chương trình khác sử dụng.");
            await Task.Delay(150);
        }
        throw new TimeoutException("Chưa kết nối được trình duyệt. Hãy đóng profile rồi mở lại.");
    }
    public async Task<List<(string Id, string Title, string Url, string Socket)>> Tabs()
    {
        if (endpoint == "") await Ready();
        using var doc = JsonDocument.Parse(await http.GetStringAsync(endpoint + "/json/list"));
        return doc.RootElement.EnumerateArray().Where(t => t.GetProperty("type").GetString() == "page")
            .Select(t => (t.GetProperty("id").GetString()!, t.GetProperty("title").GetString() ?? "", t.GetProperty("url").GetString() ?? "", t.GetProperty("webSocketDebuggerUrl").GetString()!)).ToList();
    }
    public static async Task<JsonElement> Evaluate(string socket, string expression, bool diagnostics = false)
    {
        var uri = new Uri(socket);
        if (uri.Scheme != "ws" || !uri.IsLoopback) throw new ArgumentException("Chỉ kết nối điều khiển trên máy này.");
        using var ws = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await ws.ConnectAsync(uri, timeout.Token);
        var message = JsonSerializer.SerializeToUtf8Bytes(new { id = 1, method = "Runtime.evaluate", @params = new { expression, returnByValue = true, awaitPromise = true } });
        await ws.SendAsync(message, WebSocketMessageType.Text, true, timeout.Token);
        var buffer = new byte[16384];
        while (true)
        {
            using var memory = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close) throw new IOException("Tab đã đóng.");
                await memory.WriteAsync(buffer.AsMemory(0, result.Count), timeout.Token);
                if (memory.Length > 2_000_000) throw new IOException("Phản hồi trình duyệt quá lớn.");
            } while (!result.EndOfMessage);
            using var doc = JsonDocument.Parse(memory.ToArray());
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var id) || id.GetInt32() != 1) continue;
            if (root.TryGetProperty("error", out _)) throw new IOException("Không thực hiện được thao tác trong tab.");
            var data = root.GetProperty("result");
            if (data.TryGetProperty("exceptionDetails", out var details)) throw new IOException(diagnostics ? details.GetRawText() : "Trang không cho điền hoặc selector không hợp lệ.");
            return data.GetProperty("result").TryGetProperty("value", out var value) ? value.Clone() : JsonSerializer.SerializeToElement<object?>(null);
        }
    }
    public const string EnvironmentScript = "JSON.stringify({userAgent:navigator.userAgent,language:navigator.language,languages:navigator.languages,platform:navigator.platform,screen:{width:screen.width,height:screen.height},viewport:{width:innerWidth,height:innerHeight},timezone:Intl.DateTimeFormat().resolvedOptions().timeZone},null,2)";
    public static string FillScript(string expectedUrl, Dictionary<string,string> fields)
    {
        // Exact URL is rechecked inside the page so a redirect cannot change the destination.
        return "(() => { if(location.href !== " + JsonSerializer.Serialize(expectedUrl) + ") throw Error('Trang đã thay đổi'); const fields = " + JsonSerializer.Serialize(fields) + @";
const done=[], missing=[];
for (const [selector,text] of Object.entries(fields)) {
 const matches=document.querySelectorAll(selector);
 if(matches.length!==1){missing.push(selector);continue;}
 const el=matches[0];
 if(!(el instanceof HTMLInputElement) || !['text','email','search'].includes(el.type) ||
    el.disabled || el.readOnly || !el.getClientRects().length){missing.push(selector);continue;}
 Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(el,text);
 el.dispatchEvent(new Event('input',{bubbles:true}));
 el.dispatchEvent(new Event('change',{bubbles:true}));
 done.push(selector);
}
return {done,missing};
})()";
    }
    public async Task Close()
    {
        try
        {
            if (endpoint != "")
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync(endpoint + "/json/version"));
                string socket = doc.RootElement.GetProperty("webSocketDebuggerUrl").GetString()!;
                using var ws = new ClientWebSocket();
                using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                await ws.ConnectAsync(new Uri(socket), ct.Token);
                await ws.SendAsync(Encoding.UTF8.GetBytes("{\"id\":1,\"method\":\"Browser.close\"}"), WebSocketMessageType.Text, true, ct.Token);
            }
            else if (!process.HasExited) process.CloseMainWindow();
        }
        catch { if (!process.HasExited) process.CloseMainWindow(); }
        finally { Dispose(); }
    }
    public bool Running { get { try { return !process.HasExited; } catch { return false; } } }
    public void Dispose() { bridge?.Dispose(); http.Dispose(); process.Dispose(); }
}
