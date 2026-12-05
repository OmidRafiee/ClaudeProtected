using System;
using System.ComponentModel;
using System.Diagnostics;

internal sealed class ClaudeCloseResult
{
    internal int Closed;
    internal int Remaining;
}

internal static class ProtectorProcesses
{
    private static readonly string[] ClaudeNames = {
        "Claude", "claude-code", "Claude Desktop", "Claude Helper",
        "Claude Helper (Renderer)", "Claude Helper (GPU)", "Claude Helper (Plugin)"
    };

    internal static bool IsClaudeName(string name)
    {
        return Array.FindIndex(ClaudeNames, known => string.Equals(known,name,StringComparison.OrdinalIgnoreCase)) >= 0;
    }

    internal static string DetectedExecutable()
    {
        int session;
        using (var current=Process.GetCurrentProcess()) session=current.SessionId;
        string path=null;
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (path!=null) continue;
                try
                {
                    if (IsClaudeName(process.ProcessName) && process.SessionId==session)
                        path=process.MainModule.FileName;
                }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }
        }
        return path ?? "";
    }

    internal static int Count()
    {
        return Visit(false).Remaining;
    }

    internal static ClaudeCloseResult Close()
    {
        return Visit(true);
    }

    private static ClaudeCloseResult Visit(bool close)
    {
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        var result = new ClaudeCloseResult();
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                bool selected = false;
                try
                {
                    if (!IsClaudeName(process.ProcessName) || process.SessionId != session || process.SessionId == 0)
                        continue;
                    selected = true;
                    if (!close) { result.Remaining++; continue; }
                    process.Kill();
                    if (process.WaitForExit(600)) result.Closed++;
                    else result.Remaining++;
                }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { if (selected) result.Remaining++; }
            }
        }
        return result;
    }
}
