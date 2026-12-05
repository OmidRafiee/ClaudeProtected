using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal enum Appearance { System, Light, Dark }
internal enum Tone { Text, Muted, Accent, Good, Warn, Bad }
internal enum Glyph { None, Shield, Link, Activity, Browser, Settings, Globe, Copy, Refresh, Folder, Check, Sun, Moon, Monitor, Undo, Close, Power, Language }
internal enum ActionStyle { Quiet, Outline, Primary, Switch }

internal sealed class Palette
{
    internal readonly Color Canvas, Surface, Field, Border, Ink, Muted, Accent, AccentInk, AccentTint, Good,
        Warn, Bad, Hero, HeroInk, HeroMuted, HeroGood;
    internal Palette(bool dark)
    {
        Canvas = C(dark ? 0x14151B : 0xF5F3EF);
        Surface = C(dark ? 0x1D1F28 : 0xFFFEFC);
        Field = C(dark ? 0x181A22 : 0xF4F2EE);
        Border = C(dark ? 0x393C4C : 0xDCD8E0);
        Ink = C(dark ? 0xF1EFF7 : 0x231F31);
        Muted = C(dark ? 0xB6B5C9 : 0x625E71);
        Accent = C(dark ? 0xBCA9FF : 0x5334A4);
        AccentInk = C(dark ? 0x241645 : 0xFFFFFF);
        AccentTint = C(dark ? 0x302849 : 0xEDE6FA);
        Good = C(dark ? 0x82DCC0 : 0x146B54);
        Warn = C(dark ? 0xFFD095 : 0x80521B);
        Bad = C(dark ? 0xFFB2B7 : 0xA32B40);
        Hero = C(dark ? 0x26223D : 0xE9E1F7);
        HeroInk = C(dark ? 0xF3EDFF : 0x30224A);
        HeroMuted = C(dark ? 0xC7B9E4 : 0x5D4D76);
        HeroGood = C(dark ? 0x8EE4C2 : 0x145D49);
    }

    private static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }

    internal Color Resolve(Tone tone)
    {
        switch (tone)
        {
            case Tone.Muted: return Muted;
            case Tone.Accent: return Accent;
            case Tone.Good: return Good;
            case Tone.Warn: return Warn;
            case Tone.Bad: return Bad;
            default: return Ink;
        }
    }
}

internal static class Preferences
{
    private static string FilePath { get { return Path.Combine(Program.DataFolder, "appearance.txt"); } }
    internal static Appearance Mode = Appearance.System;
    internal static bool English;
    private static bool systemDark = SystemDark;
    internal static bool Dark { get { return Mode == Appearance.Dark || (Mode == Appearance.System && systemDark); } }
    internal static void RefreshSystem() { systemDark=SystemDark; }
    private static bool SystemDark {
        get {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key != null && Equals(key.GetValue("AppsUseLightTheme", 1), 0);
            }
            catch { return false; }
        }
    }
    private static Palette light = new Palette(false), dark = new Palette(true);
    internal static Palette Colors { get { return Dark ? dark : light; } }

    internal static void Load()
    {
        try {
            var values = File.ReadAllLines(FilePath);
            Appearance selected;
            if (values.Length > 0 && Enum.TryParse(values[0], out selected) && Enum.IsDefined(typeof(Appearance), selected))
                Mode = selected;
            English = values.Length > 1 && values[1] == "en";
        }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
    }

    internal static bool Save()
    {
        try {
            Directory.CreateDirectory(Program.DataFolder);
            string pending = FilePath + ".tmp";
            File.WriteAllLines(pending, new[] { Mode.ToString(), English ? "en" : "fa" });
            if (File.Exists(FilePath)) File.Replace(pending, FilePath, null);
            else File.Move(pending, FilePath);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static string T(string persian, string english) { return English ? english : persian; }
    internal static bool Motion {
        get {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics"))
                    return key == null || !Equals(key.GetValue("MinAnimate", "1"), "0");
            }
            catch { return true; }
        }
    }
}

