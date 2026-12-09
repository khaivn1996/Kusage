using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace KhaiUSAGE.App.Services;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr, bool TimedOut);

/// <summary>Runs an external command to completion (or timeout). Abstracted so services can be tested with a fake.</summary>
public interface ICommandRunner
{
    CommandResult Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout);
}

/// <summary>
/// Real runner: no shell (arguments go through <see cref="ProcessStartInfo.ArgumentList"/>), UTF-8 output,
/// stdin closed immediately, process tree killed on timeout. A <c>.cmd</c>/<c>.bat</c> shim is run through
/// <c>cmd.exe /c</c>.
/// </summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    private static readonly char[] CmdUnsafe = ['&', '|', '<', '>', '^', '%', '"', '(', ')', '!', '\r', '\n'];
    private static readonly TimeSpan PipeDrainTimeout = TimeSpan.FromSeconds(2);

    public CommandResult Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // Not the app's folder: a project-scoped config must not be picked up from wherever the app was started.
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        var ext = Path.GetExtension(fileName);
        if (ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase))
        {
            // cmd.exe re-parses the line, so refuse anything it could interpret and quote every token.
            var all = new List<string> { fileName };
            all.AddRange(args);
            foreach (var t in all)
            {
                if (t.IndexOfAny(CmdUnsafe) >= 0)
                    return new CommandResult(-1, "", "Refused to run a .cmd shim: the path or an argument contains a character that cmd.exe would interpret.", TimedOut: false);
            }
            psi.FileName = "cmd.exe";
            psi.Arguments = "/d /s /c \"" + string.Join(" ", all.Select(t => "\"" + t + "\"")) + "\"";
        }
        else
        {
            psi.FileName = fileName;
            foreach (var a in args) psi.ArgumentList.Add(a);
        }

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            try { process.StandardInput.Close(); } catch (IOException) { }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (Win32Exception) { }
                try { process.WaitForExit(2000); } catch (InvalidOperationException) { }
                return new CommandResult(-1, Drain(stdout), Drain(stderr), TimedOut: true);
            }

            // A detached grandchild can keep the pipes open after the process exited: bound the wait.
            Task.WaitAll([stdout, stderr], PipeDrainTimeout);
            return new CommandResult(process.ExitCode, Drain(stdout), Drain(stderr), TimedOut: false);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new CommandResult(-1, "", ex.Message, TimedOut: false);
        }
    }

    private static string Drain(Task<string> t) => t.IsCompletedSuccessfully ? t.Result : "";
}

public static class ClaudeCliLocator
{
    /// <param name="pathLookup">Resolves a file name (e.g. "claude.exe") against PATH; returns the full path or null.</param>
    public static string? Find(Func<string, string?> pathLookup, string userProfile)
    {
        foreach (var name in new[] { "claude.exe", "claude.cmd" })
        {
            var hit = pathLookup(name);
            if (!string.IsNullOrWhiteSpace(hit)) return hit;
        }

        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            var native = Path.Combine(userProfile, ".local", "bin", "claude.exe");
            if (File.Exists(native)) return native;
        }
        return null;
    }

    /// <summary>Looks a file name up in the directories of the PATH environment variable.</summary>
    public static string? LookupOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }
}
