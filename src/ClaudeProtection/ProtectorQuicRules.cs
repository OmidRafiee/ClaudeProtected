using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class ProtectorQuicRules
{
    private const string RulesKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    internal static string ExecutablePath(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(new[]{ '\"','\r','\n','\0' })>=0) return null;
        try
        {
            string path=Path.GetFullPath(text.Trim());
            if (!ProtectorProcesses.IsClaudeName(Path.GetFileNameWithoutExtension(path)) ||
                !string.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(@"\\",StringComparison.Ordinal)) return null;
            return path;
        }
        catch (Exception) { return null; }
    }

    private static string RuleName(string path)
    {
        using (var sha=SHA256.Create())
            return "Claude Protector QUIC " + BitConverter.ToString(
                sha.ComputeHash(Encoding.Unicode.GetBytes(path.ToUpperInvariant()))).Replace("-","").Substring(0,24);
    }

    internal static bool? IsInstalled(string path)
    {
        try
        {
            using (var rules=Registry.LocalMachine.OpenSubKey(RulesKey))
            {
                if (rules==null) return null;
                string name="Name="+RuleName(path);
                foreach (string key in rules.GetValueNames())
                {
                    string value=rules.GetValue(key) as string;
                    if (value==null) continue;
                    var fields=value.Split('|');
                    if (!fields.Contains(name,StringComparer.OrdinalIgnoreCase)) continue;
                    if (new[]{ "Active=TRUE","Action=Block","Dir=Out","Protocol=17","RPort=443","App="+path }
                        .All(field => fields.Contains(field,StringComparer.OrdinalIgnoreCase))) return true;
                }
                return false;
            }
        }
        catch (Exception) { return null; }
    }

    internal static int ChangeRule(bool enable,string input)
    {
        string path=ExecutablePath(input);
        if (path==null || (enable && !File.Exists(path))) return 2;
        bool? active=IsInstalled(path);
        if (active==enable) return 0;
        if (active==null) return 3;
        if (enable && File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"installed.mode")))
        {
            try
            {
                string data = Program.DataFolder;
                Directory.CreateDirectory(data);
                File.AppendAllLines(Path.Combine(data,"owned-quic.txt"),new[]{path});
            }
            catch (Exception) { return 6; }
        }
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"netsh.exe"),
            "advfirewall firewall " + (enable ? "add" : "delete") + " rule name=\""+RuleName(path)+
            "\" dir=out protocol=UDP remoteport=443 program=\""+path+"\""+
            (enable ? " action=block enable=yes profile=any" : "")) { UseShellExecute=false,CreateNoWindow=true };
        try
        {
            using (var child=Process.Start(start))
                if (!child.WaitForExit(12000) || child.ExitCode!=0) return 4;
            return IsInstalled(path)==enable ? 0 : 5;
        }
        catch (Exception) { return 4; }
    }

    internal static bool RequestRule(bool enable,string path)
    {
        var start=new ProcessStartInfo(Application.ExecutablePath,
            (enable ? "--quic-on \"" : "--quic-off \"")+path+"\"") {
            Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden
        };
        try
        {
            using (var child=Process.Start(start))
            {
                child.WaitForExit();
                return child.ExitCode==0;
            }
        }
        catch (Exception) { return false; }
    }
}

internal sealed class QuicRuleDialog : ThemeWindow
{
    private readonly TextBox executable;
    private readonly Label status;
    private readonly ActionButton browse, enable, remove;
    private bool busy;