internal static class Marks
{
    // A single 24-unit outline grid for the application's functional icons.
    internal static void Draw(Graphics g, Glyph mark, Rectangle bounds, Color color, float weight = 1.65f)
    {
        if (mark == Glyph.None || bounds.Width < 1) return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(bounds.Left, bounds.Top);
        g.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
        using (var pen = new Pen(color, weight) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            switch (mark)
            {
                case Glyph.Shield:
                    using (var path = new GraphicsPath()) {
                        path.StartFigure(); path.AddBezier(12, 3, 10, 4.5f, 7, 5.7f, 4.5f, 6);
                        path.AddBezier(4.5f, 6, 4, 14, 5, 17.5f, 12, 21);
                        path.AddBezier(12, 21, 19, 17.5f, 20, 14, 19.5f, 6);
                        path.AddBezier(19.5f, 6, 17, 5.7f, 14, 4.5f, 12, 3);
                        g.DrawPath(pen, path);
                    }
                    Line(g,pen,8.5f,12,11,14.5f,15.5f,10); break;
                case Glyph.Link:
                    g.DrawArc(pen, 3, 10, 11, 10, 44, 252); g.DrawArc(pen, 10, 4, 11, 10, 224, 252);
                    Line(g,pen,9,15,15,9); break;
                case Glyph.Activity: Line(g,pen,2,12,7,12,10,5,14,19,17,12,22,12); break;
                case Glyph.Browser:
                    g.DrawRectangle(pen,3,4,18,16); Line(g,pen,3,9,21,9); Line(g,pen,6,6.6f,7,6.6f); break;
                case Glyph.Settings:
                    Line(g,pen,3,6,21,6); Line(g,pen,3,12,21,12); Line(g,pen,3,18,21,18);
                    Line(g,pen,8,3,8,9); Line(g,pen,15,9,15,15); Line(g,pen,10,15,10,21); break;
                case Glyph.Globe:
                    g.DrawEllipse(pen,3,3,18,18); g.DrawEllipse(pen,8,3,8,18); Line(g,pen,3,12,21,12); break;
                case Glyph.Copy:
                    Line(g,pen,6,16,3,16,3,3,16,3,16,6); g.DrawRectangle(pen,8,8,13,13); break;
                case Glyph.Refresh:
                    g.DrawArc(pen,4,4,16,16,28,292); Line(g,pen,20,3,20,9,14,9); break;
                case Glyph.Folder: Line(g,pen,3,19,3,5,10,5,12,8,21,8,21,19,3,19); break;
                case Glyph.Check: Line(g,pen,4,12,10,18,20,6); break;
                case Glyph.Sun:
                    g.DrawEllipse(pen,8,8,8,8);
                    for (int i=0;i<8;i++) { double angle=i*Math.PI/4; float x=(float)Math.Cos(angle),y=(float)Math.Sin(angle);
                        Line(g,pen,12+7*x,12+7*y,12+9.5f*x,12+9.5f*y); } break;
                case Glyph.Moon:
                    using (var path = new GraphicsPath()) {
                        path.AddBezier(19.5f,15,12,17,7,10,10,3); path.AddBezier(10,3,1,6,3,18,10,20);
                        path.AddBezier(10,20,14,21,18,19,19.5f,15); g.DrawPath(pen,path);
                    } break;
                case Glyph.Monitor: g.DrawRectangle(pen,3,4,18,13); Line(g,pen,12,17,12,21,8,21,16,21); break;
                case Glyph.Undo: g.DrawArc(pen,5,6,15,14,220,241); Line(g,pen,5,4,5,11,12,11); break;
                case Glyph.Close: Line(g,pen,6,6,18,18); Line(g,pen,18,6,6,18); break;
                case Glyph.Power: g.DrawArc(pen,4,5,16,16,-65,310); Line(g,pen,12,2,12,11); break;
                case Glyph.Language: Line(g,pen,2,5,13,5); Line(g,pen,7.5f,2,7.5f,5);
                    g.DrawArc(pen,2,4,9,9,0,85); Line(g,pen,4,8,11,14); Line(g,pen,13,21,17.5f,10,22,21);
                    Line(g,pen,15,18,20,18); break;
            }
        }
        g.Restore(state);
    }

    private static void Line(Graphics g, Pen pen, params float[] coordinates)
    {
        var points = new PointF[coordinates.Length/2];
        for (int i=0;i<points.Length;i++) points[i]=new PointF(coordinates[2*i],coordinates[2*i+1]);
        g.DrawLines(pen,points);
    }

    internal static GraphicsPath Round(RectangleF r, float d)
    {
        var p = new GraphicsPath();
        d = Math.Min(d, Math.Min(r.Width, r.Height));
        if (d <= 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left,r.Top,d,d,180,90); p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        p.CloseFigure();
        return p;
    }
}

