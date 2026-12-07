using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

internal sealed class ProxyCheck
{
    internal readonly bool? Online;
    internal readonly object Details;

    internal ProxyCheck(int port, bool? online, string reason, object targets = null)
    {
        Online = online;
        Details = new { port, online, reason, targets };
    }
}

internal static class ProtectorProxyStatus
{
    [DllImport("iphlpapi.dll")]
    private static extern uint GetBestInterface(uint destination, out uint interfaceIndex);

    internal static bool HasActiveTunRoute()
    {
        try
        {
            if (!IsRunning("sing-box") || (!IsRunning("v2rayN") && !IsRunning("vMB"))) return false;
            uint index;
            // 1.1.1.1 is only a route-table lookup. Windows does not send a packet.
            if (GetBestInterface(0x01010101, out index) != 0) return false;
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                string names = adapter.Name + " " + adapter.Description;
                if (names.IndexOf("sing-tun", StringComparison.OrdinalIgnoreCase) < 0 &&
                    names.IndexOf("singbox_tun", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var ip = adapter.GetIPProperties().GetIPv4Properties();
                if (ip != null && ip.Index == index) return true;
            }
        }
        catch (Exception) { }
        return false;
    }

    private static bool IsRunning(string name)
    {
        var matches = Process.GetProcessesByName(name);
        try { return matches.Length > 0; }
        finally { foreach (var process in matches) process.Dispose(); }
    }

    internal static bool HasRunningCore()
    {
        return IsRunning("xray") || IsRunning("sing-box");
    }

    internal static int FindWorkingPort(int configured, List<object> checks = null)
    {
        var candidates = new List<int>();
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        AddGuiPort(candidates, Path.Combine(desktop, "v2rayN-windows-64", "v2rayN-windows-64"));
        AddGuiPort(candidates, Path.Combine(desktop, "v2rayN-windows-64"));
        AddGuiPort(candidates, AppDomain.CurrentDomain.BaseDirectory);
        AddPort(candidates, configured);
        AddPort(candidates, 10808);
        foreach (var port in candidates)
        {
            var check = CheckProxy(port);
            if (checks != null) checks.Add(check.Details);
            if (check.Online == true) return port;
        }
        return 0;
    }

    internal static int ClaudeCodeProxyPort()
    {
        try
        {
            string directory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrWhiteSpace(directory))
            {
                string home = Environment.GetEnvironmentVariable("USERPROFILE");
                if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                directory = Path.Combine(home, ".claude");
            }
            string path = Path.Combine(directory, "settings.json");
            if (!File.Exists(path)) return 0;
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            object value;
            if (!data.TryGetValue("env", out value)) return 0;
            var env = value as Dictionary<string, object>;
            object http, https;
            if (env == null || !env.TryGetValue("HTTP_PROXY", out http) ||
                !env.TryGetValue("HTTPS_PROXY", out https) || !Equals(http, https)) return 0;
            Uri uri;
            IPAddress address;
            if (Uri.TryCreate(http as string, UriKind.Absolute, out uri) && uri.Scheme == "http" &&
                IPAddress.TryParse(uri.Host, out address) && address.Equals(IPAddress.Loopback) &&
                uri.Port > 0 && uri.UserInfo.Length == 0 && uri.PathAndQuery == "/" && uri.Fragment.Length == 0)
                return uri.Port;
        }
        catch (Exception) { }
        return 0;
    }

    private static void AddGuiPort(List<int> candidates, string folder)
    {
        try
        {
            string path = Path.Combine(folder, "guiConfigs", "guiNConfig.json");
            if (!File.Exists(path)) return;
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            object inbounds;
            if (!data.TryGetValue("Inbound", out inbounds)) return;
            foreach (object value in (IEnumerable)inbounds)
            {
                var inbound = value as Dictionary<string, object>;
                object port;
                if (inbound != null && inbound.TryGetValue("LocalPort", out port))
                    AddPort(candidates, Convert.ToInt32(port));
            }
        }
        catch (Exception) { }
    }

    private static void AddPort(List<int> candidates, int port)
    {
        if (port > 0 && port <= 65535 && port != 37863 && !candidates.Contains(port)) candidates.Add(port);
    }

    internal static string NodeExecutable()
    {
        string node = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runtime", "node.exe");
        if (!File.Exists(node))
        {
            string programs = Environment.GetEnvironmentVariable("ProgramW6432");
            if (string.IsNullOrEmpty(programs)) programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            node = Path.Combine(programs, "nodejs", "node.exe");
        }
        return File.Exists(node) ? node : "node.exe";
    }

    internal static ProxyCheck CheckProxy(int port)
    {
        try
        {
            var start = new ProcessStartInfo(NodeExecutable(), "- --check") {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
            };
            start.EnvironmentVariables["CLAUDE_GUARD_XRAY_PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.EnvironmentVariables.Remove("CLAUDE_GUARD_XRAY_CONFIG");
            using (var child = Process.Start(start))
            {
                var output = child.StandardOutput.ReadToEndAsync();
                using (var script = new StreamReader(Program.Resource("Worker")))
                    child.StandardInput.Write(script.ReadToEnd());
                child.StandardInput.Close();
                // Allow up to 5 seconds each for the process and listener checks, then 10 seconds for the probes.
                if (!child.WaitForExit(22000))
                {
                    try { child.Kill(); } catch (InvalidOperationException) { }
                    return new ProxyCheck(port, null, "checker_timeout");
                }
                var status = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(output.GetAwaiter().GetResult());
                bool conclusive = status.ContainsKey("probeConclusive") && Convert.ToBoolean(status["probeConclusive"]);
                bool? online = conclusive ? (bool?)((string)status["vpn"] == "online") : null;
                object reason, targets;
                status.TryGetValue("reason", out reason);
                status.TryGetValue("targets", out targets);
                return new ProxyCheck(port, online, reason as string ?? "checker_result_incomplete", targets);
            }
        }
        catch (Exception) { return new ProxyCheck(port, null, "checker_error"); }
    }
}
