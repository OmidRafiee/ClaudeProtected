using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class ConnectionDialog : ThemeWindow
{
    private readonly TextBox config;
    private readonly TextBox port;
    private readonly CheckBox startup;
    private readonly Label error;
    internal ConnectionSettings Result { get; private set; }

    internal ConnectionDialog(ConnectionSettings initial)
        : base("تنظیم اتصال v2rayN","v2rayN connection settings",708,525,650,466,true)
    {
        Mark(Stage,Glyph.Settings,624,22,50).Anchor=AnchorStyles.Top|AnchorStyles.Right;
        Stretch(LabelAt(Stage,"تنظیم اتصال v2rayN","v2rayN connection settings",31,18,572,40,22,true));
        Stretch(LabelAt(Stage,"فایل فعال Xray و پورت پراکسی محلی را مشخص کنید.",
            "Choose the active Xray file and its local proxy port.",31,61,572,27,11,false,Tone.Muted));
        var form=Box(Stage,28,105,652,278);
        Stretch(form);
        PinRight(LabelAt(form,"فایل پیکربندی Xray","Xray configuration file",206,15,425,42,12,true));
        var browse=ActionAt(form,"انتخاب فایل…","Browse…",Glyph.Folder,19,16,157,39);
        var pathWell=Box(form,19,66,614,105,3);
        Stretch(pathWell);
        config=new TextBox {
            Bounds=new Rectangle(13,10,588,84), Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right,
            Multiline=true, WordWrap=true, ScrollBars=ScrollBars.Vertical, RightToLeft=RightToLeft.No,
            Font=new Font("Consolas",10.5f), BorderStyle=BorderStyle.None, Text=initial.XrayConfig ?? ""
        };
        AddStyle(delegate {
            config.BackColor=Preferences.Colors.Field; config.ForeColor=Preferences.Colors.Ink;
            config.AccessibleName=T("مسیر فایل پیکربندی Xray","Xray configuration file path");
        });
        config.Select(0,0);
        pathWell.Controls.Add(config);
        browse.Click += delegate {
            using (var picker=new OpenFileDialog()) {
                picker.Title=T("انتخاب فایل فعال Xray","Choose the active Xray configuration");
                picker.Filter=T("فایل JSON","JSON files")+" (*.json)|*.json";
                picker.CheckFileExists=true;
                picker.RestoreDirectory=true;
                if (File.Exists(config.Text.Trim())) picker.FileName=config.Text.Trim();
                if (picker.ShowDialog(this)!=DialogResult.OK) return;
                config.Text=picker.FileName;
                config.Select(0,0);
                int inferred=ConnectionSettings.MixedPort(picker.FileName);
                if (inferred>0) port.Text=inferred.ToString(CultureInfo.InvariantCulture);
            }
        };
        Rule(form,19,186,614);
        PinRight(LabelAt(form,"پورت محلی","Local port",199,196,432,27,12,true));
        PinRight(LabelAt(form,"ورودی HTTP یا Mixed در v2rayN","HTTP or Mixed inbound in v2rayN",199,228,432,25,10.5f,false,Tone.Muted));
        var portWell=Box(form,19,202,148,45,3);
        port=new TextBox {
            Bounds=new Rectangle(13,11,122,23), AutoSize=false, MaxLength=5, RightToLeft=RightToLeft.No,
            Font=new Font("Consolas",12,FontStyle.Bold), TextAlign=HorizontalAlignment.Center,
            BorderStyle=BorderStyle.None, Text=initial.XrayPort.ToString(CultureInfo.InvariantCulture)
        };
        AddStyle(delegate {
            port.BackColor=Preferences.Colors.Field; port.ForeColor=Preferences.Colors.Ink;
            port.AccessibleName=T("پورت پراکسی محلی","Local proxy port");
        });
        portWell.Controls.Add(port);

        startup=new StartupChoice { Bounds=new Rectangle(28,391,648,36), Checked=ConnectionSettings.StartupEnabled(),
            Font=new Font("Segoe UI",11), UseVisualStyleBackColor=false };
        Bind(startup,"اجرای محافظ هنگام ورود به ویندوز","Start the protector when I sign in to Windows");
        AddStyle(delegate {
            startup.ForeColor=Preferences.Colors.Ink; startup.BackColor=Preferences.Colors.Canvas;
            startup.RightToLeft=Preferences.English ? RightToLeft.No : RightToLeft.Yes;
        });
        Stage.Controls.Add(startup);
        Stretch(startup);
        error=LabelAt(Stage,"","",28,427,652,30,10.2f,true,Tone.Bad);
        Stretch(error);
        config.TextChanged+=delegate { error.Text=""; };
        port.TextChanged+=delegate { error.Text=""; };
        Rule(Stage,28,461,652);
        var save=ActionAt(Stage,"ذخیرهٔ تنظیمات","Save settings",Glyph.Check,494,473,186,40,ActionStyle.Primary);
        PinRight(save);
        var cancel=ActionAt(Stage,"انصراف","Cancel",Glyph.Close,350,473,132,40);
        PinRight(cancel);
        save.Click+=delegate { SaveSettings(); };
        cancel.DialogResult=DialogResult.Cancel;
        AcceptButton=save;
        CancelButton=cancel;
        ActiveControl=browse;
    }

    private static void PinRight(Control c) { c.Anchor=AnchorStyles.Top|AnchorStyles.Right; }
    private static void Stretch(Control c) { c.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right; }

    private void SaveSettings()
    {
        string file=config.Text.Trim();
        if (!File.Exists(file)) {
            error.Text=T("فایل فعال config.json را از پوشهٔ binConfigs در v2rayN انتخاب کنید.",
                "Choose the active config.json from v2rayN’s binConfigs folder.");
            config.Focus();
            return;
        }

        string digits=port.Text.Trim();
        for (int i=0;i<10;i++) digits=digits.Replace((char)('۰'+i),(char)('0'+i)).Replace((char)('٠'+i),(char)('0'+i));
        int value;
        if (!int.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out value) || value<1 || value>65535 || value==37863)
        {
            error.Text=value==37863 ? T("پورت ۳۷۸۶۳ برای خود محافظ رزرو شده است.","Port 37863 is reserved for the protector.") :
                T("یک پورت بین ۱ تا ۶۵۵۳۵ وارد کنید.","Enter a port between 1 and 65535.");
            port.Focus();
            return;
        }

        try
        {
            Result=new ConnectionSettings { XrayConfig=Path.GetFullPath(file), XrayPort=value };
            Result.Save();
            ConnectionSettings.SetStartup(startup.Checked);
            DialogResult=DialogResult.OK;
            Close();
        }
        catch (Exception)
        {
            error.Text=T("ذخیرهٔ تنظیم اتصال یا اجرای خودکار ممکن نشد.","Could not save the connection or startup settings.");
        }
    }
}