internal sealed class Plate : Panel
{
    internal int Role;
    internal Plate(int role)
    {
        Role = role;
        DoubleBuffered = true;
        TabStop = false;
    }
    internal Color Fill(Palette p) { return Role == 2 ? p.Hero : Role == 3 ? p.Field : p.Surface; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent != null ? Parent.BackColor : Preferences.Colors.Canvas);
        var p = Preferences.Colors;
        float dpi = e.Graphics.DpiX / 96f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = Marks.Round(new RectangleF(.5f,.5f,Width-1,Height-1),20*dpi))
        using (var fill = new SolidBrush(Fill(p)))
        using (var outline = new Pen(p.Border))
        {
            e.Graphics.FillPath(fill,shape);
            if (Role != 2) e.Graphics.DrawPath(outline,shape);
        }
    }
}

internal sealed class ActionButton : Button
{
    private bool hover, pressed;
    private readonly Timer timer = new Timer { Interval = 15 };
    private float level;
    internal Glyph Glyph;
    internal ActionStyle Style;
    internal bool Selected;
    internal ActionButton(Glyph glyph, ActionStyle style)
    {
        Glyph = glyph; Style = style;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        Font = new Font("Segoe UI", 10.25f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        timer.Tick += delegate {
            level = Math.Max(0, Math.Min(1, level + (hover ? .24f : -.24f)));
            Invalidate();
            if (level == 0 || level == 1) timer.Stop();
        };
    }

    private void Animate(bool over)
    {
        hover = over;
        if (!Preferences.Motion) { level = over ? 1 : 0; Invalidate(); return; }
        timer.Start();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Animate(true); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Animate(false); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); pressed = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private static Color Blend(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R+(b.R-a.R)*t), (int)(a.G+(b.G-a.G)*t), (int)(a.B+(b.B-a.B)*t));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Preferences.Colors;
        Color parent = Parent == null ? p.Canvas : Parent.BackColor;
        bool solid = Style == ActionStyle.Primary;
        bool toggle = Style == ActionStyle.Switch;
        bool boxed = Style == ActionStyle.Outline || toggle;
        Color fill = solid ? p.Accent : Selected && !toggle ? p.AccentTint : boxed ? p.Surface : parent;
        Color ink = solid ? p.AccentInk : Selected && !toggle ? p.Accent : p.Ink;
        if (!Enabled) { ink = p.Muted; fill = parent; }
        else fill = Blend(fill, solid ? p.Ink : p.Accent, pressed ? .19f : .11f * level);
        e.Graphics.Clear(parent);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = e.Graphics.DpiX / 96f;
        float inset = pressed ? 2 : 1;
        using (var round = Marks.Round(new RectangleF(inset,inset,Width-2*inset,Height-2*inset),16*scale))
        using (var brush = new SolidBrush(fill))
        using (var border = new Pen(Focused && Enabled ? p.Accent : p.Border, Focused && Enabled ? 1.5f*scale : 1))
        {
            e.Graphics.FillPath(brush,round);
            if (boxed || Focused) e.Graphics.DrawPath(border,round);
        }
        int unit=(int)Math.Round(16*scale), gap=(int)Math.Round(8*scale);
        var flags=TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix;
        bool rtl=RightToLeft==RightToLeft.Yes;
        if (rtl) flags |= TextFormatFlags.RightToLeft;
        int textWidth = Text.Length == 0 ? 0 : TextRenderer.MeasureText(e.Graphics,Text,Font,new Size(2048,Height),flags).Width;
        int iconWidth=toggle ? (int)Math.Round(33*scale) : Glyph==Glyph.None ? 0 : unit;
        int span=Math.Min(Width-10,textWidth+iconWidth+(textWidth>0 && iconWidth>0 ? gap : 0));
        int left=(Width-span)/2;
        int iconX=rtl && textWidth>0 ? left+span-iconWidth : left;
        int labelX=rtl || iconWidth==0 ? left : left+iconWidth+gap;
        int labelWidth=Math.Min(textWidth+2,span-(iconWidth==0 ? 0 : iconWidth+gap));
        if (toggle)
        {
            int trackHeight=(int)Math.Round(18*scale), y=(Height-trackHeight)/2;
            using (var track=Marks.Round(new RectangleF(iconX,y,iconWidth,trackHeight),trackHeight))
            using (var trackInk=new SolidBrush(Selected ? p.Accent : p.Muted))
            using (var dot=new SolidBrush(Selected ? p.AccentInk : p.Surface))
            {
                e.Graphics.FillPath(trackInk,track);
                int inner=trackHeight-6, knob=Selected ? iconX+iconWidth-inner-3 : iconX+3;
                e.Graphics.FillEllipse(dot,knob,y+3,inner,inner);
            }
        }
        else if (iconWidth>0)
            Marks.Draw(e.Graphics,Glyph,new Rectangle(iconX,(Height-unit)/2,unit,unit),ink);
        if (textWidth>0 && labelWidth>0)
            TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(labelX,0,labelWidth,Height),ink,flags);
    }

    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
}

