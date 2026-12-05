using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Web.Script.Serialization;

internal sealed class ConnectionSettings
{
    public string XrayConfig { get; set; }
    public int XrayPort { get; set; }

    internal static ConnectionSettings Load()
    {
        string file = SettingsPath;
        if (File.Exists(file))
        {
            var stored = new JavaScriptSerializer().Deserialize<ConnectionSettings>(File.ReadAllText(file));
            if (stored != null && stored.XrayPort > 0 && stored.XrayPort <= 65535) return stored;
        }

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string[] candidates = {
            Path.Combine(root, "binConfigs", "config.json"),
            Path.Combine(root, "..", "binConfigs", "config.json"),
            Path.Combine(desktop, "v2rayN-windows-64", "v2rayN-windows-64", "binConfigs", "config.json"),
            Path.Combine(desktop, "v2rayN-windows-64", "binConfigs", "config.json"),
        };
        foreach (string candidate in candidates)
        {
            int port = MixedPort(candidate);
            if (port > 0) return new ConnectionSettings { XrayConfig = Path.GetFullPath(candidate), XrayPort = port };
        }
        return new ConnectionSettings { XrayConfig = "", XrayPort = 10808 };
    }

    private static string SettingsPath { get { return Path.Combine(Program.DataFolder, "connection.json"); } }

    internal void Save()
    {
        Directory.CreateDirectory(Program.DataFolder);
        string pending = SettingsPath + ".tmp";
        File.WriteAllText(pending, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
        if (File.Exists(SettingsPath)) File.Replace(pending, SettingsPath, null);
        else File.Move(pending, SettingsPath);
    }

    internal static int MixedPort(string file)
    {
        try
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
            int httpPort = 0;
            foreach (object value in (IEnumerable)root["inbounds"])
            {
                var inbound = (Dictionary<string, object>)value;
                string protocol = inbound["protocol"] as string;
                if (protocol != "mixed" && protocol != "http") continue;
                int port = Convert.ToInt32(inbound["port"]);
                if (port < 1 || port > 65535) continue;
                if (protocol == "mixed") return port;
                httpPort = port;
            }
            return httpPort;
        }
        catch (Exception) { return 0; }
    }

    private static string StartupPath
    {
        get
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string marker = Path.Combine(Program.DataFolder, "startup-file.txt");
            if (File.Exists(marker))
            {
                string selected = File.ReadAllText(marker).Trim();
                if (selected == "Claude Proxy Watchdog.vbs" || selected == "ClaudeProtection.vbs")
                    return Path.Combine(folder, selected);
            }
            string legacy = Path.Combine(folder, "Claude Proxy Watchdog.vbs");
            if (File.Exists(legacy) && File.ReadAllText(legacy).Contains("ClaudeProtection"))
                return legacy;
            return Path.Combine(folder, "ClaudeProtection.vbs");
        }
    }

    internal static bool StartupEnabled()
    {
        string path = StartupPath;
        return File.Exists(path) && File.ReadAllText(path).Contains("ClaudeProtection");
    }

    internal static void SetStartup(bool enabled)
    {
        string path = StartupPath;
        if (!enabled)
        {
            if (File.Exists(path) && File.ReadAllText(path).Contains("ClaudeProtection")) File.Delete(path);
            return;
        }
        string command = "\"" + Application.ExecutablePath + "\" --background";
        string text = "Option Explicit\r\nDim shell\r\nSet shell = CreateObject(\"WScript.Shell\")\r\nshell.Run \"" +
            command.Replace("\"", "\"\"") + "\", 0, False\r\n";
        File.WriteAllText(path, text, Encoding.Unicode);
    }
}