internal sealed class RouteIpDialog : ThemeWindow
{
    private sealed class RouteView
    {
        internal readonly Plate Panel;
        internal TextBox Ip;
        internal Label Title, Country, State;
        internal ActionButton Copy;
        internal Tone Tone;
        internal RouteView(Plate panel) { Panel=panel; }
    }

    private readonly RouteView guard, direct;
    private readonly ActionButton refresh;
    private readonly Label explanation;
    private readonly int configuredPort;

    internal RouteIpDialog(int configuredPort=10808) : base("IP و کشور مسیرها","IP and network routes",784,486,684,452,true)
    {
        this.configuredPort=configuredPort;
        Mark(Stage,Glyph.Globe,704,23,48).Anchor=AnchorStyles.Top|AnchorStyles.Right;
        var title=LabelAt(Stage,"IP و کشور مسیرها","IP and network routes",30,18,653,42,23,true);
        title.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        var lead=LabelAt(Stage,"IP عمومی و کشور هر مسیر از طریق Cloudflare بررسی می‌شود.",
            "Cloudflare reports the public IP address and country for each route.",30,65,653,29,11,false,Tone.Muted);
        lead.Anchor=title.Anchor;
        explanation=lead;

        guard=AddRoute(398,"پراکسی محافظ Claude","Claude Protector proxy");
        direct=AddRoute(28,"مسیر مستقیم ایران و شبکهٔ داخلی","Direct route for Iran and local networks");
        Stage.SizeChanged+=delegate { LayoutRoutes(); };
        Load+=delegate { LayoutRoutes(); };
        var systemTimeZone=LabelAt(Stage,"","",28,348,728,29,11,false,Tone.Muted);
        systemTimeZone.Anchor=title.Anchor;
        Action updateSystemTimeZone=delegate {
            TimeZoneInfo zone=TimeZoneInfo.Local;
            TimeSpan offset=zone.GetUtcOffset(DateTime.UtcNow);
            string sign=offset<TimeSpan.Zero ? "-" : "+";
            string utc="UTC"+sign+offset.Duration().ToString(@"hh\:mm",CultureInfo.InvariantCulture);
            string value=zone.Id+" ("+utc+")";
            systemTimeZone.Text=T("منطقهٔ زمانی ویندوز  \u200e"+value+"\u200e","Windows time zone  "+value);
        };
        AddStyle(updateSystemTimeZone);
        Rule(Stage,28,399,728);
        refresh=ActionAt(Stage,"بررسی دوباره","Check again",Glyph.Refresh,566,417,190,43,ActionStyle.Primary);
        refresh.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        refresh.Click+=async delegate { updateSystemTimeZone(); await UpdateRoutes(); };
        var close=ActionAt(Stage,"بستن","Close",Glyph.Close,431,417,123,43);
        close.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        close.DialogResult=DialogResult.Cancel;
        CancelButton=close;
        ActiveControl=close;
        Shown+=async delegate { await UpdateRoutes(); };
    }