internal sealed class MarkView : Control
{
    private readonly Glyph glyph;
    internal MarkView(Glyph glyph) { this.glyph = glyph; DoubleBuffered = true; TabStop = false; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var p=Preferences.Colors;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        int d=Math.Min(Width,Height)-3;
        if (d<6) return;
        using (var path=Marks.Round(new RectangleF(1,1,d,d),d*.39f))
        using (var brush=new SolidBrush(p.AccentTint)) e.Graphics.FillPath(brush,path);
        int inset=(int)(d*.25f);
        Marks.Draw(e.Graphics,glyph,new Rectangle(inset+1,inset+1,d-2*inset,d-2*inset),p.Accent);
    }
}

internal sealed class StartupChoice : CheckBox
{
    internal StartupChoice()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        FlatStyle=FlatStyle.Flat;
        Cursor=Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p=Preferences.Colors;
        e.Graphics.Clear(Parent.BackColor);
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        float s=e.Graphics.DpiX/96f;
        int side=(int)Math.Round(19*s), gap=(int)Math.Round(11*s);
        int top=(Height-side)/2;
        bool rtl=RightToLeft==RightToLeft.Yes;
        int left=rtl ? Width-side-1 : 1;
        using (var shape=Marks.Round(new RectangleF(left,top,side,side),6*s))
        using (var fill=new SolidBrush(Checked ? p.Accent : p.Surface))
        using (var outline=new Pen(Focused ? p.Accent : p.Muted))
        {
            e.Graphics.FillPath(fill,shape);
            e.Graphics.DrawPath(outline,shape);
        }
        if (Checked) Marks.Draw(e.Graphics,Glyph.Check,new Rectangle(left+2,top+2,side-4,side-4),p.AccentInk,2);
        var textBounds=new Rectangle(rtl ? 0 : side+gap,0,Width-side-gap-1,Height);
        var flags=TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
        if (rtl) flags|=TextFormatFlags.RightToLeft|TextFormatFlags.Right;
        TextRenderer.DrawText(e.Graphics,Text,Font,textBounds,p.Ink,flags);
    }
}

internal class ThemeWindow : Form
{
    private readonly List<Action> style = new List<Action>();
    private readonly Timer themePoll=new Timer { Interval=900 };
    private readonly Timer toastTimer=new Timer { Interval=3800 };
    private readonly Timer fade=new Timer { Interval=15 };
    private readonly ToolTip tips=new ToolTip { InitialDelay=420, ReshowDelay=100 };
    private readonly List<KeyValuePair<Control,string[]>> strings = new List<KeyValuePair<Control,string[]>>();
    private readonly Label toast;
    private readonly HashSet<Control> fixedChildGroups=new HashSet<Control>();
    private bool englishLayout;
    private bool dark;
    private Tone toastTone;
    protected Panel Stage;
    protected bool IsDark { get { return dark; } }
    protected bool IsEnglishLayout { get { return englishLayout; } }
    protected static string T(string fa,string en) { return Preferences.T(fa,en); }

    protected ThemeWindow(string fa,string en,int w,int h,int minWidth,int minHeight,bool modal)
    {
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(w,h);
        MinimumSize = new Size(minWidth,minHeight);
        StartPosition = modal ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        ShowInTaskbar = !modal; MinimizeBox = !modal; MaximizeBox = !modal;
        Icon = ProtectionIcons.Window;
        Bind(this,fa,en);
        Stage = new Panel { Dock=DockStyle.Fill, AutoScroll=true, TabStop=false };
        Controls.Add(Stage);
        toast = new Label { Visible=false, Height=34, Padding=new Padding(8,0,8,0), Font=new Font("Segoe UI",10.25f,FontStyle.Bold),
            TextAlign=ContentAlignment.MiddleCenter, AccessibleRole=AccessibleRole.StatusBar, AutoEllipsis=false };
        Controls.Add(toast);
        toastTimer.Tick += delegate { toastTimer.Stop(); toast.Hide(); };
        themePoll.Tick += delegate {
            if (Preferences.Mode==Appearance.System) Preferences.RefreshSystem();
            if (dark != Preferences.Dark) ChangeTheme();
        };
        fade.Tick += delegate {
            Opacity=Math.Min(1,Opacity+.05);
            if (Opacity==1) fade.Stop();
        };
        VisibleChanged += delegate {
            if (IsDisposed || Disposing) return;
            if (Visible) { Preferences.RefreshSystem(); ApplyTheme(); themePoll.Start(); }
            else { themePoll.Stop(); fade.Stop(); Opacity=1; }
        };
        Resize += delegate { PositionToast(); };
        Load += delegate {
            Stage.AutoScrollMinSize=new Size(0,Math.Max(0, (int)Math.Round(h * CurrentAutoScaleDimensions.Width / 96f)));
            if (modal && Preferences.Motion) { Opacity=.88; fade.Start(); }
        };
    }

