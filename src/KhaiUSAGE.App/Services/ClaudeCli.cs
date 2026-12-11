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
        var psi = BuildStartInfo(fileName, args);
        if (psi is null)
            return new CommandResult(-1, "", "Refused to run a .cmd shim: the path or an argument contains a character that cmd.exe would interpret.", TimedOut: false);

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            try { process.StandardInput.Close(); } catch (IOException) { }

            var stdout = ReadToEndOnOwnThread(process.StandardOutput, "KhaiUSAGE stdout reader");
            var stderr = ReadToEndOnOwnThread(process.StandardError, "KhaiUSAGE stderr reader");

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

    /// <summary>Builds the start info; null when a .cmd shim line would be unsafe for cmd.exe.</summary>
    internal static ProcessStartInfo? BuildStartInfo(string fileName, IReadOnlyList<string> args)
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
                    return null;
            }
            psi.FileName = "cmd.exe";
            psi.Arguments = "/d /s /c \"" + string.Join(" ", all.Select(t => "\"" + t + "\"")) + "\"";
        }
        else
        {
            psi.FileName = fileName;
            foreach (var a in args) psi.ArgumentList.Add(a);
        }

        // Quiet the child: no telemetry/update/etc. traffic from a background status query.
        psi.Environment["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1";
        return psi;
    }

    /// <summary>
    /// Reads a redirected pipe to the end on a dedicated background thread, not the ThreadPool. The pipes are
    /// synchronous, so a read holds its thread until EOF: on the pool that is two workers per command (for as long
    /// as a detached grandchild keeps the pipe open), and when the pool is busy the read may not even start before
    /// <see cref="PipeDrainTimeout"/> expires, which returned empty output for a command that had succeeded.
    /// </summary>
    private static Task<string> ReadToEndOnOwnThread(StreamReader reader, string name)
    {
        var result = new TaskCompletionSource<string>();
        var thread = new Thread(() =>
        {
            try { result.TrySetResult(reader.ReadToEnd()); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { result.TrySetResult(""); } // pipe closed under us
            catch (Exception ex) { result.TrySetException(ex); }
        })
        { IsBackground = true, Name = name };
        thread.Start();
        return result.Task;
    }

    private static string Drain(Task<string> t) => t.IsCompletedSuccessfully ? t.Result : "";
}

public static class ClaudeCliLocator
{
    /// <summary>Order: PATH, <c>~\.local\bin\claude.exe</c>, then the highest-version Claude Code bundled with Claude Desktop.</summary>
    /// <param name="pathLookup">Resolves a file name (e.g. "claude.exe") against PATH; returns the full path or null.</param>
    public static string? Find(Func<string, string?> pathLookup, string userProfile, string? roamingAppData)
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
        return FindDesktopBundled(roamingAppData);
    }

    /// <summary>The real PATH, user profile and roaming AppData.</summary>
    public static string? FindDefault() => Find(
        LookupOnPath,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>True when the path is under <c>&lt;roaming&gt;\Claude\claude-code\</c> (Claude Code bundled with Claude Desktop).</summary>
    public static bool IsDesktopBundled(string? claudePath, string? roamingAppData)
    {
        if (string.IsNullOrWhiteSpace(claudePath) || string.IsNullOrWhiteSpace(roamingAppData)) return false;
        try
        {
            var root = Path.GetFullPath(Path.Combine(roamingAppData, "Claude", "claude-code"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(claudePath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    private static string? FindDesktopBundled(string? roamingAppData)
    {
        if (string.IsNullOrWhiteSpace(roamingAppData)) return null;
        try
        {
            var root = Path.Combine(roamingAppData, "Claude", "claude-code");
            if (!Directory.Exists(root)) return null;
            var versions = new List<(Version V, string Dir)>();
            foreach (var d in Directory.EnumerateDirectories(root))
                if (Version.TryParse(Path.GetFileName(d), out var v)) versions.Add((v, d));
            foreach (var (_, dir) in versions.OrderByDescending(x => x.V))
            {
                var hashes = Directory.EnumerateDirectories(dir).OrderBy(h => h, StringComparer.Ordinal);
                foreach (var h in hashes)
                {
                    var exe = Path.Combine(h, "claude.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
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