    internal QuicRuleDialog() : base("محدود کردن QUIC","Limit Claude QUIC",690,432,650,415,true)
    {
        MinimumSize=new System.Drawing.Size(706,465);
        LabelAt(Stage,"محدود کردن QUIC","Limit Claude QUIC",28,16,634,47,21,true);
        LabelAt(Stage,"مسدودکردن UDP خروجی روی پورت ۴۴۳ برای فایل انتخاب‌شدهٔ Claude.",
            "Block outbound UDP to port 443 for the selected Claude executable.",28,65,634,44,11,false,Tone.Muted);
        var panel=Box(Stage,28,118,634,156);
        LabelAt(panel,"فایل اجرایی Claude","Claude executable",167,12,443,32,12,true);
        browse=ActionAt(panel,"انتخاب فایل…","Browse…",Glyph.Folder,14,12,145,35);
        var field=Box(panel,15,54,604,83,3);
        executable=new TextBox { Bounds=new System.Drawing.Rectangle(12,9,578,61),
            Multiline=true, WordWrap=true, RightToLeft=RightToLeft.No,
            BorderStyle=BorderStyle.None, Font=new System.Drawing.Font("Consolas",10),
            AccessibleName=T("مسیر فایل اجرایی Claude","Claude executable path") };
        field.Controls.Add(executable);
        AddStyle(delegate {
            executable.BackColor=Preferences.Colors.Field;
            executable.ForeColor=Preferences.Colors.Ink;
        });
        try
        {
            string remembered=Path.Combine(Program.DataFolder,"quic-executable.txt");
            if (File.Exists(remembered)) executable.Text=File.ReadAllText(remembered);
            if (executable.Text.Length==0) executable.Text=ProtectorProcesses.DetectedExecutable();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        browse.Click+=delegate {
            using (var picker=new OpenFileDialog { Filter="Windows executable (*.exe)|*.exe",CheckFileExists=true,RestoreDirectory=true }) {
                if (picker.ShowDialog(this)==DialogResult.OK) executable.Text=picker.FileName;
            }
        };
        status=LabelAt(Stage,"","",28,273,634,32,10.5f,true);
        LabelAt(Stage,"قاعده تا زمان حذف دستی باقی می‌ماند. افزودن و حذف به تأیید مدیر ویندوز نیاز دارد.",
            "The rule persists until removed. Adding or removing it requires Windows administrator approval.",
            28,309,634,37,10,false,Tone.Muted);
        Rule(Stage,28,352,634);
        enable=ActionAt(Stage,"افزودن قاعده","Add rule",Glyph.Shield,497,370,165,41,ActionStyle.Primary);
        remove=ActionAt(Stage,"حذف قاعده","Remove rule",Glyph.Undo,323,370,162,41);
        var close=ActionAt(Stage,"بستن","Close",Glyph.Close,182,370,129,41);
        close.DialogResult=DialogResult.Cancel;
        CancelButton=close;
        enable.Click+=async delegate { await UpdateRule(true); };
        remove.Click+=async delegate { await UpdateRule(false); };
        executable.TextChanged+=delegate { PaintRule(); };
        ActiveControl=browse;
        PaintRule();
    }

    protected override void AfterTheme() { if (status!=null && remove!=null) PaintRule(); }

    private void PaintRule()
    {
        string path=ProtectorQuicRules.ExecutablePath(executable.Text);
        bool? installed=path==null ? false : ProtectorQuicRules.IsInstalled(path);
        browse.Enabled=!busy;
        enable.Enabled=!busy && path!=null && File.Exists(path) && installed==false;
        remove.Enabled=!busy && installed==true;
        if (busy) Status(status,T("در انتظار تأیید ویندوز…","Waiting for Windows approval…"),Tone.Muted);
        else if (installed==true)
            Status(status,T("قاعدهٔ محلی مسدودسازی ثبت شده است.","The local block rule is installed."),Tone.Good);
        else if (installed==null)
            Status(status,T("خواندن وضعیت قاعده ممکن نشد.","Could not read the firewall rule."),Tone.Warn);
        else
            Status(status,T("برای این فایل قاعده‌ای از محافظ ثبت نشده است.","No Protector rule is installed for this file."),Tone.Muted);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy && e.CloseReason==CloseReason.UserClosing) e.Cancel=true;
        base.OnFormClosing(e);
    }

    private async Task UpdateRule(bool add)
    {
        string path=ProtectorQuicRules.ExecutablePath(executable.Text);
        if (busy || path==null) return;
        busy=true;
        executable.ReadOnly=true;
        PaintRule();
        bool success=await Task.Run(() => ProtectorQuicRules.RequestRule(add,path));
        if (IsDisposed || Disposing) return;
        busy=false;
        executable.ReadOnly=false;
        PaintRule();
        if (success)
        {
            try
            {
                Directory.CreateDirectory(Program.DataFolder);
                File.WriteAllText(Path.Combine(Program.DataFolder,"quic-executable.txt"),path);
            }
            catch (Exception) { }
            Toast(add ? T("قاعده ثبت شد.","Rule installed.") : T("قاعده حذف شد.","Rule removed."),Tone.Good);
        }
        else Toast(T("تغییر انجام نشد. تأیید مدیر و سیاست فایروال را بررسی کنید.",
            "The change failed. Check administrator approval and firewall policy."),Tone.Warn);
    }
}
