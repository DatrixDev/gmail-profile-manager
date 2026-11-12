using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace GmailProfileManager;

// Loopback-only bridge: supplies upstream credentials without exposing them in Chrome command lines.
public sealed class ProxyBridge : IDisposable
{
    private readonly ProxyConfig proxy;
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    public int Port { get; }
    public ProxyBridge(ProxyConfig proxy)
    {
        proxy.Validate(); this.proxy = proxy;
        listener.Start(); Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }
    private async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            try { var client = await listener.AcceptTcpClientAsync(stop.Token); _ = Handle(client); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { break; }
        }
    }
    internal static async Task<byte[]> Exact(Stream stream, int count, CancellationToken ct)
    {
        byte[] b = new byte[count]; await stream.ReadExactlyAsync(b, ct); return b;
    }
    internal static async Task<string> Header(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(); byte[] one = new byte[1];
        while (bytes.Count < 32768)
        {
            if (await stream.ReadAsync(one, ct) == 0) throw new IOException("Proxy đóng kết nối.");
            bytes.Add(one[0]);
            int n = bytes.Count;
            if (n >= 4 && bytes[n-4] == 13 && bytes[n-3] == 10 && bytes[n-2] == 13 && bytes[n-1] == 10)
                return Encoding.ASCII.GetString(bytes.ToArray());
        }
        throw new IOException("Header proxy quá dài.");
    }
    private async Task<Stream> Tunnel(TcpClient upstream, string host, int port, CancellationToken ct)
    {
        await upstream.ConnectAsync(proxy.Host, proxy.Port, ct);
        Stream stream = upstream.GetStream();
        if (proxy.Kind == "https")
        {
            var tls = new SslStream(stream, false);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = proxy.Host }, ct);
            stream = tls;
        }
        if (proxy.Kind == "socks5")
        {
            await stream.WriteAsync(proxy.User == "" ? new byte[] {5,1,0} : new byte[] {5,2,0,2}, ct);
            var greeting = await Exact(stream, 2, ct);
            if (greeting[0] != 5 || greeting[1] == 255) throw new IOException("SOCKS5 từ chối kết nối.");
            if (greeting[1] == 2)
            {
                var user = Encoding.UTF8.GetBytes(proxy.User); var pass = Encoding.UTF8.GetBytes(proxy.Password);
                await stream.WriteAsync(new byte[] {1, (byte)user.Length}.Concat(user).Concat(new byte[] {(byte)pass.Length}).Concat(pass).ToArray(), ct);
                if ((await Exact(stream, 2, ct))[1] != 0) throw new IOException("SOCKS5 sai tài khoản.");
            }
            else if (greeting[1] != 0) throw new IOException("SOCKS5 yêu cầu cách xác thực chưa hỗ trợ.");
            var domain = Encoding.ASCII.GetBytes(new System.Globalization.IdnMapping().GetAscii(host));
            if (domain.Length > 255) throw new IOException("Tên miền quá dài.");
            await stream.WriteAsync(new byte[] {5,1,0,3,(byte)domain.Length}.Concat(domain).Concat(new byte[] {(byte)(port >> 8),(byte)port}).ToArray(), ct);
            var reply = await Exact(stream, 4, ct);
            if (reply[0] != 5 || reply[1] != 0) throw new IOException("SOCKS5 không kết nối được đích.");
            int addressLength = reply[3] switch {1 => 4, 4 => 16, 3 => (await Exact(stream, 1, ct))[0], _ => throw new IOException("SOCKS5 phản hồi sai.")};
            await Exact(stream, addressLength + 2, ct);
        }
        else
        {
            string auth = proxy.User == "" ? "" : "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(proxy.User + ":" + proxy.Password)) + "\r\n";
            string authority = (host.Contains(':') ? "[" + host + "]" : host) + ":" + port;
            await stream.WriteAsync(Encoding.ASCII.GetBytes("CONNECT " + authority + " HTTP/1.1\r\nHost: " + authority + "\r\n" + auth + "\r\n"), ct);
            var response = await Header(stream, ct);
            var parts = response.Split(' ', 3);
            if (parts.Length < 2 || parts[1] != "200") throw new IOException("Proxy từ chối CONNECT hoặc xác thực.");
        }
        return stream;
    }
    private async Task Handle(TcpClient client)
    {
        using (client)
        using (var upstream = new TcpClient())
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var downstream = client.GetStream();
            try
            {
                string header = await Header(downstream, timeout.Token);
                var lines = header.Split("\r\n");
                var request = lines[0].Split(' ', 3);
                if (request.Length != 3) return;
                bool connect = request[0] == "CONNECT";
                Uri uri = connect ? new Uri("https://" + request[1]) : new Uri(request[1]);
                if (uri.Scheme is not ("http" or "https")) return;
                using var remote = await Tunnel(upstream, uri.IdnHost.Trim('[', ']'), uri.Port, timeout.Token);
                if (connect) await downstream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"), timeout.Token);
                else
                {
                    string forwarded = request[0] + " " + uri.PathAndQuery + " " + request[2] + "\r\n" +
                        string.Join("\r\n", lines.Skip(1).Where(l => !l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)));
                    await remote.WriteAsync(Encoding.ASCII.GetBytes(forwarded), timeout.Token);
                }
                timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                var a = downstream.CopyToAsync(remote, timeout.Token); var b = remote.CopyToAsync(downstream, timeout.Token);
                await Task.WhenAny(a, b); timeout.Cancel();
                try { await Task.WhenAll(a, b); } catch (Exception) { }
            }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                try { await downstream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")); } catch { }
            }
            catch (Exception) { }
        }
    }
    public void Dispose() { stop.Cancel(); listener.Stop(); }
    public static async Task<string> Check(ProxyConfig config)
    {
        using var bridge = new ProxyBridge(config);
        using var handler = new HttpClientHandler { Proxy = new WebProxy("http://127.0.0.1:" + bridge.Port), UseProxy = true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        string ip = (await http.GetStringAsync("https://api.ipify.org")).Trim();
        if (!IPAddress.TryParse(ip, out _)) throw new IOException("Không nhận được IP hợp lệ.");
        return ip + " • " + watch.ElapsedMilliseconds + " ms • " + DateTime.Now.ToString("HH:mm dd/MM");
    }
}
