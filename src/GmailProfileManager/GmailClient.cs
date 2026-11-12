using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GmailProfileManager;

public sealed record MailItem(string Id, string From, string Subject, string Date, string Snippet)
{
    public override string ToString() => Subject;
}
public sealed class GmailClient : IDisposable
{
    private readonly AppState state;
    private readonly Action save;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };
    public GmailClient(AppState state, Action save) { this.state = state; this.save = save; }
    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
    private async Task<JsonElement> Token(Dictionary<string,string> fields, CancellationToken ct)
    {
        using var result = await http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(fields), ct);
        string text = await result.Content.ReadAsStringAsync(ct);
        if (!result.IsSuccessStatusCode) throw new IOException("Google từ chối cấp token (" + (int)result.StatusCode + "). Kiểm tra OAuth hoặc kết nối lại tài khoản.");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.Clone();
    }
    private static void Update(MailAccount account, JsonElement token)
    {
        account.AccessToken = token.GetProperty("access_token").GetString()!;
        account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.GetProperty("expires_in").GetInt32() - 60);
        if (token.TryGetProperty("refresh_token", out var refresh)) account.RefreshToken = refresh.GetString()!;
    }
    public async Task<MailAccount> Connect(CancellationToken ct)
    {
        if (state.ClientId == "") throw new ArgumentException("Hãy nhập file OAuth Desktop app trong Cài đặt trước.");
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start(); int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        string redirect = "http://127.0.0.1:" + port + "/";
        using var listener = new HttpListener(); listener.Prefixes.Add(redirect); listener.Start();
        string verifier = B64(RandomNumberGenerator.GetBytes(48)), nonce = B64(RandomNumberGenerator.GetBytes(32));
        string challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var fields = new Dictionary<string,string> { ["client_id"] = state.ClientId, ["redirect_uri"] = redirect, ["response_type"] = "code",
            ["scope"] = "https://www.googleapis.com/auth/gmail.readonly", ["state"] = nonce, ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256", ["access_type"] = "offline", ["prompt"] = "consent select_account" };
        string url = "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join("&", fields.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        HttpListenerContext context;
        while (true)
        {
            context = await listener.GetContextAsync().WaitAsync(ct);
            if (context.Request.QueryString["state"] == nonce) break;
            context.Response.StatusCode = 400; context.Response.Close();
        }
        string? code = context.Request.QueryString["code"];
        byte[] reply = Encoding.UTF8.GetBytes("<!doctype html><meta charset='utf-8'><title>Gmail Profile Manager</title><p>Đã nhận phản hồi. Bạn có thể đóng tab này và trở lại ứng dụng.</p>");
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.OutputStream.WriteAsync(reply, ct); context.Response.Close();
        if (code == null) throw new IOException("Bạn đã hủy hoặc Google chưa cấp quyền.");
        var tokenFields = new Dictionary<string,string> { ["client_id"] = state.ClientId, ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code" };
        if (state.ClientSecret != "") tokenFields["client_secret"] = state.ClientSecret;
        var account = new MailAccount(); Update(account, await Token(tokenFields, ct));
        var profile = await Api(account, "profile", ct);
        account.Email = profile.GetProperty("emailAddress").GetString()!;
        var old = state.Accounts.Find(a => a.Email.Equals(account.Email, StringComparison.OrdinalIgnoreCase));
        if (account.RefreshToken == "" && old != null) account.RefreshToken = old.RefreshToken;
        if (old != null) state.Accounts.Remove(old);
        state.Accounts.Add(account); save(); return account;
    }
    private async Task<JsonElement> Api(MailAccount account, string path, CancellationToken ct)
    {
        if (account.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            if (account.RefreshToken == "") throw new IOException("Phiên đã hết hạn. Hãy kết nối lại Gmail.");
            var fields = new Dictionary<string,string> { ["client_id"] = state.ClientId, ["refresh_token"] = account.RefreshToken, ["grant_type"] = "refresh_token" };
            if (state.ClientSecret != "") fields["client_secret"] = state.ClientSecret;
            Update(account, await Token(fields, ct)); save();
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://gmail.googleapis.com/gmail/v1/users/me/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new IOException("Gmail API trả về " + (int)response.StatusCode + ". Kiểm tra Gmail API, quyền OAuth và kết nối mạng.");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return json.RootElement.Clone();
    }
    public async Task<(List<MailItem> Items, string Next)> List(MailAccount account, string query, string page, CancellationToken ct)
    {
        var result = await Api(account, "messages?maxResults=25&q=" + Uri.EscapeDataString(query) + (page == "" ? "" : "&pageToken=" + Uri.EscapeDataString(page)), ct);
        var items = new List<MailItem>();
        if (result.TryGetProperty("messages", out var messages))
            foreach (var message in messages.EnumerateArray())
            {
                var detail = await Api(account, "messages/" + message.GetProperty("id").GetString() + "?format=metadata&metadataHeaders=From&metadataHeaders=Subject&metadataHeaders=Date", ct);
                var headers = detail.GetProperty("payload").GetProperty("headers");
                string H(string name) => headers.EnumerateArray().Where(h => h.GetProperty("name").GetString()!.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.GetProperty("value").GetString() ?? "").FirstOrDefault() ?? "";
                items.Add(new MailItem(detail.GetProperty("id").GetString()!, H("From"), H("Subject"), H("Date"), WebUtility.HtmlDecode(detail.GetProperty("snippet").GetString() ?? "")));
            }
        return (items, result.TryGetProperty("nextPageToken", out var next) ? next.GetString()! : "");
    }
    internal static string DecodeBody(string data)
    {
        string b = data.Replace('-','+').Replace('_','/'); b = b.PadRight((b.Length + 3) / 4 * 4, '=');
        return Encoding.UTF8.GetString(Convert.FromBase64String(b));
    }
    internal static void Bodies(JsonElement part, List<string> plain, List<string> html)
    {
        string mime = part.TryGetProperty("mimeType", out var m) ? m.GetString() ?? "" : "";
        bool attachment = part.TryGetProperty("filename", out var fn) && !string.IsNullOrEmpty(fn.GetString());
        if (!attachment && part.TryGetProperty("body", out var body) && body.TryGetProperty("data", out var data))
        {
            if (mime == "text/plain") plain.Add(DecodeBody(data.GetString()!));
            if (mime == "text/html") html.Add(DecodeBody(data.GetString()!));
        }
        if (part.TryGetProperty("parts", out var parts)) foreach (var sub in parts.EnumerateArray()) Bodies(sub, plain, html);
    }
    public async Task<string> Read(MailAccount account, string id, CancellationToken ct)
    {
        var detail = await Api(account, "messages/" + Uri.EscapeDataString(id) + "?format=full", ct);
        var plain = new List<string>(); var html = new List<string>(); Bodies(detail.GetProperty("payload"), plain, html);
        if (plain.Count > 0) return string.Join("\r\n", plain);
        if (html.Count > 0)
        {
            // Render as plain text only: no scripts, remote images, tracking pixels or links are loaded.
            string text = string.Join("\n", html);
            text = Regex.Replace(text, @"<(script|style)\b[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"<(br\s*/?|/p|/div|/tr)>", "\n", RegexOptions.IgnoreCase);
            return WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", ""));
        }
        return detail.GetProperty("snippet").GetString() ?? "(Thư không có nội dung văn bản.)";
    }
    public void Dispose() => http.Dispose();
}
