namespace KhaiUSAGE.App.Shell;

/// <summary>
/// Command-line options: test overrides and the headless setup modes. Unknown arguments are ignored; an option missing its
/// value is ignored. To add an option: add a property and one <c>case</c> in <see cref="Parse"/>.
/// </summary>
public sealed record AppOptions
{
    /// <summary><c>--data-dir &lt;path&gt;</c>: use this directory instead of %LOCALAPPDATA%\KhaiUSAGE.</summary>
    public string? DataDirectory { get; init; }

    /// <summary><c>--claude-settings &lt;path&gt;</c>: use this Claude Code settings.json instead of the real one.</summary>
    public string? ClaudeSettingsPath { get; init; }

    /// <summary><c>--install</c>: run the setup steps headless (no tray), write the report, exit with its code.</summary>
    public bool Install { get; init; }

    /// <summary><c>--uninstall</c>: undo what KhaiUSAGE set up, headless; same report and exit code as <c>--install</c>.</summary>
    public bool Uninstall { get; init; }

    /// <summary><c>--exit</c>: ask the instance running for the same data directory to exit, wait, then exit.</summary>
    public bool Exit { get; init; }

    /// <summary><c>--result &lt;path&gt;</c>: where <c>--install</c>/<c>--uninstall</c> write their JSON report.</summary>
    public string? ResultPath { get; init; }

    public static AppOptions Parse(IReadOnlyList<string> args)
    {
        var options = new AppOptions();
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--data-dir" when TryValue(args, ref i, out var value):
                    options = options with { DataDirectory = value };
                    break;
                case "--claude-settings" when TryValue(args, ref i, out var value):
                    options = options with { ClaudeSettingsPath = value };
                    break;
                case "--result" when TryValue(args, ref i, out var value):
                    options = options with { ResultPath = value };
                    break;
                case "--install":
                    options = options with { Install = true };
                    break;
                case "--uninstall":
                    options = options with { Uninstall = true };
                    break;
                case "--exit":
                    options = options with { Exit = true };
                    break;
            }
        }
        return options;
    }

    private static bool TryValue(IReadOnlyList<string> args, ref int i, out string value)
    {
        value = "";
        if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            return false;
        value = args[++i];
        return true;
    }
}
