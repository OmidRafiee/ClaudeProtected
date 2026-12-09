using System;
using System.Drawing;
using System.IO;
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
    internal static void SetTaskbarIdentity(IntPtr window)
    {
        IPropertyStore properties = null;
        try
        {
            string icon = TaskbarIconPath();
            Guid interfaceId = typeof(IPropertyStore).GUID;
            Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(window, ref interfaceId, out properties));
            SetTaskbarProperty(properties, 3, icon + ",0");
            // Separate identities let Explorer cache each complete icon independently.
            SetTaskbarProperty(properties, 5, Active ? "ClaudeProtection.Connected" : "ClaudeProtection.Inactive");
        }
        catch (COMException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
            if (properties != null) Marshal.ReleaseComObject(properties);
        }
    }

    private static string TaskbarIconPath()
    {
        string resource = Active ? "ProtectionOn" : "ProtectionOff";
        string path = Path.Combine(Program.DataFolder, resource + ".ico");
        if (File.Exists(path)) return path;

        Directory.CreateDirectory(Program.DataFolder);
        using (var source = Program.Resource(resource))
        using (var target = File.Create(path))
            source.CopyTo(target);
        return path;
    }

    private static void SetTaskbarProperty(IPropertyStore store, uint id, string text)
    {
        var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = id };
        var value = new PropertyValue { Type = 31, String = Marshal.StringToCoTaskMemUni(text) };
        try { store.SetValue(ref key, ref value); }
        finally { Marshal.FreeCoTaskMem(value.String); }
    }

    [StructLayout(LayoutKind.Sequential, Pack=4)]
    private struct PropertyKey { internal Guid Format; internal uint Id; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyValue
    {
        internal ushort Type, Reserved1, Reserved2, Reserved3;
        internal IntPtr String, Padding;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid interfaceId, out IPropertyStore store);

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropertyValue value);
        void SetValue(ref PropertyKey key, ref PropertyValue value);
        void Commit();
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