    protected override void AfterTheme() { if (guard!=null && direct!=null) LayoutRoutes(); }

    private void LayoutRoutes()
    {
        double scale=CurrentAutoScaleDimensions.Width/96.0;
        int inset=(int)Math.Round(28*scale), gap=(int)Math.Round(14*scale);
        int width=Math.Max(0,(Stage.ClientSize.Width-inset*2-gap)/2);
        if (width==0) return;
        int opposite=inset+width+gap;
        direct.Panel.Left=IsEnglishLayout ? opposite : inset;
        direct.Panel.Width=width;
        guard.Panel.Left=IsEnglishLayout ? inset : opposite;
        guard.Panel.Width=width;
    }

    private RouteView AddRoute(int x,string titleFa,string titleEn)
    {
        var card=Box(Stage,x,114,356,225);
        var view=new RouteView(card);
        var title=LabelAt(card,titleFa,titleEn,17,14,322,37,13,true);
        view.Title=title;
        title.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        var ipLabel=LabelAt(card,"IPv4 عمومی","Public IPv4",177,56,162,25,10,false,Tone.Muted);
        ipLabel.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        var field=Box(card,16,87,324,49,3);
        field.Anchor=title.Anchor;
        KeepChildrenInPlace(field);
        view.Ip=new TextBox {
            Bounds=new Rectangle(12,8,258,35), AutoSize=false, BorderStyle=BorderStyle.None, ReadOnly=true,
            Multiline=true, WordWrap=true,
            RightToLeft=RightToLeft.No, Font=new Font("Consolas",12,FontStyle.Bold), Text="—",
            Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right
        };
        field.Controls.Add(view.Ip);
        view.Copy=ActionAt(field,"","",Glyph.Copy,280,5,39,39,ActionStyle.Quiet);
        view.Copy.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        Tooltip(view.Copy,"کپی IP مسیر","Copy route IP address");
        view.Copy.Click+=delegate { CopyIp(view); };
        view.Copy.Enabled=false;
        var countryLabel=LabelAt(card,"کشور","Country",17,148,322,25,10,false,Tone.Muted);
        countryLabel.Anchor=title.Anchor;
        view.Country=LabelAt(card,"—","—",17,171,322,30,14,true,fixedLtr:true);
        view.Country.Anchor=title.Anchor;
        view.State=LabelAt(card,"","",17,53,135,28,9.25f,true,Tone.Muted,false);
        view.State.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        AddStyle(delegate {
            view.Ip.BackColor=Preferences.Colors.Field; view.Ip.ForeColor=Preferences.Colors.Ink;
            view.Ip.AccessibleName=T("IPv4 عمومی ","Public IPv4 for ")+T(titleFa,titleEn);
            view.Country.TextAlign=Preferences.English ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight;
            view.State.ForeColor=Preferences.Colors.Resolve(view.Tone);
        });
        return view;
    }

    private void CopyIp(RouteView view)
    {
        IPAddress parsed;
        if (!IPAddress.TryParse(view.Ip.Text,out parsed)) return;
        try
        {
            Clipboard.SetDataObject(view.Ip.Text,true,4,30);
            Toast(T("آدرس IP کپی شد.","IP address copied."),Tone.Good);
        }
        catch (ExternalException)
        {
            Toast(T("کپی آدرس IP ممکن نشد.","Could not copy the IP address."),Tone.Bad);
        }
    }