    protected void Bind(Control control,string fa,string en)
    {
        strings.Add(new KeyValuePair<Control,string[]>(control,new[]{fa,en}));
        control.Text=T(fa,en);
    }

    protected void AddStyle(Action action) { style.Add(action); action(); }

    protected void ApplyLanguage()
    {
        foreach (var binding in strings) binding.Key.Text=T(binding.Value[0],binding.Value[1]);
        ApplyTheme();
    }

    protected virtual void AfterTheme() {}

    protected void ChangeTheme()
    {
        bool changed=dark!=Preferences.Dark;
        ApplyTheme();
        if (changed && Visible && Preferences.Motion) { Opacity=.95; fade.Start(); }
    }

    internal void ApplyTheme()
    {
        dark=Preferences.Dark;
        var p=Preferences.Colors;
        BackColor=Stage.BackColor=p.Canvas;
        ForeColor=p.Ink;
        foreach (var action in style) action();
        if (englishLayout!=Preferences.English) {
            englishLayout=Preferences.English;
            MirrorChildren(Stage);
        }
        toast.RightToLeft=Preferences.English ? RightToLeft.No : RightToLeft.Yes;
        toast.BackColor=p.AccentTint;
        toast.ForeColor=p.Resolve(toastTone);
        ApplyTitleBar();
        AfterTheme();
        Invalidate(true);
    }

    protected void KeepChildrenInPlace(Control group) { fixedChildGroups.Add(group); }

    private void MirrorChildren(Control parent)
    {
        if (fixedChildGroups.Contains(parent) || parent.Controls.Count==0) return;
        int width=parent.ClientSize.Width;
        parent.SuspendLayout();
        try
        {
            foreach (Control child in parent.Controls)
            {
                MirrorChildren(child);
                var anchors=child.Anchor;
                var mirrored=anchors & ~(AnchorStyles.Left | AnchorStyles.Right);
                if ((anchors & AnchorStyles.Left)!=0) mirrored|=AnchorStyles.Right;
                if ((anchors & AnchorStyles.Right)!=0) mirrored|=AnchorStyles.Left;
                child.Left=width-child.Right;
                if (anchors!=mirrored) child.Anchor=mirrored;
            }
        }
        finally { parent.ResumeLayout(false); }
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyTitleBar(); }
    protected override void OnShown(EventArgs e) { base.OnShown(e); ApplyTheme(); }

    [DllImport("dwmapi.dll", PreserveSig=true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);

    private void ApplyTitleBar()
    {
        if (!IsHandleCreated) return;
        int flag=Preferences.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(Handle,20,ref flag,4)!=0) DwmSetWindowAttribute(Handle,19,ref flag,4);
        var p=Preferences.Colors;
        int caption=ColorTranslator.ToWin32(p.Canvas), text=ColorTranslator.ToWin32(p.Ink), corner=2;
        DwmSetWindowAttribute(Handle,35,ref caption,4);
        DwmSetWindowAttribute(Handle,36,ref text,4);
        DwmSetWindowAttribute(Handle,33,ref corner,4);
    }

