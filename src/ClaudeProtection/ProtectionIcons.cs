using System;
using System.Drawing;
using System.Runtime.InteropServices;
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
    internal static readonly int TaskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");

    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);

    internal static void UpdateTaskbar(IntPtr window, string description)
    {
        object instance = null;
        try
        {
            instance = new TaskbarList();
            var taskbar = (ITaskbarList3)instance;
            taskbar.HrInit();
            taskbar.SetOverlayIcon(window, Tray.Handle, description);
        }
        catch (COMException) { }
        finally
        {
            if (instance != null) Marshal.ReleaseComObject(instance);
        }
    }

    [ComImport, Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    private class TaskbarList { }

    // Include inherited slots and all ITaskbarList3 methods preceding SetOverlayIcon.
    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr window);
        void DeleteTab(IntPtr window);
        void ActivateTab(IntPtr window);
        void SetActiveAlt(IntPtr window);
        void MarkFullscreenWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr window, ulong completed, ulong total);
        void SetProgressState(IntPtr window, uint state);
        void RegisterTab(IntPtr tab, IntPtr owner);
        void UnregisterTab(IntPtr tab);
        void SetTabOrder(IntPtr tab, IntPtr before);
        void SetTabActive(IntPtr tab, IntPtr owner, uint flags);
        void ThumbBarAddButtons(IntPtr window, uint count, IntPtr buttons);
        void ThumbBarUpdateButtons(IntPtr window, uint count, IntPtr buttons);
        void ThumbBarSetImageList(IntPtr window, IntPtr images);
        void SetOverlayIcon(IntPtr window, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
    }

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
