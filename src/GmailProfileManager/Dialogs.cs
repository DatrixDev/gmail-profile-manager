namespace GmailProfileManager;

public sealed class Editor : Form
{
    private readonly TableLayoutPanel table = new() { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new Padding(16) };
    public Editor(string title)
    {
        Text = title; Font = new Font("Segoe UI", 10); StartPosition = FormStartPosition.CenterParent;
        Size = new Size(620, 700); MinimumSize = new Size(520, 450);
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = new Button { Text = "Lưu", DialogResult = DialogResult.OK, Width = 100, Height = 34 };
        var cancel = new Button { Text = "Hủy", DialogResult = DialogResult.Cancel, Width = 100, Height = 34 };
        footer.Controls.AddRange([ok, cancel]); Controls.Add(table); Controls.Add(footer);
        AcceptButton = ok; CancelButton = cancel;
    }
    public T Field<T>(string title, T control) where T : Control
    {
        int row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(3, 9, 3, 9) }, 0, row);
        control.Dock = DockStyle.Top; control.Margin = new Padding(3, 6, 3, 6); table.Controls.Add(control, 1, row); return control;
    }
    public TextBox TextField(string title, string value, bool secret = false) =>
        Field(title, new TextBox { Text = value, UseSystemPasswordChar = secret });
    public ComboBox Choice(string title, string value, string[] options)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; c.Items.AddRange(options); c.SelectedItem = value;
        if (c.SelectedIndex < 0 && c.Items.Count > 0) c.SelectedIndex = 0;
        return Field(title, c);
    }
    public NumericUpDown Number(string title, int value, int min, int max) => Field(title, new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Clamp(value,min,max) });
    public static void TextView(IWin32Window owner, string title, string text)
    {
        using var form = new Form { Text = title, Width = 850, Height = 650, StartPosition = FormStartPosition.CenterParent, Font = new Font("Segoe UI", 10) };
        form.Controls.Add(new TextBox { Text = text.Replace("\r\n","\n").Replace("\n",Environment.NewLine), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill });
        form.ShowDialog(owner);
    }
    public static BrowserProfile? Profile(IWin32Window owner, BrowserProfile? original, List<ProxyConfig> proxies)
    {
        var p = original ?? new BrowserProfile();
        using var e = new Editor(original == null ? "Tạo profile" : "Cập nhật profile");
        var name = e.TextField("Tên profile", p.Name);
        var group = e.TextField("Nhóm", p.Group);
        var browser = e.Choice("Trình duyệt", p.Browser, ["Chrome","Edge"]);
        var url = e.TextField("URL khởi động", p.Url);
        var proxy = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        proxy.Items.Add("Không dùng proxy"); foreach (var item in proxies) proxy.Items.Add(item);
        proxy.SelectedIndex = Math.Max(0, proxies.FindIndex(x => x.Id == p.ProxyId) + 1);
        e.Field("Proxy cố định", proxy);
        var first = e.TextField("First Name", p.FirstName);
        var last = e.TextField("Last Name", p.LastName);
        var user = e.TextField("Username", p.Username);
        var lang = e.TextField("Ngôn ngữ", p.Language);
        var width = e.Number("Chiều rộng cửa sổ", p.Width, 640, 3840);
        var height = e.Number("Chiều cao cửa sổ", p.Height, 480, 2160);
        var notes = e.TextField("Ghi chú", p.Notes); notes.Multiline = true; notes.Height = 65;
        while (e.ShowDialog(owner) == DialogResult.OK)
        {
            try
            {
                if (name.Text.Trim() == "") throw new ArgumentException("Hãy nhập tên profile.");
                BrowserSession.ValidateUrl(url.Text.Trim());
                if (!System.Text.RegularExpressions.Regex.IsMatch(lang.Text.Trim(), "^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$"))
                    throw new ArgumentException("Ngôn ngữ chưa đúng, ví dụ en-US hoặc vi-VN.");
                return new BrowserProfile { Id = p.Id, Name = name.Text.Trim(), Group = group.Text.Trim(), Browser = browser.Text,
                    Url = url.Text.Trim(), ProxyId = (proxy.SelectedItem as ProxyConfig)?.Id, FirstName = first.Text,
                    LastName = last.Text, Username = user.Text, Notes = notes.Text, Language = lang.Text.Trim(), Width = (int)width.Value, Height = (int)height.Value };
            }
            catch (Exception ex) { MessageBox.Show(e, ex.Message, "Kiểm tra thông tin"); }
        }
        return null;
    }
    public static ProxyConfig? Proxy(IWin32Window owner, ProxyConfig? original)
    {
        var p = original ?? new ProxyConfig();
        using var e = new Editor("Cấu hình proxy");
        var quick = e.TextField("Dán proxy", "");
        var name = e.TextField("Tên proxy", p.Name);
        var kind = e.Choice("Loại", p.Kind, ["http","https","socks5"]);
        var host = e.TextField("Host", p.Host);
        var port = e.Number("Port", p.Port == 0 ? 8080 : p.Port, 1, 65535);
        var user = e.TextField("Username", p.User);
        var pass = e.TextField("Password", p.Password, true);
        var parse = e.Field("", new Button { Text = "Phân tích dòng đã dán", Height = 34 });
        parse.Click += (_, _) =>
        {
            try { var parsed = ProxyConfig.Parse(quick.Text, kind.Text); name.Text = parsed.Name; kind.SelectedItem = parsed.Kind; host.Text = parsed.Host; port.Value = parsed.Port; user.Text = parsed.User; pass.Text = parsed.Password; quick.Clear(); }
            catch (Exception ex) { MessageBox.Show(e, ex.Message); }
        };
        e.Field("Định dạng", new Label { AutoSize = true, Text = "host:port\nuser:pass@host:port\nhost:port:user:pass\nCó thể thêm http://, https://, socks5://." });
        while (e.ShowDialog(owner) == DialogResult.OK)
        {
            try
            {
                var result = new ProxyConfig { Id = p.Id, Name = name.Text.Trim(), Kind = kind.Text, Host = host.Text.Trim(), Port = (int)port.Value, User = user.Text, Password = pass.Text };
                result.Validate(); if (result.Name == "") result.Name = result.Host + ":" + result.Port; return result;
            }
            catch (Exception ex) { MessageBox.Show(e, ex.Message); }
        }
        return null;
    }
}
