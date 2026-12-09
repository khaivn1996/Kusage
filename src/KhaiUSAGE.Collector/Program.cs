namespace KhaiUSAGE.Collector;

/// <summary>
/// Claude Code statusLine command. Reads the StatusLine JSON on stdin, keeps only the
/// quota fields, updates %LOCALAPPDATA%\KhaiUSAGE\usage.json and prints one short line.
/// No network access, no credentials, no raw payload on disk. Always exits 0 so the
/// Claude Code status line never breaks.
/// Usage: KhaiUSAGE.Collector [--data-dir &lt;path&gt;]
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        string line;
        try
        {
            var dataDirectory = ResolveDataDirectory(args);
            line = dataDirectory is null
                ? CollectorRunner.ErrorLine
                : CollectorRunner.Run(ReadStdin(CollectorRunner.MaxInputBytes), dataDirectory, DateTimeOffset.UtcNow);
        }
        catch (Exception)
        {
            line = CollectorRunner.ErrorLine;
        }

        Console.Out.WriteLine(line);
        return 0;
    }

    private static string? ResolveDataDirectory(string[] args)
    {
        if (args.Length == 0)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KhaiUSAGE");
        if (args.Length == 2 && args[0] == "--data-dir" && args[1].Length > 0)
            return args[1];
        return null;
    }

    /// <summary>Reads at most <paramref name="limit"/>+1 bytes so oversized input is detected, not buffered.</summary>
    private static byte[] ReadStdin(int limit)
    {
        using var stdin = Console.OpenStandardInput();
        var buffer = new byte[limit + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = stdin.Read(buffer, total, buffer.Length - total)) > 0)
            total += read;
        return buffer.AsSpan(0, total).ToArray();
    }
}
