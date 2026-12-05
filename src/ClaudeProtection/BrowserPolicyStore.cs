using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal sealed class BrowserPolicyStore
{
    private const string Chrome = @"SOFTWARE\Policies\Google\Chrome";
    private const string Edge = @"SOFTWARE\Policies\Microsoft\Edge";
    private const string Firefox = @"SOFTWARE\Policies\Mozilla\Firefox";
    private const string FirefoxProxy = Firefox + @"\Proxy";
    private readonly string snapshotPath;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();

    public sealed class PolicyValue
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public string[] Values { get; set; }

        internal bool SameAs(PolicyValue other)
        {
            return string.Equals(Kind, other.Kind, StringComparison.Ordinal) &&
                (Values ?? new string[0]).SequenceEqual(other.Values ?? new string[0], StringComparer.Ordinal);
        }
    }

    public sealed class Snapshot
    {
        public List<PolicyValue> Before { get; set; }
        public List<PolicyValue> Applied { get; set; }
        public bool RestoreRequested { get; set; }
    }

    internal BrowserPolicyStore(string folder)
    {
        snapshotPath = Path.Combine(folder, "browser-policy-backup.json");
    }

    internal bool CanRestore { get { return File.Exists(snapshotPath); } }

    private static PolicyValue Entry(string key, string name, RegistryValueKind kind, params string[] values)
    {
        return new PolicyValue { Key = key, Name = name, Kind = kind.ToString(), Values = values };
    }

    private static PolicyValue Read(RegistryKey root, PolicyValue item)
    {
        using (var key = root.OpenSubKey(item.Key, false))
        {
            if (key == null || !key.GetValueNames().Contains(item.Name, StringComparer.OrdinalIgnoreCase))
                return new PolicyValue { Key = item.Key, Name = item.Name };

            var kind = key.GetValueKind(item.Name);
            object raw = key.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            switch (kind)
            {
                case RegistryValueKind.MultiString: return Entry(item.Key, item.Name, kind, (string[])raw);
                case RegistryValueKind.Binary:
                case RegistryValueKind.None: return Entry(item.Key, item.Name, kind, Convert.ToBase64String((byte[])raw));
                case RegistryValueKind.DWord:
                case RegistryValueKind.QWord:
                    return Entry(item.Key, item.Name, kind, Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture));
                case RegistryValueKind.ExpandString:
                case RegistryValueKind.String: return Entry(item.Key, item.Name, kind, (string)raw);
                default: throw new InvalidDataException("Unsupported registry value kind: " + kind);
            }
        }
    }

    private List<PolicyValue> Desired()
    {
        const string pac = @"function FindProxyForURL(url,host) {
  host = host.toLowerCase().replace(/\.$/, '');
  var zones = ['claude.ai','claude.com','anthropic.com','claudeusercontent.com','cluade.ir','claude.ir'];
  for (var i = 0; i < zones.length; i++) {
    var suffix = '.' + zones[i];
    if (host === zones[i] || (host.length > suffix.length && host.slice(-suffix.length) === suffix)) {
      return 'PROXY 127.0.0.1:37863';
    }
  }
  return 'DIRECT';
}";
        string url = "data:application/x-ns-proxy-autoconfig;base64," +
            Convert.ToBase64String(Encoding.ASCII.GetBytes(pac));
        var chromium = new Dictionary<string, object> {
            { "ProxyMode", "pac_script" }, { "ProxyPacMandatory", true }, { "ProxyPacUrl", url }
        };
        var preferencesKey = Entry(Firefox, "Preferences", RegistryValueKind.MultiString);
        var priorPreferences = Read(Registry.CurrentUser, preferencesKey);
        if (priorPreferences.Kind != null && priorPreferences.Kind != RegistryValueKind.MultiString.ToString())
            throw new InvalidDataException("The Firefox Preferences policy has an unsupported format.");
        var preferences = priorPreferences.Kind == null
            ? new Dictionary<string, object>()
            : json.Deserialize<Dictionary<string, object>>(string.Join("", priorPreferences.Values));
        preferences["network.proxy.allow_bypass"] = new Dictionary<string, object> {
            { "Value", false }, { "Status", "locked" }
        };
        return new List<PolicyValue> {
            Entry(Chrome, "ProxySettings", RegistryValueKind.String, json.Serialize(chromium)),
            Entry(Edge, "ProxySettings", RegistryValueKind.String, json.Serialize(chromium)),
            Entry(Firefox, "Preferences", RegistryValueKind.MultiString, json.Serialize(preferences)),
            Entry(FirefoxProxy, "AutoConfigURL", RegistryValueKind.String, url),
            Entry(FirefoxProxy, "Locked", RegistryValueKind.DWord, "1"),
            Entry(FirefoxProxy, "Mode", RegistryValueKind.String, "autoConfig")
        };
    }

    private Snapshot OpenSnapshot()
    {
        if (!CanRestore) return null;
        return json.Deserialize<Snapshot>(File.ReadAllText(snapshotPath));
    }

    private void Save(Snapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath));
        string pending = snapshotPath + ".tmp";
        File.WriteAllText(pending, json.Serialize(snapshot), new UTF8Encoding(false));
        if (File.Exists(snapshotPath)) File.Replace(pending, snapshotPath, null);
        else File.Move(pending, snapshotPath);
    }

    internal static List<PolicyValue> Changes(Snapshot snapshot, bool restore,
        Func<PolicyValue, PolicyValue> read)
    {
        var result = new List<PolicyValue>();
        for (int i = 0; i < snapshot.Before.Count; i++)
        {
            PolicyValue previous = snapshot.Before[i];
            PolicyValue applied = snapshot.Applied[i];
            PolicyValue current = read(previous);
            if (!current.SameAs(previous) && !current.SameAs(applied))
                throw new InvalidOperationException("The browser policy was changed outside this app.");
            PolicyValue desired = restore ? previous : applied;
            if (!current.SameAs(desired)) result.Add(desired);
        }
        return result;
    }

    internal string Perform(bool restore)
    {
        var snapshot = OpenSnapshot();
        if (snapshot == null)
        {
            if (restore) return null;
            var desired = Desired();
            foreach (var item in desired)
            {
                var machineValue = Read(Registry.LocalMachine, item);
                if (machineValue.Kind != null && !machineValue.SameAs(item))
                    throw new InvalidOperationException("A machine policy controls these browser settings.");
            }
            snapshot = new Snapshot {
                Before = desired.Select(item => Read(Registry.CurrentUser, item)).ToList(),
                Applied = desired
            };
        }

        // Check for outside edits before saving or changing any policy.
        var changes = Changes(snapshot, restore, item => Read(Registry.CurrentUser, item));
        snapshot.RestoreRequested = restore;
        Save(snapshot);
        try
        {
            foreach (var value in changes) Write(value);
        }
        catch (UnauthorizedAccessException)
        {
            return ExportPending(snapshot, restore);
        }
        catch (SecurityException)
        {
            return ExportPending(snapshot, restore);
        }

        if (Changes(snapshot, restore, item => Read(Registry.CurrentUser, item)).Count != 0)
            throw new IOException("Browser settings could not be verified.");
        if (restore) File.Delete(snapshotPath);
        return null;
    }

    internal void CompleteRestore()
    {
        var snapshot = OpenSnapshot();
        if (snapshot != null && snapshot.RestoreRequested &&
            snapshot.Before.All(item => Read(Registry.CurrentUser, item).SameAs(item)))
            File.Delete(snapshotPath);
    }

    private static void Write(PolicyValue item)
    {
        if (item.Kind == null)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(item.Key, true))
                if (key != null) key.DeleteValue(item.Name, false);
            return;
        }

        var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), item.Kind);
        object value;
        switch (kind)
        {
            case RegistryValueKind.MultiString: value = item.Values; break;
            case RegistryValueKind.DWord: value = int.Parse(item.Values[0]); break;
            case RegistryValueKind.QWord: value = long.Parse(item.Values[0]); break;
            case RegistryValueKind.Binary:
            case RegistryValueKind.None: value = Convert.FromBase64String(item.Values[0]); break;
            default: value = item.Values[0]; break;
        }
        using (var key = Registry.CurrentUser.CreateSubKey(item.Key))
            key.SetValue(item.Name, value, kind);
    }

    private string ExportPending(Snapshot snapshot, bool restore)
    {
        var pending = Changes(snapshot, restore, item => Read(Registry.CurrentUser, item));
        string folder = Path.GetDirectoryName(snapshotPath);
        string file = Path.Combine(folder, restore ? "Restore-Claude-Browser-Settings.reg" : "Apply-Claude-Browser-Settings.reg");
        File.WriteAllText(file, RegistryDocument(pending), Encoding.Unicode);
        return file;
    }

    internal static string RegistryDocument(IEnumerable<PolicyValue> changes)
    {
        var text = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
        foreach (var group in changes.GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            text.Append("\r\n[HKEY_CURRENT_USER\\").Append(group.Key).Append("]\r\n");
            foreach (var entry in group)
                text.Append("\"").Append(Escape(entry.Name)).Append("\"=").Append(RegistryData(entry)).Append("\r\n");
        }
        return text.Append("\r\n").ToString();
    }

    private static string Escape(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static string RegistryData(PolicyValue item)
    {
        switch (item.Kind)
        {
            case null: return "-";
            case "String": return "\"" + Escape(item.Values[0]) + "\"";
            case "DWord": return "dword:" + unchecked((uint)int.Parse(item.Values[0])).ToString("x8");
            case "QWord": return Hex("b", BitConverter.GetBytes(long.Parse(item.Values[0])));
            case "MultiString": return Hex("7", Encoding.Unicode.GetBytes(string.Join("\0", item.Values) + "\0\0"));
            case "ExpandString": return Hex("2", Encoding.Unicode.GetBytes(item.Values[0] + "\0"));
            case "Binary": return Hex("", Convert.FromBase64String(item.Values[0]));
            case "None": return Hex("0", Convert.FromBase64String(item.Values[0]));
            default: throw new InvalidDataException("Unsupported value in browser policy backup.");
        }
    }

    private static string Hex(string type, byte[] bytes)
    {
        var text = new StringBuilder(type.Length == 0 ? "hex:" : "hex(" + type + "):");
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0) text.Append(i % 24 == 0 ? ",\\\r\n  " : ",");
            text.Append(bytes[i].ToString("x2"));
        }
        return text.ToString();
    }
}
