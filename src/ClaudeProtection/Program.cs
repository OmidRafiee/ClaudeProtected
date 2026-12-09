using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("Claude Protection")]
[assembly: AssemblyDescription("Controls the local Claude proxy protection and connection monitor.")]
[assembly: AssemblyVersion("7.0.18.0")]

internal static class Program
{
    internal static readonly string DataFolder = ResolveDataFolder();
    internal static readonly string StatePath = Path.Combine(DataFolder, "protection-state.txt");

    private static string ResolveDataFolder()
    {
        var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        if (File.Exists(Path.Combine(folder.FullName, "installed.mode"))) return Path.Combine(folder.FullName, "Data");
        if (folder.Parent != null && string.Equals(folder.Name, "outputs", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(folder.Parent.FullName, "work", "ClaudeProtectionRuntime");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeProtection");
    }
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length==2 && (args[0]=="--quic-on" || args[0]=="--quic-off"))
        {
            Environment.ExitCode=ProtectorQuicRules.ChangeRule(args[0]=="--quic-on",args[1]);
            return;
        }
        bool ownsInstance;
        using (var mutex = new Mutex(true, @"Local\ClaudeProtection.Installed", out ownsInstance))
        using (var showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ClaudeProtection.Installed.Show"))
        {
            if (!ownsInstance)
            {
                if (Array.IndexOf(args, "--background") < 0) showWindow.Set();
                return;
            }

            Preferences.Load();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new GuardWindow(showWindow))
            {
                form.Start(Array.IndexOf(args, "--background") >= 0);
                Application.Run();
            }
        }
    }

    internal static Stream Resource(string name)
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream == null) throw new InvalidOperationException(name);
        return stream;
    }
}

internal sealed partial class GuardWindow : ThemeWindow
{
    private readonly EventWaitHandle showSignal;
    private readonly NotifyIcon tray;
    private readonly System.Windows.Forms.Timer timer;
    private int relayOwnerPid;
    private DateTime lastStatusRequest;
    private string workerIssue;
    private ConnectionSettings connection = new ConnectionSettings { XrayPort = 10808 };
    private readonly BrowserPolicyStore browserPolicies = new BrowserPolicyStore(Program.DataFolder);
    private Process worker;
    private DateTime retryAfter;
    private bool enabled;
    private bool polling;
    private bool exiting;
    private bool disposedResources;
    private bool taskbarReady;

    internal GuardWindow(EventWaitHandle showSignal)
        : base("محافظ Claude", "Claude Protector", 820, 672, 778, 502, false)
    {
        this.showSignal = showSignal;
        BuildDashboard();
        var trayMenu = new ContextMenuStrip();
        trayMenu.Renderer = new ProtectorMenuRenderer();
        showItem = (ToolStripMenuItem)trayMenu.Items.Add("", null, delegate { ShowWindow(); });
        closeClaudeItem = (ToolStripMenuItem)trayMenu.Items.Add("", null, async delegate { await CloseClaudeProcesses("manual_close"); });
        exitItem = (ToolStripMenuItem)trayMenu.Items.Add("", null, delegate { ExitApp(); });
        tray = new NotifyIcon {
            Text = "Claude Protector", Icon = ProtectionIcons.Tray, Visible = false, ContextMenuStrip = trayMenu
        };
        tray.DoubleClick += delegate { ShowWindow(); };

        timer = new System.Windows.Forms.Timer { Interval = 850 };
        timer.Tick += async delegate {
            if (showSignal.WaitOne(0)) ShowWindow();
            if (exiting) return;
            await RefreshProcessCount();
            await RefreshObservedProxy();
            if (Visible || !RelayOwnerExists() || DateTime.UtcNow - lastStatusRequest > TimeSpan.FromSeconds(6))
                await RefreshState();
        };
        ApplyTheme();
    }

    private bool RelayOwnerExists()
    {
        if (relayOwnerPid <= 0) return false;
        try
        {
            using (var process = Process.GetProcessById(relayOwnerPid))
                return !process.HasExited;
        }
        catch (Exception) { return false; }
    }

