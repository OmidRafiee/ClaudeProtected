using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class RouteIpResult
{
    internal string Address;
    internal string Country;
}

internal static class RouteIpMeasure
{
    private const int GuardPort = 37863;
    private const string Host = "www.cloudflare.com";

    internal static RouteIpResult MeasureGuard()
    {
        return RunProbe("guard", GuardPort);
    }

    internal static RouteIpResult MeasureLocalProxy(int port)
    {
        return RunProbe("guard", port);
    }

    internal static RouteIpResult MeasureDirect()
    {
        using (var upstream = ConnectPhysical())
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(1);
            Task forwarding = Forward(listener, upstream);
            try
            {
                return RunProbe("direct", ((IPEndPoint)listener.LocalEndpoint).Port);
            }
            finally
            {
                listener.Stop();
                upstream.Close();
                try { forwarding.Wait(1500); } catch (AggregateException) {}
            }
        }
    }

    private static async Task Forward(TcpListener listener, Socket upstream)
    {
        try
        {
            using (var local = await listener.AcceptTcpClientAsync().ConfigureAwait(false))
            using (var near = local.GetStream())
            using (var far = new NetworkStream(upstream, false))
            {
                Task fromClient = near.CopyToAsync(far);
                Task toClient = far.CopyToAsync(near);
                await await Task.WhenAny(fromClient, toClient).ConfigureAwait(false);
            }
        }
        catch (SocketException) {}
        catch (ObjectDisposedException) {}
        catch (IOException) {}
    }

    private static Socket ConnectPhysical()
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up)
            .Where(item => item.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                           item.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                           item.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                           item.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT ||
                           item.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx)
            .Where(item => !VirtualTunnel(item.Name + " " + item.Description))
            .Select(item => item.GetIPProperties())
            .Where(item => item.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                               !IPAddress.Any.Equals(gateway.Address)))
            .ToList();
        if (interfaces.Count == 0) throw new IOException("No usable direct network adapter");

        var lookup = Dns.GetHostAddressesAsync(Host);
        if (!lookup.Wait(4000)) throw new TimeoutException("Cloudflare DNS lookup timed out");
        var destinations = lookup.Result.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork).Take(2).ToList();
        if (destinations.Count == 0) throw new IOException("No IPv4 address returned for Cloudflare");
        var deadline = DateTime.UtcNow.AddSeconds(6);

        foreach (var adapter in interfaces)
        {
            var v4 = adapter.GetIPv4Properties();
            var source = adapter.UnicastAddresses.FirstOrDefault(item =>
                item.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item.Address));
            if (v4 == null || source == null) continue;
            foreach (var address in destinations)
            {
                int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (remaining <= 0) throw new TimeoutException("Physical connection timed out");
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                bool connected = false;
                try
                {
                    // IP_UNICAST_IF forces the physical NIC even while a TUN route is active.
                    const int windowsUnicastInterface = 31;
                    socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)windowsUnicastInterface,
                        IPAddress.HostToNetworkOrder(v4.Index));
                    socket.Bind(new IPEndPoint(source.Address, 0));
                    var pending = socket.BeginConnect(new IPEndPoint(address, 443), null, null);
                    using (var wait = pending.AsyncWaitHandle)
                    {
                        if (!wait.WaitOne(Math.Min(remaining, 3000))) continue;
                        socket.EndConnect(pending);
                    }
                    connected = true;
                    return socket;
                }
                catch (SocketException) {}
                finally
                {
                    if (!connected) socket.Dispose();
                }
            }
        }
        throw new IOException("The direct adapter could not connect to Cloudflare");
    }

    private static bool VirtualTunnel(string name)
    {
        string lower = name.ToLowerInvariant();
        return new[] { "singbox", "wintun", " wireguard", "tap-windows", "vpn", "hyper-v", "vethernet", "virtualbox" }
            .Any(part => lower.Contains(part));
    }

    private static RouteIpResult RunProbe(string mode, int port)
    {
        string node = ProtectorProxyStatus.NodeExecutable();

        var start = new ProcessStartInfo(node, "-") {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.EnvironmentVariables["CLAUDE_TRACE_MODE"] = mode;
        start.EnvironmentVariables["CLAUDE_TRACE_PORT"] = port.ToString(CultureInfo.InvariantCulture);
        using (var child = Process.Start(start))
        {
            Task<string> output = child.StandardOutput.ReadToEndAsync();
            Task<string> error = child.StandardError.ReadToEndAsync();
            using (var script = new StreamReader(Program.Resource("RouteIpProbe")))
            {
                child.StandardInput.Write(script.ReadToEnd());
                child.StandardInput.Close();
            }
            if (!child.WaitForExit(11000))
            {
                try { child.Kill(); } catch (InvalidOperationException) {}
                throw new TimeoutException("IP lookup process timed out");
            }
            if (child.ExitCode != 0) throw new IOException(error.GetAwaiter().GetResult());
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(output.GetAwaiter().GetResult());
            IPAddress ip;
            if (!IPAddress.TryParse(data["ip"], out ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                throw new InvalidDataException("Invalid IPv4 address");
            string country = data["country"];
            try { country = new RegionInfo(country).EnglishName; }
            catch (ArgumentException) { country = "نامشخص"; }
            return new RouteIpResult { Address = ip.ToString(), Country = country };
        }
    }
}
