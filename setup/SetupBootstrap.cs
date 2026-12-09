using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;

[assembly: AssemblyTitle("Claude Protection Setup")]
[assembly: AssemblyVersion("7.0.20.0")]

internal static class Bootstrap
{
    private static int Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--version"){Console.WriteLine("7.0.20");return 0;}
        bool inspect=args.Length==1 && args[0]=="--verify-payload";
        string basePath=Path.GetFullPath(Path.GetTempPath());
        string directory=Path.Combine(basePath,"ClaudeProtectionSetup-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            string archive=Path.Combine(directory,"setup.zip");
            using(var target=File.Create(archive))
            using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
                resource.CopyTo(target);
            string payload=Path.Combine(directory,"payload");
            ZipFile.ExtractToDirectory(archive,payload);
            if(inspect)
            {
                foreach(string file in Directory.GetFiles(payload)) Console.WriteLine(Path.GetFileName(file));
                return 0;
            }
            string shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            string script=Path.Combine(payload,"Setup.ps1");
            var start=new ProcessStartInfo(shell,"-NoProfile -ExecutionPolicy Bypass -File \""+script+"\"") {
                WorkingDirectory=payload, UseShellExecute=false
            };
            using(var process=Process.Start(start))
            {
                process.WaitForExit();
                Console.WriteLine();
                Console.WriteLine(process.ExitCode==0 ? "Setup finished." : "Setup stopped. Review the message above.");
                if(!Console.IsInputRedirected){Console.WriteLine("Press Enter to close.");Console.ReadLine();}
                return process.ExitCode;
            }
        }
        catch(Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            if(Path.GetDirectoryName(Path.GetFullPath(directory))==basePath.TrimEnd(Path.DirectorySeparatorChar) &&
               Path.GetFileName(directory).StartsWith("ClaudeProtectionSetup-",StringComparison.Ordinal) &&
               Directory.Exists(directory))
            {
                try { Directory.Delete(directory,true); }
                catch(IOException) { }
                catch(UnauthorizedAccessException) { }
            }
        }
    }
}
