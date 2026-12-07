using System;
using System.Diagnostics;
using System.IO;
using System.Web.Script.Serialization;

internal static class ProtectorDiagnostics
{
    internal static void BeforeClaudeTermination(string folder, string reason, int pid, string processName,
        object proxySample, object previousFailedProxySample)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "claude-termination.jsonl");
            if (File.Exists(path) && new FileInfo(path).Length >= 1024 * 1024)
            {
                string previous = Path.Combine(folder, "claude-termination.previous.jsonl");
                File.Delete(previous);
                File.Move(path, previous);
            }
            string entry = new JavaScriptSerializer().Serialize(new {
                at = DateTimeOffset.Now.ToString("o"),
                action = "before_terminate",
                reason,
                pid,
                processName,
                proxySample,
                previousFailedProxySample
            });
            File.AppendAllText(path, entry + Environment.NewLine);
        }
        catch (Exception error)
        {
            Trace.TraceError("Claude termination log could not be written: {0}", error.GetType().Name);
        }
    }
}
