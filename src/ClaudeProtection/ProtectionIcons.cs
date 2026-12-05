using System;
using System.Drawing;
using System.Windows.Forms;

internal static class ProtectionIcons
{
    private static readonly Lazy<Icon> onWindow=new Lazy<Icon>(() => Load(true,SystemInformation.IconSize));
    private static readonly Lazy<Icon> offWindow=new Lazy<Icon>(() => Load(false,SystemInformation.IconSize));
    private static readonly Lazy<Icon> onTray=new Lazy<Icon>(() => Load(true,SystemInformation.SmallIconSize));
    private static readonly Lazy<Icon> offTray=new Lazy<Icon>(() => Load(false,SystemInformation.SmallIconSize));
    private static readonly Lazy<Icon> onEmblem=new Lazy<Icon>(() => Load(true,new Size(64,64)));
    private static readonly Lazy<Icon> offEmblem=new Lazy<Icon>(() => Load(false,new Size(64,64)));

    internal static bool Active { get; set; }
    internal static Icon Window { get { return (Active ? onWindow : offWindow).Value; } }
    internal static Icon Tray { get { return (Active ? onTray : offTray).Value; } }
    internal static Icon Emblem(bool active) { return (active ? onEmblem : offEmblem).Value; }

    private static Icon Load(bool active,Size size)
    {
        using(var stream=Program.Resource(active ? "ProtectionOn" : "ProtectionOff"))
            return new Icon(stream,size);
    }
}

internal sealed class ProtectionMark : Control
{
    private bool active;

    internal ProtectionMark()
    {
        DoubleBuffered=true;
        TabStop=false;
        AccessibleRole=AccessibleRole.Graphic;
    }

    internal bool Active
    {
        get { return active; }
        set
        {
            if(active==value) return;
            active=value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int size=Math.Min(Width,Height)-3;
        if(size<1) return;
        e.Graphics.DrawIcon(ProtectionIcons.Emblem(active),
            new Rectangle((Width-size)/2,(Height-size)/2,size,size));
    }
}
