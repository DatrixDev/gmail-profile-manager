using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GmailProfileManager;
internal static class SelfTests
{
    private static void Check(bool value, string description) { if (!value) throw new Exception("FAIL: " + description); }
    public static async Task Run()
    {
        var temp = Path.Combine(Path.GetTempPath(),"gpm-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        var state = new AppState { Profiles = [new BrowserProfile { Name = "Nguyễn, \"An\"", Notes = "Dòng 1\nDòng 2", Username = "=1+1" }] };
        var store = new Store(Path.Combine(temp,"state.dat")); store.Save(state);
        Check(store.Load().Profiles[0].Name == state.Profiles[0].Name,"Encrypted storage Unicode roundtrip");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(store.FilePath)).Contains("Nguyễn"),"No plaintext storage");
        state.Profiles[0].Notes = "Changed"; store.Save(state);
        Check(Store.Decode(File.ReadAllBytes(store.FilePath + ".bak")).Profiles[0].Notes.Contains("Dòng"),"Atomic backup preserves previous version");
        var imported = Csv.Import(Csv.Export(state.Profiles));
        Check(imported[0].Name == state.Profiles[0].Name && imported[0].Username == "'=1+1","CSV quoting and spreadsheet injection protection");
        Check(Csv.Import("Name,Notes\r\nTest,\"a\nb\"")[0].Notes == "a\nb","CSV multiline");
        try { Csv.Parse("a,\"broken"); throw new Exception("Invalid CSV accepted"); } catch (InvalidDataException) { }
        Check(ProxyConfig.Parse("127.0.0.1:8888:u:p:a").Password == "p:a","Proxy colon password");
        Check(ProxyConfig.Parse("socks5://u:p@127.0.0.1:1080").Kind == "socks5","SOCKS5 parsing");
        try { ProxyConfig.Parse("http://example.com"); throw new Exception("Missing proxy port accepted"); } catch (ArgumentException) { }
        try { BrowserSession.ValidateUrl("javascript:alert(1)"); throw new Exception("Unsafe URL accepted"); } catch (ArgumentException) { }
        var data = Convert.ToBase64String(Encoding.UTF8.GetBytes("Xin chào")).TrimEnd('=').Replace('+','-').Replace('/','_');
        Check(GmailClient.DecodeBody(data) == "Xin chào","Gmail base64url Unicode");
        using (var json = JsonDocument.Parse("{\"mimeType\":\"multipart/alternative\",\"parts\":[{\"mimeType\":\"text/plain\",\"body\":{\"data\":\"" + data + "\"}},{\"filename\":\"private.txt\",\"mimeType\":\"text/plain\",\"body\":{\"data\":\"" + data + "\"}}]}"))
        {
            var plain = new List<string>(); var html = new List<string>(); GmailClient.Bodies(json.RootElement,plain,html);
            Check(plain.Count == 1 && plain[0] == "Xin chào","MIME excludes attachments");
        }
        // Construct and lay out native forms on a dedicated STA thread.
        Exception? uiError = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm(store,new AppState()); form.Show(); Application.DoEvents();
                Check(form.Controls.Count > 0 && form.ClientSize.Width >= 1000,"Native GUI layout");
                using var bitmap = new Bitmap(form.Width,form.Height); form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
                bitmap.Save(Path.Combine(temp,"ui.png"));
                form.Hide();
            }
            catch (Exception ex) { uiError = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (uiError != null) throw uiError;
        await ProxyTest();
        await BrowserTest(temp);
    }
    private static async Task ProxyTest()
    {
        var upstream = new TcpListener(IPAddress.Loopback,0); upstream.Start();
        int port = ((IPEndPoint)upstream.LocalEndpoint).Port;
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serve = Task.Run(async () =>
        {
            using var client = await upstream.AcceptTcpClientAsync(ct.Token);
            var stream = client.GetStream(); string header = await ProxyBridge.Header(stream,ct.Token);
            Check(header.Contains("CONNECT example.test:443") && header.Contains("Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pass"))),"Proxy authentication");
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"),ct.Token);
            var ping = await ProxyBridge.Exact(stream,4,ct.Token);
            Check(Encoding.ASCII.GetString(ping) == "ping","Tunnel upload");
            await stream.WriteAsync(Encoding.ASCII.GetBytes("pong"),ct.Token);
        });
        using var bridge = new ProxyBridge(new ProxyConfig { Host = "127.0.0.1", Port = port, User = "user", Password = "pass" });
        using var local = new TcpClient(); await local.ConnectAsync(IPAddress.Loopback,bridge.Port,ct.Token);
        var down = local.GetStream();
        await down.WriteAsync(Encoding.ASCII.GetBytes("CONNECT example.test:443 HTTP/1.1\r\nHost: example.test:443\r\n\r\n"),ct.Token);
        Check((await ProxyBridge.Header(down,ct.Token)).Contains("200"),"Bridge CONNECT");
        await down.WriteAsync(Encoding.ASCII.GetBytes("ping"),ct.Token);
        Check(Encoding.ASCII.GetString(await ProxyBridge.Exact(down,4,ct.Token)) == "pong","Tunnel download");
        await serve; upstream.Stop();
    }
    private static async Task BrowserTest(string temp)
    {
        var probe = new TcpListener(IPAddress.Loopback,0); probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        using var server = new HttpListener(); string url = "http://127.0.0.1:" + port + "/"; server.Prefixes.Add(url); server.Start();
        using var stop = new CancellationTokenSource();
        var serve = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var context = await server.GetContextAsync().WaitAsync(stop.Token);
                    var html = "<!doctype html><title>Local form fixture</title><form onsubmit='window.submitted=true;return false'><input name='firstName'><input name='lastName'><input name='username'><input name='hiddenField' type='hidden'><input name='password' type='password'><button>Submit</button></form><script>window.submitted=false</script>";
                    byte[] bytes = Encoding.UTF8.GetBytes(html); context.Response.ContentType = "text/html"; await context.Response.OutputStream.WriteAsync(bytes); context.Response.Close();
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
        });
        var profile = new BrowserProfile { Name = "Local fixture", Browser = "Edge", Url = url };
        using var session = new BrowserSession(profile,null,Path.Combine(temp,"profiles"));
        try
        {
            await session.Ready(); var tabs = await session.Tabs(); var tab = tabs.First(t => t.Url == url);
            bool loaded = false;
            string actual = "";
            for (int i=0;i<150;i++)
            {
                var ready = await BrowserSession.Evaluate(tab.Socket,"({url:location.href,ready:document.readyState,hasInput:!!document.querySelector('[name=firstName]')})");
                actual = ready.GetProperty("url").GetString() ?? "";
                if (actual == url && ready.GetProperty("ready").GetString() == "complete" && ready.GetProperty("hasInput").GetBoolean()) { loaded = true; break; }
                await Task.Delay(100);
            }
            Check(loaded,"Fixture loaded at exact URL. Expected " + url + "; actual " + actual);
            var result = await BrowserSession.Evaluate(tab.Socket,BrowserSession.FillScript(url,new() { ["input[name='firstName']"] = "An", ["input[name='lastName']"] = "Nguyễn", ["input[name='username']"] = "sample", ["input[name='password']"] = "excluded" }), diagnostics: true);
            Check(result.GetProperty("done").GetArrayLength() == 3 && result.GetProperty("missing").GetArrayLength() == 1,"Fill only visible text fields");
            var verify = await BrowserSession.Evaluate(tab.Socket,"({first:document.querySelector('[name=firstName]').value,last:document.querySelector('[name=lastName]').value,submitted:window.submitted,pass:document.querySelector('[name=password]').value})");
            Check(verify.GetProperty("first").GetString() == "An" && verify.GetProperty("last").GetString() == "Nguyễn" &&
                !verify.GetProperty("submitted").GetBoolean() && verify.GetProperty("pass").GetString() == "","Manual submission remains untouched");
            var env = await BrowserSession.Evaluate(tab.Socket,BrowserSession.EnvironmentScript);
            Check(env.GetString()!.Contains("userAgent"),"Read environment");
            bool blocked = false;
            try { await BrowserSession.Evaluate(tab.Socket,BrowserSession.FillScript(url + "changed",new() { ["input"] = "wrong" })); }
            catch (IOException) { blocked = true; }
            Check(blocked,"Refuse changed page URL");
        }
        finally { await session.Close(); stop.Cancel(); server.Stop(); await serve; }
    }
}
