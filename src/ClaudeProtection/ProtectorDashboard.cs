using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class GuardWindow : ThemeWindow
{
    private ActionButton toggle, browser, restoreBrowser, language, closeClaude;
    private Label vpnValue, claudeValue, guardValue, browserValue, note, livePill, timestamp, endpoint;
    private ActionButton[] modes;
    private ToolStripMenuItem showItem, exitItem, closeClaudeItem;
    private Label heroCaption;
    private ProtectionMark brandMark;
    private DateTime? lastSeen;
    private string vpnState;
    private bool routeReady;
    private int claudeCount = -1;
    private int configuredBrowsers = -1;
    private DateTime proxyRefreshAfter;
    private DateTime proxyObservedAt;
    private bool proxyProbing;
    private bool observedTun;
    private int observedProxyPort;
    private int claudeCodePort;
    private int disconnectedSamples;
    private object latestProxySample;
    private object previousFailedProxySample;
    private bool processScanning;
    private bool processClosing;
    private DateTime scanAfter;

    private void BuildDashboard()
    {
        brandMark=new ProtectionMark { Bounds=new Rectangle(741,22,49,49), Anchor=AnchorStyles.Top|AnchorStyles.Right };
        Stage.Controls.Add(brandMark);
        PinRight(LabelAt(Stage,"محافظ Claude","Claude Protector",409,15,316,45,22,true));
        PinRight(LabelAt(Stage,"پایش اتصال و پردازش‌ها","Connection and process monitor",409,61,316,24,10.5f,false,Tone.Muted));

        var themeBar=Box(Stage,28,30,242,39,3);
        KeepChildrenInPlace(themeBar);
        modes=new[] {
            ActionAt(themeBar,"سیستم","System",Glyph.Monitor,3,3,82,33,ActionStyle.Quiet),
            ActionAt(themeBar,"روشن","Light",Glyph.Sun,85,3,75,33,ActionStyle.Quiet),
            ActionAt(themeBar,"تیره","Dark",Glyph.Moon,160,3,78,33,ActionStyle.Quiet)
        };
        Tooltip(modes[0],"هماهنگ با پوستهٔ ویندوز","Follow the Windows theme");
        Tooltip(modes[1],"پوستهٔ روشن","Use the light theme");
        Tooltip(modes[2],"پوستهٔ تیره","Use the dark theme");
        for (int i=0;i<modes.Length;i++) {
            var selected=(Appearance)i;
            modes[i].Click += delegate {
                Preferences.Mode=selected;
                if (selected==Appearance.System) Preferences.RefreshSystem();
                ChangeTheme();
                SaveAppearance();
            };
        }
        language=ActionAt(Stage,"EN","فارسی",Glyph.Language,279,30,85,39,ActionStyle.Quiet);
        Tooltip(language,"نمایش رابط انگلیسی","Switch to Persian");
        language.Click += delegate {
            Preferences.English=!Preferences.English;
            ApplyLanguage();
            SaveAppearance();
        };

        var hero=Box(Stage,28,98,764,137,2);
        Stretch(hero);
        PinRight(LabelAt(hero,"محافظت Claude","Claude protection",373,17,362,28,12,true));
        guardValue=LabelAt(hero,"","",373,44,362,51,28,true);
        PinRight(guardValue);
        heroCaption=LabelAt(hero,"","",373,98,362,24,10.5f,false,Tone.Muted);
        PinRight(heroCaption);
        toggle=ActionAt(hero,"","",Glyph.None,23,45,250,48,ActionStyle.Switch);
        toggle.Click += async delegate {
            bool value = !enabled;
            SetEnabled(value);
            if (!value) await CloseClaudeProcesses("protection_disabled");
        };
        livePill=LabelAt(hero,"","",23,98,270,24,10,false,Tone.Muted,false);

        var activity=Box(Stage,28,251,764,227);
        Stretch(activity);
        var linkIcon=Mark(activity,Glyph.Link,702,22,40);
        PinRight(linkIcon);
        PinRight(LabelAt(activity,"اتصال v2rayN","v2rayN connection",418,20,267,28,13,true));
        vpnValue=LabelAt(activity,"","",418,53,267,26,12,true);
        PinRight(vpnValue);
        endpoint=LabelAt(activity,"","",418,82,267,24,10,false,Tone.Muted);
        PinRight(endpoint);

        var settings=ActionAt(activity,"تنظیم اتصال","Connection settings",Glyph.Settings,164,41,174,42);
        settings.Click += delegate { EditConnection(); };
        var route=ActionAt(activity,"مسیرهای IP","IP routes",Glyph.Globe,19,41,132,42);
        route.Click += delegate { using (var dialog=new RouteIpDialog(connection.XrayPort)) dialog.ShowDialog(this); };
        Rule(activity,21,119,722);

        PinRight(Mark(activity,Glyph.Activity,702,146,40));
        PinRight(LabelAt(activity,"پردازش‌های Claude","Claude processes",418,142,267,29,13,true));
        PinRight(LabelAt(activity,"پردازش‌های شناسایی‌شده در نشست فعلی","Detected in this Windows session",
            418,176,267,27,10.5f,false,Tone.Muted));
        claudeValue=LabelAt(activity,"","",20,132,302,32,12,true,Tone.Muted,false);
        closeClaude=ActionAt(activity,"بستن پردازش‌های Claude","Close Claude processes",Glyph.Close,19,170,192,37);
        Tooltip(closeClaude,"بستن همهٔ پردازش‌های شناسایی‌شدهٔ Claude در این نشست",
            "Close all detected Claude processes in this Windows session.");
        closeClaude.Click += async delegate { await CloseClaudeProcesses("manual_close"); };
        var quic=ActionAt(activity,"QUIC","QUIC",Glyph.Shield,221,170,104,37);
        Tooltip(quic,"محدود کردن QUIC برای Claude","Limit QUIC for Claude");
        quic.Click += delegate { using (var dialog=new QuicRuleDialog()) dialog.ShowDialog(this); };

        PinRight(Mark(Stage,Glyph.Browser,728,508,44));
        PinRight(LabelAt(Stage,"تنظیمات مرورگرها","Browser configuration",437,501,275,30,13,true));
        browserValue=LabelAt(Stage,"","",437,539,275,26,11,false,Tone.Muted);
        PinRight(browserValue);
        browser=ActionAt(Stage,"تنظیم مرورگرها","Configure browsers",Glyph.Browser,185,515,171,42);
        browser.Click += delegate { UpdateBrowserPolicy(false); };
        restoreBrowser=ActionAt(Stage,"بازگردانی","Restore settings",Glyph.Undo,31,515,142,42,ActionStyle.Quiet);
        restoreBrowser.Enabled=false;
        restoreBrowser.Click += delegate { UpdateBrowserPolicy(true); };

        Rule(Stage,28,586,764);
        string version=typeof(Program).Assembly.GetName().Version.ToString(3);
        LabelAt(Stage,"نسخه \u200e"+version+"\u200e","Version "+version,28,599,180,24,10,false,Tone.Muted);
        timestamp=LabelAt(Stage,"","",376,599,416,24,10,false,Tone.Muted);
        PinRight(timestamp);
        note=LabelAt(Stage,"","",28,628,764,25,10,false,Tone.Muted);
        Stretch(note);
        ActiveControl=toggle;
    }

    private static void PinRight(Control c) { c.Anchor=AnchorStyles.Top|AnchorStyles.Right; }
    private static void Stretch(Control c) { c.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right; }

    private void SaveAppearance()
    {
        if (!Preferences.Save()) Toast(T("ذخیرهٔ نمای برنامه ممکن نشد.","Could not save your appearance settings."),Tone.Bad);
    }

    protected override void AfterTheme()
    {
        if (modes==null) return;
        for (int i=0;i<modes.Length;i++) {
            modes[i].Selected=(Appearance)i==Preferences.Mode;
            modes[i].AccessibleDescription=modes[i].Selected ? T("انتخاب شده","Selected") : "";
        }
        if (tray!=null) {
            showItem.Text=T("نمایش محافظ Claude","Open Claude Protector");
            closeClaudeItem.Text=T("بستن پردازش‌های Claude","Close Claude processes");
            exitItem.Text=T("خروج از برنامه","Exit");
            tray.ContextMenuStrip.RightToLeft=Preferences.English ? RightToLeft.No : RightToLeft.Yes;
        }
        PaintEnabled();
        PaintMonitor();
        PaintBrowsers();
    }

    private string Digits(int n)
    {
        return Preferences.English ? n.ToString(CultureInfo.InvariantCulture) : PersianNumber(n);
    }

    private string CurrentVpnState
    {
        get
        {
            if (disconnectedSamples>=2) return "confirmed-offline";
            bool observed = observedProxyPort>0 && DateTime.UtcNow-proxyObservedAt<TimeSpan.FromSeconds(26);
            return observed || observedTun ? "online" : vpnState;
        }
    }

    private void PaintMonitor()
    {
        var p=Preferences.Colors;
        Status(livePill,lastSeen.HasValue ? T("●  پایش زنده","●  Live monitoring") : T("○  در انتظار ناظر","○  Waiting for monitor"),
            lastSeen.HasValue ? Tone.Good : Tone.Muted);
        livePill.ForeColor=lastSeen.HasValue ? p.HeroGood : p.HeroMuted;
        string time=lastSeen.HasValue ? lastSeen.Value.ToString("HH:mm:ss",CultureInfo.InvariantCulture) : "";
        timestamp.Text=lastSeen.HasValue ? T("آخرین دریافت وضعیت  ","Last updated  ") +
            (Preferences.English ? time : PersianText(time)) : T("در انتظار دریافت وضعیت","Waiting for status");
        bool observed = observedProxyPort > 0 && DateTime.UtcNow - proxyObservedAt < TimeSpan.FromSeconds(26);
        switch (CurrentVpnState)
        {
            case "online":
                Status(vpnValue,T("●  وصل","●  Connected"),Tone.Good); break;
            case "confirmed-offline": Status(vpnValue,T("●  قطع","●  Disconnected"),Tone.Bad); break;
            case "offline": Status(vpnValue,T("○  اتصال تأیید نشد","○  Connection not verified"),Tone.Warn); break;
            default:
                Status(vpnValue,workerIssue==null ? T("○  در حال بررسی","○  Checking") :
                    T("○  ناظر اجرا نشد · Node.js","○  Monitor failed · Node.js"),workerIssue==null ? Tone.Muted : Tone.Warn);
                break;
        }
        PaintStatusIcons();
        endpoint.Text=claudeCodePort==37863 ? (routeReady && vpnState=="online" ?
            T("ورودی محافظ آماده است","Protector proxy ready") :
            T("ورودی محافظ در دسترس نیست","Protector proxy unavailable")) :
            claudeCodePort>0 ? (disconnectedSamples>=2 ?
                T("پراکسی Claude Code پاسخ نمی‌دهد","Claude Code proxy unavailable") :
                T("Claude Code روی پورت ","Claude Code configured on port ")+Digits(claudeCodePort)) :
            observed ? T("پورت پراکسی ","Proxy port ")+Digits(observedProxyPort) :
            observedTun ? T("TUN فعال","TUN active") :
            string.IsNullOrEmpty(connection.XrayConfig)
            ? T("فایل اتصال انتخاب نشده است","No configuration file selected")
            : T("پورت محلی  ","Local port  ")+Digits(connection.XrayPort);
        Status(claudeValue,claudeCount<0 ? T("در حال بررسی","Checking") :
            claudeCount==0 ? T("پردازشی پیدا نشد","No processes detected") :
                Preferences.English ? claudeCount+(claudeCount==1 ? " process detected" : " processes detected") :
                PersianNumber(claudeCount)+" پردازش شناسایی شد",claudeCount>0 ? Tone.Good : Tone.Muted);
    }

    private void PaintBrowsers()
    {
        Status(browserValue,configuredBrowsers==3 ? T("۳ مرورگر تنظیم شده","3 browsers configured") :
            configuredBrowsers==0 ? T("تنظیم نشده","Not configured") :
            configuredBrowsers==-2 ? T("بررسی تنظیمات ممکن نشد","Could not read settings") :
            configuredBrowsers<0 ? T("در حال بررسی","Checking") :
            T(Digits(configuredBrowsers)+" از ۳ مرورگر تنظیم شده",configuredBrowsers+" of 3 browsers configured"),
            configuredBrowsers==3 ? Tone.Good : Tone.Muted);
    }

    private async Task RefreshObservedProxy()
    {
        if ((!Visible && !enabled) || proxyProbing || DateTime.UtcNow < proxyRefreshAfter) return;
        proxyProbing = true;
        try
        {
            claudeCodePort = ProtectorProxyStatus.ClaudeCodeProxyPort();
            bool explicitProxy = claudeCodePort > 0 && claudeCodePort != 37863;
            bool savedProxy = !string.IsNullOrEmpty(connection.XrayConfig);
            int port = explicitProxy ? claudeCodePort : savedProxy || observedProxyPort==0 ? connection.XrayPort : observedProxyPort;
            bool canProbe = explicitProxy || savedProxy || observedProxyPort>0;
            bool core = await Task.Run(() => ProtectorProxyStatus.HasRunningCore());
            if (IsDisposed || exiting) return;
            bool tun = core && await Task.Run(() => ProtectorProxyStatus.HasActiveTunRoute());
            if (IsDisposed || exiting) return;
            observedTun = tun;
            var checks = new List<object>();
            var check = core && canProbe ?
                await Task.Run(() => ProtectorProxyStatus.CheckProxy(port)) : null;
            bool? proxy = check == null ? null : check.Online;
            if (check != null) checks.Add(check.Details);
            if (IsDisposed || exiting) return;
            int observed = proxy==true ? port : 0;
            if (core && observed==0 && !explicitProxy && (Visible || enabled))
                observed = await Task.Run(() => ProtectorProxyStatus.FindWorkingPort(port, checks));
            if (IsDisposed || exiting) return;
            observedProxyPort = observed;
            proxyObservedAt = DateTime.UtcNow;
            bool? connectivity = core ? (explicitProxy ? proxy : observed>0 ? true : tun ? null : proxy) : false;
            string reason = !core ? "core_not_running" : connectivity == true ? "proxy_available" :
                connectivity == false ? "proxy_offline" : "undetermined";
            await ApplyConnectionSample(connectivity, new { at = DateTimeOffset.Now.ToString("o"), connectivity, reason, core, tun, port, explicitProxy, checks });
        }
        catch (Exception)
        {
            disconnectedSamples = 0;
            previousFailedProxySample = null;
        }
        finally
        {
            proxyProbing = false;
            proxyRefreshAfter = DateTime.UtcNow.AddSeconds(disconnectedSamples==1 ? 4 : 8);
        }
    }

    private async Task ApplyConnectionSample(bool? online, object sample)
    {
        previousFailedProxySample = online == false && disconnectedSamples > 0 ? latestProxySample : null;
        latestProxySample = sample;
        disconnectedSamples = online==false ? Math.Min(disconnectedSamples+1, 2) : 0;
        PaintMonitor();
        if (enabled && disconnectedSamples>=2 && claudeCount!=0)
            await CloseClaudeProcesses("two_consecutive_offline_checks");
    }

    private async Task RefreshProcessCount()
    {
        if (processScanning || processClosing || DateTime.UtcNow < scanAfter) return;
        processScanning = true;
        try
        {
            int count = await Task.Run(() => ProtectorProcesses.Count());
            if (IsDisposed || Disposing || exiting || processClosing) return;
            claudeCount = count;
            PaintMonitor();
        }
        catch (Exception) { }
        finally
        {
            processScanning = false;
            scanAfter = DateTime.UtcNow.AddSeconds(3);
        }
    }

    private async Task CloseClaudeProcesses(string reason)
    {
        bool automatic = reason == "two_consecutive_offline_checks";
        if (processClosing || (automatic && !enabled)) return;
        processClosing = true;
        closeClaude.Enabled = false;
        closeClaudeItem.Enabled = false;
        try
        {
            var proxySample = latestProxySample;
            var priorFailure = previousFailedProxySample;
            var result = await Task.Run(() => ProtectorProcesses.Close((pid, name) =>
                ProtectorDiagnostics.BeforeClaudeTermination(Program.DataFolder, reason, pid, name, proxySample, priorFailure)));
            if (IsDisposed || Disposing || exiting) return;
            claudeCount = result.Remaining;
            PaintMonitor();
            if (!Visible) return;
            if (result.Remaining > 0)
                Toast(Digits(result.Remaining) + T(" پردازش هنوز باز است"," processes are still running"),Tone.Warn);
            else if (result.Closed > 0)
                Toast(Digits(result.Closed) + T(" پردازش Claude بسته شد"," Claude processes closed"),Tone.Good);
            else if (!automatic)
                Toast(T("پردازشی از Claude باز نبود.","No Claude processes were running."),Tone.Muted);
        }
        catch (Exception)
        {
            if (!IsDisposed && !Disposing && !exiting && Visible) Toast(T("بستن پردازش‌های Claude ممکن نشد.","Could not close Claude processes."),Tone.Bad);
        }
        finally
        {
            processClosing = false;
            if (!IsDisposed && !Disposing && !exiting) {
                closeClaude.Enabled = true;
                closeClaudeItem.Enabled = true;
            }
        }
    }
}