    internal void Start(bool background)
    {
        try
        {
            Directory.CreateDirectory(Program.DataFolder);
            connection = ConnectionSettings.Load();
            if (!File.Exists(Program.StatePath))
                File.WriteAllText(Program.StatePath, string.IsNullOrEmpty(connection.XrayConfig) ? "off" : "on", Encoding.ASCII);
            enabled = File.ReadAllText(Program.StatePath).Trim() == "on";
            PaintEnabled();
        }
        catch (Exception)
        {
            note.Text = T("خواندن یا ذخیرهٔ تنظیمات محافظ ممکن نشد.", "Protection settings could not be read or saved.");
            toggle.Enabled = false;
        }
        tray.Visible = true;
        timer.Start();
        if (!background) ShowWindow();
    }

    private void EditConnection()
    {
        using (var dialog = new ConnectionDialog(connection))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            bool changed = connection.XrayPort != dialog.Result.XrayPort ||
                !string.Equals(connection.XrayConfig, dialog.Result.XrayConfig, StringComparison.OrdinalIgnoreCase);
            connection = dialog.Result;
            PaintMonitor();
            Toast(T("تنظیم اتصال ذخیره شد.", "Connection settings saved."), Tone.Good);
            if (!changed) return;
        }

        if (worker != null)
        {
            try { if (!worker.HasExited) worker.Kill(); } catch (InvalidOperationException) {}
            relayOwnerPid = 0;
            retryAfter = DateTime.UtcNow.AddSeconds(1);
        }
        else if (RelayOwnerExists())
        {
            Notice(T("تنظیم اتصال ذخیره شد", "Connection settings saved"),
                T("اگر نسخهٔ قدیمی محافظ در کنار ساعت باز است، از منوی آن خارج شوید تا اتصال تازه بارگیری شود.",
                  "Exit any older copy from the notification area to load the new connection settings."), Tone.Accent);
        }
    }

    private void PaintEnabled()
    {
        ProtectionIcons.Active = enabled;
        Icon = ProtectionIcons.Window;
        UpdateTaskbarIcon();
        brandMark.Active = enabled;
        brandMark.AccessibleName = enabled ? T("محافظ روشن است", "Protection is on") : T("محافظ خاموش است", "Protection is off");
        if (tray != null) tray.Icon = ProtectionIcons.Tray;
        var p = Preferences.Colors;
        guardValue.Text = enabled ? T("روشن است", "Protection is on") : T("خاموش است", "Protection is off");
        guardValue.ForeColor = enabled ? p.HeroGood : p.HeroInk;
        toggle.Text = enabled ? T("خاموش کردن محافظ", "Turn protection off") : T("روشن کردن محافظ", "Turn protection on");
        toggle.Selected = enabled;
        toggle.AccessibleDescription = guardValue.Text;
        toggle.Invalidate();
        if (tray != null)
            tray.Text = enabled ? T("محافظ Claude روشن است", "Claude protection is on") : T("محافظ Claude خاموش است", "Claude protection is off");
        heroCaption.Text = enabled ? T("آمادهٔ واکنش در زمان قطع اتصال", "Ready to respond to connection loss") :
            T("بستن خودکار پردازش‌ها متوقف است", "Automatic process shutdown is paused");
        heroCaption.ForeColor = p.HeroMuted;
        note.Text = enabled ? T("با بستن پنجره، محافظ در کنار ساعت ویندوز به کار ادامه می‌دهد.",
            "Closing this window keeps the protector running in the notification area.") :
            T("بستن خودکار متوقف است. دکمهٔ بستن پردازش‌ها در دسترس است.", "Automatic closing is paused. You can still close Claude processes.");
    }

    private void UpdateTaskbarIcon()
    {
        if (taskbarReady && IsHandleCreated && Visible)
            ProtectionIcons.UpdateTaskbar(Handle, enabled ? T("محافظ روشن است", "Protection is on") :
                T("محافظ خاموش است", "Protection is off"));
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg == ProtectionIcons.TaskbarButtonCreated)
        {
            taskbarReady = true;
            UpdateTaskbarIcon();
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        taskbarReady = false;
        base.OnHandleDestroyed(e);
    }

    private void SetEnabled(bool value)
    {
        try
        {
            string pending = Program.StatePath + ".tmp";
            File.WriteAllText(pending, value ? "on" : "off", Encoding.ASCII);
            if (File.Exists(Program.StatePath)) File.Replace(pending, Program.StatePath, null);
            else File.Move(pending, Program.StatePath);
            enabled = value;
            PaintEnabled();
        }
        catch (Exception)
        {
            Toast(T("ذخیرهٔ وضعیت محافظ ممکن نشد.", "Could not save the protection state."), Tone.Bad);
        }
    }

    private void StartWorker()
    {
        if (DateTime.UtcNow < retryAfter || (worker != null && !worker.HasExited)) return;
        retryAfter = DateTime.UtcNow.AddSeconds(5);
        if (worker != null) { worker.Dispose(); worker = null; }
        try
        {
            string node = ProtectorProxyStatus.NodeExecutable();
            var start = new ProcessStartInfo(node, "-") {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
            };
            start.EnvironmentVariables["CLAUDE_GUARD_STATE_FILE"] = Program.StatePath;
            start.EnvironmentVariables["CLAUDE_GUARD_XRAY_CONFIG"] = connection.XrayConfig ?? "";
            start.EnvironmentVariables["CLAUDE_GUARD_XRAY_PORT"] = connection.XrayPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using (var current = Process.GetCurrentProcess())
            {
                start.EnvironmentVariables["CLAUDE_GUARD_SESSION"] = current.SessionId.ToString();
                start.EnvironmentVariables["CLAUDE_GUARD_OWNER"] = current.Id.ToString();
            }
            worker = Process.Start(start);
            workerIssue = null;
            using (var script = new StreamReader(Program.Resource("Worker")))
            {
                worker.StandardInput.Write(script.ReadToEnd());
                worker.StandardInput.Close();
            }
        }
        catch (Exception)
        {
            workerIssue = "ناظر اجرا نشد · Node.js";
        }
    }

    private static Dictionary<string, object> ReadWorkerStatus()
    {
        var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:37863/status");
        request.Proxy = null;
        request.KeepAlive = false;
        request.Timeout = 1200;
        request.ReadWriteTimeout = 1200;
        using (var response = request.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream()))
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
    }

    private async System.Threading.Tasks.Task RefreshState()
    {
        if (polling) return;
        polling = true;
        lastStatusRequest = DateTime.UtcNow;
        try
        {
            RefreshBrowserIndicators();
            var status = await System.Threading.Tasks.Task.Run(() => ReadWorkerStatus());
            if (IsDisposed || exiting) return;
            object vpn;
            if (!status.TryGetValue("vpn", out vpn)) throw new InvalidDataException();
            relayOwnerPid = Convert.ToInt32(status["ownerPid"]);
            bool actual = Convert.ToBoolean(status["enabled"]);
            if (actual != enabled)
            {
                enabled = actual;
                PaintEnabled();
            }
            workerIssue = null;
            lastSeen = DateTime.Now;
            vpnState = vpn as string;
            object routing;
            routeReady = status.TryGetValue("routingReady", out routing) && Convert.ToBoolean(routing);
            PaintMonitor();
        }
        catch (Exception)
        {
            if (!IsDisposed && !exiting)
            {
                StartWorker();
                lastSeen = null;
                vpnState = null;
                PaintMonitor();
            }
        }
        finally { polling = false; }
    }

    private static string PersianNumber(int number)
    {
        return PersianText(number.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string PersianText(string text)
    {
        var builder = new StringBuilder();
        foreach (char character in text)
            builder.Append(character >= '0' && character <= '9' ? (char)('۰' + character - '0') : character);
        return builder.ToString();
    }

    private static int BrowserPolicyCount()
    {
        var folders = new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge",
            @"SOFTWARE\Policies\Mozilla\Firefox\Proxy" };
        int count = 0;
        for (int i = 0; i < folders.Length; i++)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(folders[i]))
            {
                if (key == null) continue;
                try
                {
                    string url;
                    if (i == 2) url = key.GetValue("AutoConfigURL", "") as string;
                    else
                    {
                        var settings = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                            key.GetValue("ProxySettings", "{}") as string);
                        if (!settings.ContainsKey("ProxyPacUrl") || !settings.ContainsKey("ProxyPacMandatory") ||
                            !Convert.ToBoolean(settings["ProxyPacMandatory"])) continue;
                        url = settings["ProxyPacUrl"] as string;
                    }
                    const string prefix = "data:application/x-ns-proxy-autoconfig;base64,";
                    if (url == null || !url.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string pac = Encoding.ASCII.GetString(Convert.FromBase64String(url.Substring(prefix.Length)));
                    if (pac.Contains("PROXY 127.0.0.1:37863") && pac.Contains("claudeusercontent.com")) count++;
                }
                catch (Exception) { }
            }
        }
        return count;
    }

    private void RefreshBrowserIndicators()
    {
        try
        {
            browserPolicies.CompleteRestore();
            configuredBrowsers = BrowserPolicyCount();
        }
        catch (Exception)
        {
            configuredBrowsers = -2;
        }
        restoreBrowser.Enabled = browserPolicies.CanRestore;
        PaintBrowsers();
    }

    private void UpdateBrowserPolicy(bool restore)
    {
        string message = restore
            ? T("تنظیمات ذخیره‌شدهٔ Chrome، Edge و Firefox به حالت قبل از استفاده از محافظ برمی‌گردد.",
                "Restore the saved Chrome, Edge and Firefox settings from before the protector was configured.")
            : T("تنظیمات فعلی Chrome، Edge و Firefox ذخیره می‌شود. سپس درخواست‌های Claude از مسیر محافظ عبور می‌کنند.",
                "The current Chrome, Edge and Firefox settings will be saved. Claude requests will then use the protected route.");
        if (!Ask(restore ? T("بازگردانی مرورگرها", "Restore browser settings") :
            T("تنظیم مرورگرها", "Configure browsers"), message)) return;

        try
        {
            string pending = browserPolicies.Perform(restore);
            RefreshBrowserIndicators();
            if (pending != null)
            {
                Process.Start(new ProcessStartInfo(pending) { UseShellExecute = true });
                return;
            }

            Notice(restore ? T("تنظیمات قبلی بازگردانده شد", "Browser settings restored") :
                T("محافظت مرورگرها تنظیم شد", "Browser protection configured"),
                T("برای اعمال کامل تغییر، مرورگرها را دوباره باز کنید.", "Reopen your browsers to apply the change."), Tone.Good);
        }
        catch (InvalidOperationException)
        {
            Notice(T("تنظیمات مرورگر تغییر نکرد", "Browser settings were left intact"),
                T("یکی از تنظیمات پراکسی از بیرون برنامه تغییر کرده یا تحت سیاست ویندوز است.",
                    "A proxy setting changed outside this app or is managed by Windows policy."), Tone.Warn);
        }
        catch (Exception)
        {
            Notice(T("تغییر تنظیمات مرورگر کامل نشد", "Browser change could not be completed"),
                T("اگر نسخهٔ پشتیبان ایجاد شده باشد، گزینهٔ بازگردانی در دسترس است.",
                    "Restore remains available if a backup was created."), Tone.Bad);
        }
    }

    private void ShowWindow()
    {
        WindowState = FormWindowState.Normal;
        Show();
        BringToFront();
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    private void ExitApp()
    {
        exiting = true;
        Close();
        Application.ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposedResources)
        {
            disposedResources = true;
            timer.Stop();
            timer.Dispose();
            tray.Visible = false;
            tray.Dispose();
            if (worker != null)
            {
                try { if (!worker.HasExited) worker.Kill(); } catch (InvalidOperationException) { }
                worker.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
