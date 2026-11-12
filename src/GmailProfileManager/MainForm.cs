using System.Text;
using System.Text.Json;

namespace GmailProfileManager;

public sealed class MainForm : Form
{
    private readonly Store store;
    private readonly AppState state;
    private readonly GmailClient gmail;
    private readonly Dictionary<string, BrowserSession> sessions = [];
    private readonly DataGridView profiles = Grid(), proxies = Grid(), messages = Grid();
    private readonly TextBox profileSearch = new() { Width = 230, PlaceholderText = "Tìm tên, nhóm, username…" };
    private readonly TextBox log = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Bottom, Height = 90, ScrollBars = ScrollBars.Vertical };
    private readonly Label summary = new() { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(12, 4, 0, 0) };
    private readonly ComboBox accounts = new() { Width = 270, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox mailSearch = new() { Width = 260, Text = "in:inbox", PlaceholderText = "Tìm thư: from:, subject:, is:unread…" };
    private readonly RichTextBox body = new() { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, BackColor = Color.White, BorderStyle = BorderStyle.None };
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 2000 };
    private bool mailBusy;
    private string nextPage = "", shownQuery = "";
    private MailAccount? shownAccount;
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill, Padding = new Point(18, 10) };
    public MainForm(Store store, AppState state)
    {
        this.store = store; this.state = state; gmail = new GmailClient(state, Save);
        Text = "Gmail Profile Manager • 0.1"; Width = 1300; Height = 880; MinimumSize = new Size(1040,700);
        Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(245,247,251); StartPosition = FormStartPosition.CenterScreen;
        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Color.FromArgb(24,39,64) };
        header.Controls.Add(new Label { Text = "GMAIL PROFILE MANAGER", ForeColor = Color.White, Font = new Font("Segoe UI",19,FontStyle.Bold), AutoSize = true, Location = new Point(20,12) });
        header.Controls.Add(new Label { Text = "Profile riêng • Proxy cố định • Đọc thư OAuth • Điền biểu mẫu theo yêu cầu", ForeColor = Color.FromArgb(185,204,228), AutoSize = true, Location = new Point(23,48) });
        Controls.Add(tabs); Controls.Add(summary); Controls.Add(log); Controls.Add(header);
        BuildProfiles(); BuildProxies(); BuildMail(); BuildSettings();
        profileSearch.TextChanged += (_,_) => RefreshProfiles();
        refresh.Tick += (_,_) => RefreshProfiles(); refresh.Start();
        FormClosing += HandleClosing;
        RefreshProfiles(); RefreshProxies(); RefreshAccounts();
        Log("Sẵn sàng. Tạo profile hoặc nhập CSV để bắt đầu.");
    }
    private static DataGridView Grid() => new() { Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor = Color.White, BorderStyle = BorderStyle.None, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        ReadOnly = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true, RowHeadersVisible = false,
        EnableHeadersVisualStyles = false, ColumnHeadersHeight = 40, RowTemplate = { Height = 34 },
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(232,238,248), ForeColor = Color.FromArgb(25,45,75), Font = new Font("Segoe UI",10,FontStyle.Bold) },
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(248,250,253) } };
    private TabPage Page(string title) { var p = new TabPage(title) { Padding = new Padding(12) }; tabs.TabPages.Add(p); return p; }
    private static FlowLayoutPanel Bar(int height = 96) => new() { Dock = DockStyle.Top, Height = height, AutoScroll = true, Padding = new Padding(0,4,0,6), WrapContents = true };
    private Button Button(FlowLayoutPanel bar, string text, Func<Task> action)
    {
        var b = new Button { Text = text, AutoSize = true, Height = 36, Padding = new Padding(8,3,8,3), FlatStyle = FlatStyle.Flat,
            BackColor = Color.White, Margin = new Padding(3,3,6,6) };
        b.FlatAppearance.BorderColor = Color.FromArgb(208,216,230);
        b.Click += async (_,_) =>
        {
            b.Enabled = false;
            try { await action(); }
            catch (Exception ex) { Log("Thao tác chưa hoàn tất: " + ex.Message); MessageBox.Show(this, ex.Message, "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            finally { if (!b.IsDisposed) b.Enabled = true; }
        };
        bar.Controls.Add(b); return b;
    }
    private Button Button(FlowLayoutPanel bar, string text, Action action) => Button(bar,text,() => { action(); return Task.CompletedTask; });
    private void Save() => store.Save(state);
    private void Log(string message) { log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine); if (log.TextLength > 20000) log.Text = log.Text[^12000..]; }
    private static List<T> Selected<T>(DataGridView grid) => grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<T>().ToList();
    private static T One<T>(DataGridView grid) { var rows = Selected<T>(grid); return rows.Count == 1 ? rows[0] : throw new ArgumentException("Hãy chọn đúng một dòng."); }
    private bool Confirm(string text) => MessageBox.Show(this,text,"Xác nhận",MessageBoxButtons.YesNo,MessageBoxIcon.Question) == DialogResult.Yes;
    private void BuildProfiles()
    {
        var p = Page("Quản lý Profile"); var bar = Bar(); p.Controls.Add(profiles); p.Controls.Add(bar);
        profiles.Columns.Add("Name","Tên profile"); profiles.Columns.Add("Group","Nhóm"); profiles.Columns.Add("Browser","Trình duyệt");
        profiles.Columns.Add("Proxy","Proxy"); profiles.Columns.Add("Username","Username"); profiles.Columns.Add("Status","Trạng thái");
        Button(bar,"＋ Tạo profile",() => EditProfile(null));
        Button(bar,"Sửa",() => EditProfile(One<BrowserProfile>(profiles)));
        Button(bar,"Mở đã chọn",OpenSelected);
        Button(bar,"Đóng đã chọn",CloseSelected);
        Button(bar,"Điền biểu mẫu",Fill);
        Button(bar,"Thông tin môi trường",EnvironmentInfo);
        Button(bar,"Nhập CSV",ImportCsv);
        Button(bar,"Xuất CSV",ExportCsv);
        Button(bar,"Nhân bản cấu hình",CloneProfile);
        Button(bar,"Xóa",DeleteProfiles);
        bar.Controls.Add(profileSearch);
        profiles.CellDoubleClick += (_,e) => { if (e.RowIndex >= 0) EditProfile(profiles.Rows[e.RowIndex].Tag as BrowserProfile); };
    }
    private void RefreshProfiles()
    {
        var selected = Selected<BrowserProfile>(profiles).Select(p => p.Id).ToHashSet();
        foreach (var id in sessions.Where(s => !s.Value.Running).Select(s => s.Key).ToList()) { sessions[id].Dispose(); sessions.Remove(id); }
        profiles.Rows.Clear();
        string search = profileSearch.Text.Trim();
        foreach (var p in state.Profiles.Where(p => (p.Name + " " + p.Group + " " + p.Username).Contains(search,StringComparison.OrdinalIgnoreCase)))
        {
            int index = profiles.Rows.Add(p.Name,p.Group,p.Browser,p.ProxyId == null ? "Không dùng" : state.Proxies.Find(x => x.Id == p.ProxyId)?.Name ?? "Thiếu cấu hình",p.Username,sessions.ContainsKey(p.Id) ? "Đang mở" : "Đã đóng");
            profiles.Rows[index].Tag = p; profiles.Rows[index].Selected = selected.Contains(p.Id);
        }
        summary.Text = state.Profiles.Count + " profile  •  " + sessions.Count + " đang mở / tối đa " + state.MaxWindows + "  •  " + state.Proxies.Count + " proxy  •  " + state.Accounts.Count + " Gmail";
    }
    private void EditProfile(BrowserProfile? original)
    {
        if (original != null && sessions.ContainsKey(original.Id)) { MessageBox.Show(this,"Đóng profile trước khi sửa."); return; }
        var result = Editor.Profile(this, original, state.Proxies); if (result == null) return;
        if (original != null) state.Profiles.Remove(original); state.Profiles.Add(result); Save(); RefreshProfiles();
    }
    private void CloneProfile()
    {
        var p = One<BrowserProfile>(profiles);
        var clone = JsonSerializer.Deserialize<BrowserProfile>(JsonSerializer.Serialize(p))!; clone.Id = Guid.NewGuid().ToString("N"); clone.Name += " (bản sao)";
        var edited = Editor.Profile(this,clone,state.Proxies); if (edited == null) return;
        state.Profiles.Add(edited); Save(); RefreshProfiles();
    }
    private void DeleteProfiles()
    {
        var chosen = Selected<BrowserProfile>(profiles); if (chosen.Count == 0) return;
        if (chosen.Any(p => sessions.ContainsKey(p.Id))) throw new ArgumentException("Đóng các profile đã chọn trước khi xóa.");
        if (!Confirm("Xóa " + chosen.Count + " dòng quản lý? Thư mục trình duyệt và tài khoản Google vẫn được giữ.")) return;
        foreach (var p in chosen) state.Profiles.Remove(p); Save(); RefreshProfiles();
    }
    private async Task OpenSelected()
    {
        var chosen = Selected<BrowserProfile>(profiles); if (chosen.Count == 0) throw new ArgumentException("Chọn profile cần mở.");
        foreach (var p in chosen)
        {
            if (sessions.ContainsKey(p.Id)) continue;
            if (sessions.Count >= state.MaxWindows) { Log("Đã đạt giới hạn cửa sổ. Có thể đổi trong Cài đặt."); break; }
            if (p.ProxyId != null && state.Proxies.All(x => x.Id != p.ProxyId)) throw new ArgumentException("Profile có proxy bị thiếu. Hãy cập nhật profile.");
            var session = new BrowserSession(p,state.Proxies.Find(x => x.Id == p.ProxyId)); sessions.Add(p.Id,session);
            try { await session.Ready(); Log("Đã mở profile: " + p.Name); }
            catch { sessions.Remove(p.Id); await session.Close(); throw; }
        }
        RefreshProfiles();
    }
    private async Task CloseSelected()
    {
        foreach (var p in Selected<BrowserProfile>(profiles))
            if (sessions.Remove(p.Id,out var session)) await session.Close();
        RefreshProfiles();
    }
    private async Task<(BrowserProfile Profile, string Url, string Socket)> PickTab()
    {
        var p = One<BrowserProfile>(profiles);
        if (!sessions.TryGetValue(p.Id,out var session)) throw new ArgumentException("Mở profile trước.");
        var available = await session.Tabs();
        using var e = new Editor("Chọn tab cần thao tác") { Height = 310 };
        var choice = e.Choice("Tab", "", available.Select(t => t.Title + " — " + t.Url).ToArray());
        e.Field("Lưu ý",new Label { Text = "Chọn đúng tab. Điền dữ liệu vào trang web có thể gửi dữ liệu cho trang đó.", AutoSize = true });
        if (e.ShowDialog(this) != DialogResult.OK || choice.SelectedIndex < 0) throw new OperationCanceledException("Đã hủy chọn tab.");
        var tab = available[choice.SelectedIndex]; return (p,tab.Url,tab.Socket);
    }
    private async Task Fill()
    {
        var tab = await PickTab(); BrowserSession.ValidateUrl(tab.Url);
        using var e = new Editor("Điền ba trường • kiểm tra URL và CSS selector");
        e.TextField("Trang nhận dữ liệu",tab.Url).ReadOnly = true;
        var fs = e.TextField("Selector First Name","input[name='firstName']");
        var first = e.TextField("First Name",tab.Profile.FirstName);
        var ls = e.TextField("Selector Last Name","input[name='lastName']");
        var last = e.TextField("Last Name",tab.Profile.LastName);
        var us = e.TextField("Selector Username","input[name='username']");
        var username = e.TextField("Username",tab.Profile.Username);
        e.Field("", new Label { AutoSize = true, Text = "Lưu = điền vào tab đã chọn.\nBạn tự bấm nút, xử lý xác minh và gửi biểu mẫu.\nMỗi selector phải trỏ đến đúng một ô nhập văn bản." });
        if (e.ShowDialog(this) != DialogResult.OK) return;
        var fields = new Dictionary<string,string>();
        foreach (var pair in new[] {(fs.Text,first.Text),(ls.Text,last.Text),(us.Text,username.Text)})
        {
            if (pair.Item1.Trim() == "") throw new ArgumentException("Selector không được để trống.");
            if (!fields.TryAdd(pair.Item1.Trim(),pair.Item2)) throw new ArgumentException("Ba selector phải khác nhau.");
        }
        var result = await BrowserSession.Evaluate(tab.Socket,BrowserSession.FillScript(tab.Url,fields));
        int count = result.GetProperty("done").GetArrayLength();
        string missing = string.Join(", ", result.GetProperty("missing").EnumerateArray().Select(x => x.GetString()));
        Log("Đã điền " + count + "/3 trường. Trình duyệt đang chờ bạn thao tác.");
        MessageBox.Show(this,"Đã điền " + count + "/3 trường." + (missing == "" ? "" : "\nKhông điền được: " + missing) + "\nBạn có thể tiếp tục thao tác trong trình duyệt.");
    }
    private async Task EnvironmentInfo()
    {
        var tab = await PickTab();
        var result = await BrowserSession.Evaluate(tab.Socket,BrowserSession.EnvironmentScript);
        Editor.TextView(this,"Thông tin thực tế của tab",result.GetString() ?? "");
    }
    private void ImportCsv()
    {
        using var dialog = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var imported = Csv.Import(File.ReadAllText(dialog.FileName,Encoding.UTF8));
        var names = state.Profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (imported.Any(p => !names.Add(p.Name))) throw new ArgumentException("Có tên profile trùng. Chưa nhập dòng nào; hãy đổi tên rồi thử lại.");
        state.Profiles.AddRange(imported); Save(); RefreshProfiles(); Log("Đã nhập " + imported.Count + " profile.");
    }
    private void ExportCsv()
    {
        using var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "profiles.csv" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var selected = Selected<BrowserProfile>(profiles);
        File.WriteAllText(dialog.FileName,Csv.Export(selected.Count > 0 ? selected : state.Profiles),new UTF8Encoding(true));
        Log("Đã xuất CSV. File chỉ có thông tin cấu hình, không có thông tin xác thực.");
    }
    private void BuildProxies()
    {
        var p = Page("Quản lý Proxy"); var bar = Bar(54); p.Controls.Add(proxies); p.Controls.Add(bar);
        foreach (var name in new[] {"Tên proxy","Loại","Host","Port","Username","Lần kiểm tra gần nhất"}) proxies.Columns.Add(name,name);
        Button(bar,"＋ Thêm proxy",() => EditProxy(null));
        Button(bar,"Sửa",() => EditProxy(One<ProxyConfig>(proxies)));
        Button(bar,"Nhập nhiều proxy",BulkProxies);
        Button(bar,"Kiểm tra đã chọn",CheckProxies);
        Button(bar,"Xóa",DeleteProxies);
    }
    private void RefreshProxies()
    {
        proxies.Rows.Clear();
        foreach (var p in state.Proxies)
        {
            int i = proxies.Rows.Add(p.Name,p.Kind,p.Host,p.Port,p.User == "" ? "" : "••••",p.LastCheck);
            proxies.Rows[i].Tag = p; proxies.Rows[i].Selected = false;
        }
    }
    private void EditProxy(ProxyConfig? original)
    {
        if (original != null && state.Profiles.Any(p => p.ProxyId == original.Id && sessions.ContainsKey(p.Id)))
            throw new ArgumentException("Đóng profile đang dùng proxy trước khi sửa.");
        var p = Editor.Proxy(this,original); if (p == null) return;
        if (original != null) state.Proxies.Remove(original); state.Proxies.Add(p); Save(); RefreshProxies(); RefreshProfiles();
    }
    private void BulkProxies()
    {
        using var e = new Editor("Nhập proxy • mỗi dòng một proxy");
        var text = e.TextField("Danh sách",""); text.Multiline = true; text.Height = 350; text.ScrollBars = ScrollBars.Vertical;
        if (e.ShowDialog(this) != DialogResult.OK) return;
        var good = new List<ProxyConfig>(); var errors = new List<string>(); int n = 0;
        foreach (var line in text.Lines) { n++; if (string.IsNullOrWhiteSpace(line)) continue; try { good.Add(ProxyConfig.Parse(line)); } catch { errors.Add("Dòng " + n + ": sai định dạng."); } }
        // Validate entire batch before changing state; no silent dropped rows.
        if (errors.Count > 0) { Editor.TextView(this,"Chưa nhập: hãy sửa các dòng lỗi",string.Join("\n",errors)); return; }
        state.Proxies.AddRange(good); Save(); RefreshProxies(); Log("Đã nhập " + good.Count + " proxy.");
    }
    private async Task CheckProxies()
    {
        var chosen = Selected<ProxyConfig>(proxies); if (chosen.Count == 0) throw new ArgumentException("Chọn proxy cần kiểm tra.");
        foreach (var p in chosen)
        {
            try { p.LastCheck = await ProxyBridge.Check(p); }
            catch { p.LastCheck = "Lỗi kết nối/xác thực • " + DateTime.Now.ToString("HH:mm dd/MM"); }
        }
        Save(); RefreshProxies();
    }
    private void DeleteProxies()
    {
        var chosen = Selected<ProxyConfig>(proxies);
        if (chosen.Any(x => state.Profiles.Any(p => p.ProxyId == x.Id))) throw new ArgumentException("Gỡ proxy khỏi các profile trước khi xóa.");
        if (chosen.Count == 0 || !Confirm("Xóa " + chosen.Count + " cấu hình proxy?")) return;
        foreach (var p in chosen) state.Proxies.Remove(p); Save(); RefreshProxies(); RefreshProfiles();
    }
    private void BuildMail()
    {
        var p = Page("Đọc Gmail OAuth"); var bar = Bar(96);
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1000,580), Orientation = Orientation.Horizontal, SplitterDistance = 270 };
        messages.MultiSelect = false; messages.Columns.Add("From","Người gửi"); messages.Columns.Add("Subject","Tiêu đề"); messages.Columns.Add("Date","Ngày");
        split.Panel1.Controls.Add(messages); split.Panel2.Controls.Add(body);
        p.Controls.Add(split); p.Controls.Add(bar);
        bar.Controls.Add(accounts); bar.Controls.Add(mailSearch);
        Button(bar,"Kết nối Gmail",() => MailAction(async ct => { var a = await gmail.Connect(ct); RefreshAccounts(); accounts.SelectedItem = a; Log("Đã kết nối Gmail qua Google."); }));
        Button(bar,"Tìm / Làm mới",() => LoadMail(false));
        Button(bar,"Trang tiếp",() => LoadMail(true));
        Button(bar,"Đọc thư",ReadMail);
        Button(bar,"Ngắt kết nối",Disconnect);
        accounts.SelectedIndexChanged += (_,_) => { messages.Rows.Clear(); body.Clear(); nextPage = ""; shownAccount = null; };
    }
    private void RefreshAccounts()
    {
        accounts.Items.Clear(); accounts.Items.AddRange(state.Accounts.Cast<object>().ToArray()); if (accounts.Items.Count > 0) accounts.SelectedIndex = 0;
    }
    private async Task MailAction(Func<CancellationToken,Task> action)
    {
        if (mailBusy) throw new ArgumentException("Đang có thao tác Gmail. Hãy chờ hoàn tất.");
        mailBusy = true;
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        try { Log("Đang xử lý Gmail…"); await action(ct.Token); }
        finally { mailBusy = false; }
    }
    private Task LoadMail(bool more) => MailAction(async ct =>
    {
        var a = accounts.SelectedItem as MailAccount ?? throw new ArgumentException("Chọn hoặc kết nối tài khoản Gmail.");
        if (more && (nextPage == "" || shownAccount != a || shownQuery != mailSearch.Text)) throw new ArgumentException("Chưa có trang tiếp. Bấm Tìm / Làm mới trước.");
        var result = await gmail.List(a,mailSearch.Text,more ? nextPage : "",ct);
        if (accounts.SelectedItem != a) return;
        messages.Rows.Clear(); body.Clear();
        foreach (var m in result.Items) { int i = messages.Rows.Add(m.From,m.Subject,m.Date); messages.Rows[i].Tag = m; messages.Rows[i].Selected = false; }
        shownAccount = a; shownQuery = mailSearch.Text; nextPage = result.Next; Log("Đã tải " + result.Items.Count + " thư." + (nextPage == "" ? "" : " Có trang tiếp."));
    });
    private Task ReadMail() => MailAction(async ct =>
    {
        var a = accounts.SelectedItem as MailAccount ?? throw new ArgumentException("Chọn tài khoản.");
        var m = One<MailItem>(messages); string text = await gmail.Read(a,m.Id,ct);
        if (accounts.SelectedItem == a) body.Text = "Từ: " + m.From + "\nTiêu đề: " + m.Subject + "\nNgày: " + m.Date + "\n\n" + text;
    });
    private void Disconnect()
    {
        if (mailBusy) throw new ArgumentException("Chờ thao tác Gmail hoàn tất.");
        if (accounts.SelectedItem is not MailAccount a || !Confirm("Xóa token được lưu trên máy cho " + a.Email + "? Muốn thu hồi quyền trên Google, vào Tài khoản Google > Kết nối bên thứ ba.")) return;
        state.Accounts.Remove(a); Save(); RefreshAccounts(); messages.Rows.Clear(); body.Clear();
    }
    private void BuildSettings()
    {
        var p = Page("Cài đặt & Sao lưu"); var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(20) }; p.Controls.Add(panel);
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(850,0), Text = "Bản 0.1 • Windows 10/11 x64\n\nDữ liệu và thông tin xác thực được mã hóa theo tài khoản Windows hiện tại.\nĐọc Gmail dùng kết nối mạng của ứng dụng; proxy chỉ áp dụng cho profile trình duyệt.\nSao lưu chỉ khôi phục được trên cùng tài khoản Windows/máy; không chứa thư mục trình duyệt." });
        var max = new NumericUpDown { Minimum = 1, Maximum = 20, Value = Math.Clamp(state.MaxWindows,1,20), Width = 120 };
        panel.Controls.Add(new Label { Text = "Số profile mở đồng thời tối đa", AutoSize = true, Margin = new Padding(0,20,0,3) }); panel.Controls.Add(max);
        var bar = new FlowLayoutPanel { Width = 920, Height = 125 }; panel.Controls.Add(bar);
        Button(bar,"Lưu giới hạn",() => { state.MaxWindows = (int)max.Value; Save(); RefreshProfiles(); Log("Đã lưu giới hạn cửa sổ."); });
        Button(bar,"Nhập OAuth Desktop JSON",ImportOAuth);
        Button(bar,"Sao lưu dữ liệu",Backup);
        Button(bar,"Khôi phục dữ liệu",Restore);
        Button(bar,"Mở thư mục dữ liệu",() => { Directory.CreateDirectory(Store.Root); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe",Store.Root) { UseShellExecute = true }); });
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(850,0), Text = "Thiết lập Gmail:\n1. Tạo Google Cloud project, bật Gmail API.\n2. Cấu hình OAuth consent và thêm tài khoản thử nghiệm nếu ở chế độ Testing.\n3. Tạo OAuth Client loại Desktop app, tải JSON rồi nhập bằng nút trên.\n4. Sang Đọc Gmail OAuth > Kết nối Gmail, tự đăng nhập và cấp quyền.\n\nỨng dụng chỉ xin gmail.readonly; không gửi, xóa thư hoặc đổi trạng thái đã đọc.\nPhiên bản này hiển thị nội dung văn bản; chưa tải tệp đính kèm.\n\nThông tin môi trường là thông tin thực tế; không sửa Canvas, WebGL hoặc thông số thiết bị." });
    }
    private void ImportOAuth()
    {
        if (mailBusy) throw new ArgumentException("Chờ thao tác Gmail hoàn tất.");
        using var dialog = new OpenFileDialog { Filter = "OAuth Desktop JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        using var json = JsonDocument.Parse(File.ReadAllText(dialog.FileName));
        if (!json.RootElement.TryGetProperty("installed",out var installed)) throw new ArgumentException("Cần JSON OAuth loại Desktop app (installed).");
        string id = installed.GetProperty("client_id").GetString() ?? "";
        string secret = installed.GetProperty("client_secret").GetString() ?? "";
        if (!id.EndsWith(".apps.googleusercontent.com",StringComparison.Ordinal)) throw new ArgumentException("Client ID không hợp lệ.");
        if (id != state.ClientId && state.Accounts.Count > 0)
        {
            if (!Confirm("Đổi OAuth client sẽ xóa token Gmail đang lưu trên máy. Tiếp tục?")) return;
            state.Accounts.Clear(); RefreshAccounts();
        }
        state.ClientId = id; state.ClientSecret = secret; Save(); Log("Đã nhập cấu hình OAuth.");
    }
    private void Backup()
    {
        using var dialog = new SaveFileDialog { Filter = "Bản sao mã hóa (*.dat)|*.dat", FileName = "gmail-manager-backup.dat" };
        if (dialog.ShowDialog(this) == DialogResult.OK) { File.WriteAllBytes(dialog.FileName,Store.Encode(state)); Log("Đã sao lưu dữ liệu mã hóa."); }
    }
    private void Restore()
    {
        if (sessions.Count > 0 || mailBusy) throw new ArgumentException("Đóng profile và chờ Gmail hoàn tất trước khi khôi phục.");
        using var dialog = new OpenFileDialog { Filter = "Bản sao mã hóa (*.dat)|*.dat" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var recovered = Store.Decode(File.ReadAllBytes(dialog.FileName));
        if (!Confirm("Thay danh sách và cấu hình hiện tại bằng bản sao? Bản hiện tại sẽ được giữ trong state.dat.bak.")) return;
        state.Profiles = recovered.Profiles; state.Proxies = recovered.Proxies; state.Accounts = recovered.Accounts;
        state.ClientId = recovered.ClientId; state.ClientSecret = recovered.ClientSecret; state.MaxWindows = Math.Clamp(recovered.MaxWindows,1,20);
        Save(); RefreshProfiles(); RefreshProxies(); RefreshAccounts(); Log("Đã khôi phục dữ liệu.");
    }
    private bool closing;
    private async void HandleClosing(object? sender, FormClosingEventArgs e)
    {
        if (closing) return;
        if (mailBusy) { e.Cancel = true; MessageBox.Show(this,"Hãy hoàn tất hoặc chờ thao tác OAuth/Gmail hết thời gian trước khi thoát."); return; }
        e.Cancel = true; closing = true; refresh.Stop(); Enabled = false;
        try { Save(); foreach (var s in sessions.Values.ToList()) await s.Close(); gmail.Dispose(); }
        catch (Exception ex) { MessageBox.Show(this,"Không lưu/đóng hoàn tất: " + ex.Message); }
        Close();
    }
}
