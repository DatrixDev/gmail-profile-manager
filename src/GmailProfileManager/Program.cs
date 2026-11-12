namespace GmailProfileManager;
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--self-test"))
        {
            try { SelfTests.Run().GetAwaiter().GetResult(); File.WriteAllText("test-results.txt","PASS: storage, CSV, proxy parsing, authenticated proxy tunnel, MIME, form safety, browser autofill and UI construction."); return 0; }
            catch (Exception ex) { File.WriteAllText("test-results.txt",ex.ToString()); return 1; }
        }
        try
        {
            var store = new Store(); var state = store.Load();
            Application.Run(new MainForm(store,state)); return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Không mở được ứng dụng: " + ex.Message + "\nDữ liệu hiện có được giữ nguyên. Kiểm tra bản sao state.dat.bak trong %LOCALAPPDATA%\\GmailProfileManager.",
                "Gmail Profile Manager",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