    protected Label LabelAt(Control parent,string fa,string en,int x,int y,int w,int h,float size,
        bool bold=false,Tone tone=Tone.Text,bool leading=true,bool fixedLtr=false)
    {
        var l=new Label { Font=new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular), UseMnemonic=false,
            Bounds=new Rectangle(x,y,w,h), BackColor=Color.Transparent };
        Bind(l,fa,en);
        AddStyle(delegate {
            l.ForeColor=Preferences.Colors.Resolve(tone);
            bool rtl=!fixedLtr && !Preferences.English;
            l.RightToLeft=rtl ? RightToLeft.Yes : RightToLeft.No;
            l.TextAlign=leading ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight;
        });
        parent.Controls.Add(l);
        return l;
    }

    protected static void Status(Label label,string value,Tone tone)
    {
        label.Text=value;
        label.ForeColor=Preferences.Colors.Resolve(tone);
    }

    protected Plate Box(Control parent,int x,int y,int w,int h,int role=1)
    {
        var c=new Plate(role) { Bounds=new Rectangle(x,y,w,h) };
        AddStyle(delegate { c.BackColor=c.Fill(Preferences.Colors); });
        parent.Controls.Add(c);
        return c;
    }

    protected void Rule(Control parent,int x,int y,int w)
    {
        var rule=new Panel { Bounds=new Rectangle(x,y,w,1), Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top };
        AddStyle(delegate { rule.BackColor=Preferences.Colors.Border; });
        parent.Controls.Add(rule);
    }

    protected ActionButton ActionAt(Control parent,string fa,string en,Glyph icon,int x,int y,int w,int h,
        ActionStyle style=ActionStyle.Outline)
    {
        var b=new ActionButton(icon,style) { Bounds=new Rectangle(x,y,w,h) };
        Bind(b,fa,en);
        AddStyle(delegate { b.RightToLeft=Preferences.English ? RightToLeft.No : RightToLeft.Yes; });
        parent.Controls.Add(b);
        return b;
    }

    protected void Tooltip(Control control,string fa,string en)
    {
        AddStyle(delegate { var label=T(fa,en); tips.SetToolTip(control,label); control.AccessibleName=label; });
    }

    protected MarkView Mark(Control parent,Glyph icon,int x,int y,int d)
    {
        var m=new MarkView(icon){ Bounds=new Rectangle(x,y,d,d) };
        parent.Controls.Add(m);
        return m;
    }

    protected void Toast(string message,Tone tone)
    {
        toastTone=tone;
        toast.Text=message;
        toast.BackColor=Preferences.Colors.AccentTint;
        toast.ForeColor=Preferences.Colors.Resolve(tone);
        PositionToast();
        toast.Show();
        toast.BringToFront();
        toastTimer.Stop();
        toastTimer.Start();
    }

    private void PositionToast()
    {
        if (toast==null) return;
        int w=Math.Min(Math.Max(0,ClientSize.Width-56),Math.Max(240,TextRenderer.MeasureText(toast.Text,toast.Font).Width+38));
        toast.SetBounds((ClientSize.Width-w)/2,Math.Max(0,ClientSize.Height-62),w,42);
    }

    protected void Notice(string title,string message,Tone tone)
    {
        using (var prompt=new MessageSheet(title,message,tone,false)) prompt.ShowDialog(this);
    }

    protected bool Ask(string title,string message)
    {
        using (var prompt=new MessageSheet(title,message,Tone.Accent,true)) return prompt.ShowDialog(this)==DialogResult.OK;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { themePoll.Dispose(); toastTimer.Dispose(); fade.Dispose(); tips.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class ProtectorMenuRenderer : ToolStripProfessionalRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    { e.Graphics.Clear(Preferences.Colors.Surface); }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) {}

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using (var pen=new Pen(Preferences.Colors.Border))
            e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        using (var brush=new SolidBrush(Preferences.Colors.AccentTint))
            e.Graphics.FillRectangle(brush,new Rectangle(2,0,e.Item.Width-4,e.Item.Height));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor=Preferences.Colors.Ink;
        base.OnRenderItemText(e);
    }
}

internal sealed class MessageSheet : ThemeWindow
{
    internal MessageSheet(string title,string message,Tone tone,bool twoActions)
        : base("محافظ Claude","Claude Protector",530,248,430,245,true)
    {
        MinimumSize=new Size(445,250);
        var titleText=LabelAt(Stage,title,title,28,22,474,42,18,true,tone);
        titleText.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        var detail=LabelAt(Stage,message,message,28,73,474,83,11);
        detail.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        Rule(Stage,28,170,474);
        var ok=ActionAt(Stage,twoActions ? "ادامه" : "فهمیدم",twoActions ? "Continue" : "OK",Glyph.Check,368,187,134,42,ActionStyle.Primary);
        ok.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        ok.DialogResult=DialogResult.OK;
        if (twoActions) {
            var cancel=ActionAt(Stage,"انصراف","Cancel",Glyph.Close,221,187,135,42);
            cancel.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            cancel.DialogResult=DialogResult.Cancel;
            CancelButton=cancel; ActiveControl=cancel;
        } else { CancelButton=ok; ActiveControl=ok; }
        AcceptButton=ok;
    }
}
