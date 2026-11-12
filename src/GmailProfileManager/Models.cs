using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GmailProfileManager;

public sealed class BrowserProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Group { get; set; } = "Mặc định";
    public string Browser { get; set; } = "Chrome";
    public string Url { get; set; } = "https://mail.google.com/";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Username { get; set; } = "";
    public string Notes { get; set; } = "";
    public string? ProxyId { get; set; }
    public string Language { get; set; } = "en-US";
    public int Width { get; set; } = 1100;
    public int Height { get; set; } = 800;
}

public sealed class ProxyConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "http";
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string LastCheck { get; set; } = "Chưa kiểm tra";
    public override string ToString() => Name + " (" + Kind + "://" + Host + ":" + Port + ")";
    public void Validate()
    {
        if (Kind is not ("http" or "https" or "socks5") || string.IsNullOrWhiteSpace(Host) ||
            Uri.CheckHostName(Host) == UriHostNameType.Unknown || Port < 1 || Port > 65535)
            throw new ArgumentException("Proxy không hợp lệ. Hỗ trợ HTTP, HTTPS, SOCKS5 và port 1–65535.");
        if (Encoding.UTF8.GetByteCount(User) > 255 || Encoding.UTF8.GetByteCount(Password) > 255)
            throw new ArgumentException("Thông tin xác thực proxy quá dài.");
        if (User.Contains(':') || User.Contains('\r') || User.Contains('\n') || Password.Contains('\r') || Password.Contains('\n'))
            throw new ArgumentException("Thông tin xác thực proxy chứa ký tự không hỗ trợ.");
    }
    public static ProxyConfig Parse(string line, string defaultKind = "http")
    {
        line = line.Trim();
        if (!line.Contains("://")) line = defaultKind + "://" + line;
        var schemeEnd = line.IndexOf("://", StringComparison.Ordinal);
        var scheme = line[..schemeEnd].ToLowerInvariant();
        var rest = line[(schemeEnd + 3)..];
        if (!rest.Contains('@') && !rest.StartsWith('['))
        {
            var parts = rest.Split(':', 4);
            if (parts.Length == 4)
                rest = Uri.EscapeDataString(parts[2]) + ":" + Uri.EscapeDataString(parts[3]) + "@" + parts[0] + ":" + parts[1];
        }
        if (!Uri.TryCreate(scheme + "://" + rest, UriKind.Absolute, out var uri) ||
            uri.AbsolutePath != "/" || uri.Query != "" || uri.Fragment != "")
            throw new ArgumentException("Sai định dạng proxy.");
        var auth = uri.UserInfo.Split(':', 2);
        var p = new ProxyConfig { Kind = scheme, Host = uri.IdnHost.Trim('[', ']'), Port = uri.Port,
            User = Uri.UnescapeDataString(auth[0]), Password = auth.Length == 2 ? Uri.UnescapeDataString(auth[1]) : "" };
        // Require an explicit port, including for HTTP/HTTPS.
        var authority = rest[(rest.LastIndexOf('@') + 1)..];
        if (!authority.Contains(':')) throw new ArgumentException("Thiếu port proxy.");
        p.Name = p.Host + ":" + p.Port;
        p.Validate();
        return p;
    }
}

public sealed class MailAccount
{
    public string Email { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public override string ToString() => Email;
}
public sealed class AppState
{
    public List<BrowserProfile> Profiles { get; set; } = [];
    public List<ProxyConfig> Proxies { get; set; } = [];
    public List<MailAccount> Accounts { get; set; } = [];
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public int MaxWindows { get; set; } = 5;
}
public sealed class Store
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GmailProfileManager");
    public string FilePath { get; }
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public Store(string? path = null) => FilePath = path ?? Path.Combine(Root, "state.dat");
    public AppState Load() => File.Exists(FilePath) ? Decode(File.ReadAllBytes(FilePath)) : new();
    public static byte[] Encode(AppState state) => ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(state, Json), null, DataProtectionScope.CurrentUser);
    public static AppState Decode(byte[] data) => JsonSerializer.Deserialize<AppState>(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser), Json) ?? throw new InvalidDataException("Dữ liệu trống.");
    public void Save(AppState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, Encode(state));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak");
            else File.Move(tmp, FilePath);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

public static class Csv
{
    private static string Cell(string text)
    {
        // Prevent spreadsheet formula execution on exported text.
        if (text.TrimStart().StartsWithAny('=', '+', '-', '@', '\t', '\r')) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
    private static bool StartsWithAny(this string text, params char[] chars) => text.Length > 0 && chars.Contains(text[0]);
    public static string Export(IEnumerable<BrowserProfile> profiles)
    {
        var rows = new List<string> { "Name,Group,Browser,Url,FirstName,LastName,Username,Notes" };
        rows.AddRange(profiles.Select(p => string.Join(",", new[] { p.Name, p.Group, p.Browser, p.Url, p.FirstName, p.LastName, p.Username, p.Notes }.Select(Cell))));
        return string.Join("\r\n", rows);
    }
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var cell = new StringBuilder(); bool quoted = false;
        text = text.TrimStart('\uFEFF');
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                if (quoted && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (!quoted && (c == ',' || c == '\r' || c == '\n'))
            {
                row.Add(cell.ToString()); cell.Clear();
                if (c != ',') { rows.Add(row.ToArray()); row.Clear(); if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; }
            }
            else cell.Append(c);
        }
        if (quoted) throw new InvalidDataException("CSV có dấu ngoặc kép chưa đóng.");
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }
    public static List<BrowserProfile> Import(string text)
    {
        var rows = Parse(text);
        if (rows.Count == 0) return [];
        var header = rows[0];
        string Get(string[] row, string key) { int i = Array.FindIndex(header, h => h.Equals(key, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i < row.Length ? row[i] : ""; }
        if (!header.Contains("Name", StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("CSV phải có cột Name. Hãy xuất file mẫu trước.");
        var result = new List<BrowserProfile>();
        foreach (var row in rows.Skip(1).Where(r => r.Any(c => c.Length > 0)))
        {
            var name = Get(row, "Name").Trim();
            if (name.Length == 0) throw new InvalidDataException("CSV có dòng thiếu Name.");
            var browser = Get(row, "Browser"); if (browser == "") browser = "Chrome";
            if (browser is not ("Chrome" or "Edge")) throw new InvalidDataException("Browser phải là Chrome hoặc Edge.");
            string url = Get(row, "Url"); if (url == "") url = "https://mail.google.com/";
            BrowserSession.ValidateUrl(url);
            result.Add(new BrowserProfile { Name = name, Group = Get(row, "Group"), Browser = browser, Url = url,
                FirstName = Get(row, "FirstName"), LastName = Get(row, "LastName"), Username = Get(row, "Username"), Notes = Get(row, "Notes") });
        }
        return result;
    }
}