    private async Task UpdateRoutes()
    {
        if (!refresh.Enabled) return;
        refresh.Enabled=false;
        refresh.Text=T("در حال بررسی…","Checking…");
        guard.Title.Text=T("پراکسی محافظ Claude","Claude Protector proxy");
        explanation.Text=T("IP عمومی و کشور هر مسیر از طریق Cloudflare بررسی می‌شود.",
            "Cloudflare reports the public IP address and country for each route.");
        var measurements=new[] {
            UpdateGuardRoute(),
            UpdateRoute(RouteIpMeasure.MeasureDirect,direct)
        };
        await Task.WhenAll(measurements);
        if (!IsDisposed) {
            refresh.Text=T("بررسی دوباره","Check again");
            refresh.Enabled=true;
        }
    }

    private async Task UpdateGuardRoute()
    {
        ClearRoute(guard);
        int claudeProxy=ProtectorProxyStatus.ClaudeCodeProxyPort();
        bool usesConfiguredProxy=claudeProxy>0 && claudeProxy!=37863;
        if (usesConfiguredProxy) {
            guard.Title.Text=T("پراکسی Claude Code","Claude Code proxy");
            explanation.Text=T("این آزمون از همان پراکسی محلی تنظیم‌شده برای Claude Code استفاده می‌کند.",
                "The test uses the local proxy configured for Claude Code.");
        }
        try
        {
            var data=await Task.Run(() => usesConfiguredProxy ?
                RouteIpMeasure.MeasureLocalProxy(claudeProxy) : RouteIpMeasure.MeasureGuard());
            if (!IsDisposed) DisplayRoute(guard,data);
            return;
        }
        catch (Exception) { if (IsDisposed) return; }

        try
        {
            var data=await Task.Run(() => {
                int port=ProtectorProxyStatus.FindWorkingPort(configuredPort);
                if (port==0) throw new IOException("No working local Xray HTTP proxy.");
                return RouteIpMeasure.MeasureLocalProxy(port);
            });
            if (IsDisposed) return;
            guard.Title.Text=T("خروجی پراکسی v2rayN","v2rayN proxy egress");
            explanation.Text=usesConfiguredProxy ?
                T("آزمون پراکسی تنظیم‌شدهٔ Claude Code ناموفق بود. این IP از پراکسی فعال v2rayN است.",
                    "The configured Claude Code proxy test failed. This IP is from the active v2rayN proxy.") :
                T("آزمون ورودی محافظ ناموفق بود. این IP از پراکسی فعال v2rayN است.",
                    "The protector proxy test failed. This IP is from the active v2rayN proxy.");
            DisplayRoute(guard,data);
            SetState(guard,T("● پراکسی جایگزین","● Fallback proxy"),Tone.Warn);
        }
        catch (Exception)
        {
            if (!IsDisposed) SetState(guard,T("● در دسترس نیست","● Unavailable"),Tone.Bad);
        }
    }

    private void SetState(RouteView view,string text,Tone tone)
    {
        view.Tone=tone;
        Status(view.State,text,tone);
    }

    private void ClearRoute(RouteView view)
    {
        view.Ip.Text="—";
        view.Country.Text="—";
        view.Copy.Enabled=false;
        SetState(view,T("○ در حال بررسی","○ Checking"),Tone.Muted);
    }

    private void DisplayRoute(RouteView view,RouteIpResult data)
    {
        view.Ip.Text=data.Address;
        view.Ip.Select(0,0);
        view.Country.Text=data.Country=="نامشخص" ? T("نامشخص","Unknown") : data.Country;
        view.Copy.Enabled=true;
        SetState(view,T("● در دسترس","● Available"),Tone.Good);
    }

    private async Task UpdateRoute(Func<RouteIpResult> measure,RouteView view)
    {
        ClearRoute(view);
        try
        {
            var data=await Task.Run(measure);
            if (IsDisposed) return;
            DisplayRoute(view,data);
        }
        catch (Exception)
        {
            if (!IsDisposed) SetState(view,T("● در دسترس نیست","● Unavailable"),Tone.Bad);
        }
    }
}
