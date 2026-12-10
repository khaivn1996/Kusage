using System.IO;
using KhaiUSAGE.App.Services;
using Xunit;

namespace KhaiUSAGE.Tests;

/// <summary>Fake runner only: the real Claude config and CLI are never touched.</summary>
public class ClaudeModInstallerTests
{
    private const string Claude = @"C:\fake\claude.exe";
    private static readonly string[] Version = ["--version"];
    private static readonly string[] PluginList = ["plugin", "list", "--json"];
    private static readonly string[] MarketList = ["plugin", "marketplace", "list", "--json"];

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static string ForMod(string fixture, string modDir) =>
        fixture.Replace("{MOD}", modDir.Replace(@"\", @"\\"));

    private sealed class FakeRunner : ICommandRunner
    {
        public List<string> Calls { get; } = [];
        public Dictionary<string, CommandResult> Scripted { get; } = [];
        public string VersionOut { get; set; } = "2.1.340 (Claude Code)\n";
        public string? PluginListOut { get; set; }
        public string? MarketListOut { get; set; }

        public CommandResult Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout)
        {
            var key = string.Join(" ", args);
            Calls.Add(key);
            if (Scripted.TryGetValue(key, out var r)) return r;
            if (args.SequenceEqual(Version)) return Ok(VersionOut);
            if (args.SequenceEqual(PluginList)) return Ok(PluginListOut ?? "[]");
            if (args.SequenceEqual(MarketList)) return Ok(MarketListOut ?? "[]");
            return Ok("");
        }

        public IEnumerable<string> Mutations => Calls.Where(c =>
            c != "--version" && c != "plugin list --json" && c != "plugin marketplace list --json");
    }

    private static CommandResult Ok(string o) => new(0, o, "", false);

    private sealed class Env : IDisposable
    {
        private readonly TempDir _dir = new();
        public string ModDir { get; }
        public FakeRunner Runner { get; } = new();

        public Env(bool createMod = true)
        {
            ModDir = Path.Combine(_dir.Path, "mod");
            if (createMod) MakeMod(ModDir, "khaiusage-feed");
        }

        public static void MakeMod(string dir, string pluginName)
        {
            Directory.CreateDirectory(Path.Combine(dir, ".claude-plugin"));
            File.WriteAllText(Path.Combine(dir, ".claude-plugin", "marketplace.json"),
                "{\"name\":\"khaiusage\",\"plugins\":[{\"name\":\"" + pluginName + "\",\"source\":\"./" + pluginName + "\"}]}");
        }

        public string NewDir(string name) => Path.Combine(_dir.Path, name);

        /// <summary>A KhaiUSAGE-shipped marketplace in another folder (an older install of the app).</summary>
        public string MakeOldOwnMod()
        {
            var old = Path.Combine(NewDir("old"), "mod");
            MakeMod(old, "khaiusage-feed");
            return old;
        }
        public ClaudeModInstaller Installer(string? claude = Claude) => new(Runner, claude, ModDir);
        public void Dispose() => _dir.Dispose();
    }

    // ---- Status ----

    [Fact]
    public void NoClaude_IsClaudeNotFound()
    {
        using var e = new Env();
        var s = e.Installer(claude: null).GetStatus();
        Assert.Equal(ModState.ClaudeNotFound, s.State);
        Assert.Empty(e.Runner.Calls);
    }

    [Fact]
    public void Version2_1_200_IsTooOld()
    {
        using var e = new Env();
        e.Runner.VersionOut = "2.1.200 (Claude Code)";
        var s = e.Installer().GetStatus();
        Assert.Equal(ModState.TooOld, s.State);
        Assert.Equal("2.1.200", s.ClaudeVersion);
    }

    [Fact]
    public void Version_Exactly_MinVersion_IsAccepted()
    {
        using var e = new Env();
        e.Runner.VersionOut = "2.1.286 (Claude Code)";
        e.Runner.PluginListOut = Fixture("plugin-list-none.json");
        Assert.Equal(ModState.NotInstalled, e.Installer().GetStatus().State);
    }

    [Fact]
    public void UnparseableVersion_IsUnknown()
    {
        using var e = new Env();
        e.Runner.VersionOut = "hello";
        Assert.Equal(ModState.Unknown, e.Installer().GetStatus().State);
    }

    [Fact]
    public void MissingBundledDir_IsModFilesMissing()
    {
        using var e = new Env(createMod: false);
        var s = e.Installer().GetStatus();
        Assert.Equal(ModState.ModFilesMissing, s.State);
        Assert.Equal("2.1.340", s.ClaudeVersion);
    }

    [Fact]
    public void NotInList_IsNotInstalled()
    {
        using var e = new Env();
        e.Runner.PluginListOut = Fixture("plugin-list-none.json");
        Assert.Equal(ModState.NotInstalled, e.Installer().GetStatus().State);
    }

    [Fact]
    public void InListFromThisDir_IsInstalled()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        var s = e.Installer().GetStatus();
        Assert.Equal(ModState.Installed, s.State);
        Assert.Equal("2.1.340", s.ClaudeVersion);
    }

    [Fact]
    public void InListFromThisDir_DifferentCase_IsInstalled()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir.ToUpperInvariant());
        Assert.Equal(ModState.Installed, e.Installer().GetStatus().State);
    }

    [Fact]
    public void InListFromOtherDir_IsInstalledElsewhere()
    {
        using var e = new Env();
        e.Runner.PluginListOut = Fixture("plugin-list-elsewhere.json");
        var s = e.Installer().GetStatus();
        Assert.Equal(ModState.InstalledElsewhere, s.State);
        Assert.Equal(@"D:\Dev\Other\mod\khaiusage-feed", s.InstalledFrom);
    }

    [Fact]
    public void InListDisabled_IsDisabled()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-disabled.json"), e.ModDir);
        Assert.Equal(ModState.Disabled, e.Installer().GetStatus().State);
    }

    [Fact]
    public void ListNotJson_IsUnknown()
    {
        using var e = new Env();
        e.Runner.PluginListOut = "not json at all";
        var s = e.Installer().GetStatus();
        Assert.Equal(ModState.Unknown, s.State);
        Assert.False(string.IsNullOrEmpty(s.Detail));
    }

    [Fact]
    public void ListNonZeroExit_IsUnknown()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin list --json"] = new(1, "", "boom", false);
        Assert.Equal(ModState.Unknown, e.Installer().GetStatus().State);
    }

    [Fact]
    public void Timeout_IsUnknown()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin list --json"] = new(-1, "", "", true);
        Assert.Equal(ModState.Unknown, e.Installer().GetStatus().State);
    }

    [Fact]
    public void VersionTimeout_IsUnknown()
    {
        using var e = new Env();
        e.Runner.Scripted["--version"] = new(-1, "", "", true);
        Assert.Equal(ModState.Unknown, e.Installer().GetStatus().State);
    }

    // ---- Install ----

    [Fact]
    public void Install_RunsAddThenInstall_InOrder()
    {
        using var e = new Env();
        var r = e.Installer().Install();
        Assert.True(r.Success, r.Message);
        Assert.Null(r.BackupPath);
        Assert.Equal(
        [
            $"plugin marketplace add {e.ModDir}",
            "plugin install khaiusage-feed@khaiusage --scope user --json",
        ], e.Runner.Mutations);
    }

    [Fact]
    public void Install_OwnMarketplacePointingElsewhere_RemovesItFirst()
    {
        using var e = new Env();
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.MakeOldOwnMod());
        var r = e.Installer().Install();
        Assert.True(r.Success, r.Message);
        Assert.Equal(
        [
            "plugin marketplace remove khaiusage",
            $"plugin marketplace add {e.ModDir}",
            "plugin install khaiusage-feed@khaiusage --scope user --json",
        ], e.Runner.Mutations);
    }

    [Fact]
    public void Install_SuccessMessage_DoesNotRepeatTheNextStepSentence()
    {
        using var e = new Env();
        var r = e.Installer().Install();
        Assert.True(r.Success, r.Message);
        Assert.DoesNotContain("Start a new Claude Code session", r.Message);
        Assert.DoesNotContain("/reload-plugins", r.Message);
    }

    [Fact]
    public void Install_MarketplaceLookupFails_FailsWithThatErrorAndRunsNothingElse()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin marketplace list --json"] = new(1, "", "list broke", false);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Contains("list broke", r.Message);
        Assert.Empty(e.Runner.Mutations);
    }

    [Fact]
    public void Install_MarketplaceListTimesOut_FailsAndRunsNothingElse()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin marketplace list --json"] = new(-1, "", "", true);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Contains("timed out", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(e.Runner.Mutations);
    }

    [Fact]
    public void Install_ForeignMarketplaceNamedKhaiusage_FailsWithoutRemovingIt()
    {
        using var e = new Env();
        var foreign = e.NewDir("elsewhere");
        Env.MakeMod(foreign, "someone-elses-plugin");
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), foreign);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Contains("khaiusage", r.Message);
        Assert.Contains(foreign, r.Message);
        Assert.Empty(e.Runner.Mutations);
    }

    [Fact]
    public void Reinstall_ForeignMarketplace_FailsWithoutRemovingIt()
    {
        using var e = new Env();
        var foreign = e.NewDir("elsewhere");
        Env.MakeMod(foreign, "someone-elses-plugin");
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), foreign);
        var r = e.Installer().Reinstall();
        Assert.False(r.Success);
        Assert.DoesNotContain("plugin marketplace remove khaiusage", e.Runner.Mutations);
    }

    [Fact]
    public void ProcessRunner_RunsInUserProfileDirectory()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var r = new ProcessCommandRunner().Run("cmd.exe", ["/c", "cd"], TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(profile, r.StdOut.Trim(), ignoreCase: true);
    }

    [Fact]
    public void Install_AddNonZero_FailsWithExcerptAndStops()
    {
        using var e = new Env();
        e.Runner.Scripted[$"plugin marketplace add {e.ModDir}"] = new(1, "", new string('x', 1000), false);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Contains("xxxx", r.Message);
        Assert.True(r.Message.Length <= 300 + 120, r.Message.Length.ToString());
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Install_InstallNonZero_FailsUsesStdoutWhenStderrEmpty()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin install khaiusage-feed@khaiusage --scope user --json"] =
            new(1, "{\"outcome\":\"error\",\"message\":\"nope\"}", "", false);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Contains("nope", r.Message);
    }

    [Fact]
    public void Install_Timeout_FailsAndStops()
    {
        using var e = new Env();
        e.Runner.Scripted[$"plugin marketplace add {e.ModDir}"] = new(-1, "", "", true);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Contains("timed out", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Install_WithoutClaude_Fails()
    {
        using var e = new Env();
        var r = e.Installer(claude: null).Install();
        Assert.False(r.Success);
        Assert.Empty(e.Runner.Calls);
    }

    [Fact]
    public void Install_ModFilesMissing_Fails()
    {
        using var e = new Env(createMod: false);
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Empty(e.Runner.Mutations);
    }

    [Fact]
    public void Install_TooOld_Fails()
    {
        using var e = new Env();
        e.Runner.VersionOut = "2.0.1 (Claude Code)";
        var r = e.Installer().Install();
        Assert.False(r.Success);
        Assert.Empty(e.Runner.Mutations);
    }

    // ---- Reinstall / Enable / Remove ----

    [Fact]
    public void Reinstall_UninstallsThenInstalls()
    {
        using var e = new Env();
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.MakeOldOwnMod());
        var r = e.Installer().Reinstall();
        Assert.True(r.Success, r.Message);
        Assert.Equal(
        [
            "plugin uninstall khaiusage-feed@khaiusage --scope user --json",
            "plugin marketplace remove khaiusage", // from Install: marketplace points elsewhere
            $"plugin marketplace add {e.ModDir}",
            "plugin install khaiusage-feed@khaiusage --scope user --json",
        ], e.Runner.Mutations);
    }

    [Fact]
    public void Reinstall_UninstallFails_StopsBeforeInstall()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin uninstall khaiusage-feed@khaiusage --scope user --json"] = new(1, "", "locked", false);
        var r = e.Installer().Reinstall();
        Assert.False(r.Success);
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Enable_RunsPluginEnable()
    {
        using var e = new Env();
        var r = e.Installer().Enable();
        Assert.True(r.Success, r.Message);
        Assert.Equal(["plugin enable khaiusage-feed@khaiusage --scope user --json"], e.Runner.Mutations);
    }

    [Fact]
    public void Enable_NonZero_Fails()
    {
        using var e = new Env();
        e.Runner.Scripted["plugin enable khaiusage-feed@khaiusage --scope user --json"] = new(1, "", "not installed", false);
        var r = e.Installer().Enable();
        Assert.False(r.Success);
        Assert.Contains("not installed", r.Message);
    }

    [Fact]
    public void Remove_UninstallsThenRemovesOwnMarketplace()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.ModDir);
        var r = e.Installer().Remove();
        Assert.True(r.Success, r.Message);
        Assert.Equal(
        [
            "plugin uninstall khaiusage-feed@khaiusage --scope user --json",
            "plugin marketplace remove khaiusage",
        ], e.Runner.Mutations);
    }

    [Fact]
    public void Remove_ForeignMarketplace_LeavesIt()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        var foreign = e.NewDir("elsewhere");
        Directory.CreateDirectory(foreign);
        Env.MakeMod(foreign, "someone-elses-plugin");
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), foreign);
        var r = e.Installer().Remove();
        Assert.True(r.Success, r.Message);
        Assert.Equal(["plugin uninstall khaiusage-feed@khaiusage --scope user --json"], e.Runner.Mutations);
    }

    [Fact]
    public void Remove_ModDirNameButWrongContent_LeavesIt()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        var other = Path.Combine(e.NewDir("x"), "mod");
        Env.MakeMod(other, "unrelated");
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), other);
        e.Installer().Remove();
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Remove_NoMarketplaceRegistered_OnlyUninstalls()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        var r = e.Installer().Remove();
        Assert.True(r.Success, r.Message);
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Remove_UninstallFails_ReportsFailureAndKeepsMarketplace()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.ModDir);
        e.Runner.Scripted["plugin uninstall khaiusage-feed@khaiusage --scope user --json"] = new(1, "", "denied", false);
        var r = e.Installer().Remove();
        Assert.False(r.Success);
        Assert.Contains("denied", r.Message);
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Remove_MarketplaceRemoveFails_IsFailure()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.ModDir);
        e.Runner.Scripted["plugin marketplace remove khaiusage"] = new(1, "", "busy", false);
        Assert.False(e.Installer().Remove().Success);
    }

    // ---- Locator ----

    [Fact]
    public void Locator_PathHit()
    {
        var r = ClaudeCliLocator.Find(n => n == "claude.exe" ? @"C:\tools\claude.exe" : null, @"C:\Users\X", null);
        Assert.Equal(@"C:\tools\claude.exe", r);
    }

    [Fact]
    public void Locator_CmdShim()
    {
        var r = ClaudeCliLocator.Find(n => n == "claude.cmd" ? @"C:\npm\claude.cmd" : null, @"C:\Users\X", null);
        Assert.Equal(@"C:\npm\claude.cmd", r);
    }

    [Fact]
    public void Locator_ExePreferredOverCmd()
    {
        var r = ClaudeCliLocator.Find(n => n == "claude.exe" ? @"C:\a\claude.exe" : @"C:\b\claude.cmd", @"C:\Users\X", null);
        Assert.Equal(@"C:\a\claude.exe", r);
    }

    [Fact]
    public void Locator_FallbackLocalBin()
    {
        using var t = new TempDir();
        var bin = Path.Combine(t.Path, ".local", "bin");
        Directory.CreateDirectory(bin);
        var exe = Path.Combine(bin, "claude.exe");
        File.WriteAllText(exe, "");
        Assert.Equal(exe, ClaudeCliLocator.Find(_ => null, t.Path, null));
    }

    [Fact]
    public void Locator_None_ReturnsNull()
    {
        using var t = new TempDir();
        Assert.Null(ClaudeCliLocator.Find(_ => null, t.Path, null));
    }

    [Fact]
    public void Locator_EmptyPathLookupResult_IsIgnored()
    {
        using var t = new TempDir();
        Assert.Null(ClaudeCliLocator.Find(_ => "", t.Path, null));
    }

    // ---- Locator: Desktop-bundled Claude Code ----

    private static string MakeExe(string root, params string[] parts)
    {
        var dir = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "claude.exe");
        File.WriteAllText(exe, "");
        return exe;
    }

    [Fact]
    public void Find_PrefersPathThenLocalBin()
    {
        using var t = new TempDir();
        var local = MakeExe(t.Path, ".local", "bin");
        var bundled = MakeExe(t.Path, "Claude", "claude-code", "2.1.341", "b");
        Assert.Equal(@"C:\p\claude.exe", ClaudeCliLocator.Find(n => n == "claude.exe" ? @"C:\p\claude.exe" : null, t.Path, t.Path));
        Assert.Equal(local, ClaudeCliLocator.Find(_ => null, t.Path, t.Path));
        Assert.NotEqual(bundled, local);
    }

    [Fact]
    public void Find_FallsBackToDesktopBundled_HighestVersion()
    {
        using var t = new TempDir();
        MakeExe(t.Path, "Claude", "claude-code", "2.1.335", "a");
        var expected = MakeExe(t.Path, "Claude", "claude-code", "2.1.341", "b");
        MakeExe(t.Path, "Claude", "claude-code", "2.1.40", "c");
        Assert.Equal(expected, ClaudeCliLocator.Find(_ => null, @"C:\nope", t.Path));
    }

    [Fact]
    public void Find_SeveralHashFolders_TakesFirstOrdinalWithExe()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(Path.Combine(t.Path, "Claude", "claude-code", "2.1.341", "a-empty"));
        var expected = MakeExe(t.Path, "Claude", "claude-code", "2.1.341", "b");
        MakeExe(t.Path, "Claude", "claude-code", "2.1.341", "c");
        Assert.Equal(expected, ClaudeCliLocator.Find(_ => null, @"C:\nope", t.Path));
    }

    [Fact]
    public void Find_IgnoresUnparsableAndEmptyVersionFolders()
    {
        using var t = new TempDir();
        MakeExe(t.Path, "Claude", "claude-code", "latest", "a");
        Directory.CreateDirectory(Path.Combine(t.Path, "Claude", "claude-code", "2.1.999", "h"));
        MakeExe(t.Path, "Claude", "claude-code", "x.y", "a");
        var expected = MakeExe(t.Path, "Claude", "claude-code", "2.1.335", "a");
        Assert.Equal(expected, ClaudeCliLocator.Find(_ => null, @"C:\nope", t.Path));
    }

    [Fact]
    public void Find_NoCandidates_ReturnsNull()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(Path.Combine(t.Path, "Claude", "claude-code"));
        Assert.Null(ClaudeCliLocator.Find(_ => null, t.Path, t.Path));
        Assert.Null(ClaudeCliLocator.Find(_ => null, t.Path, @"C:\does\not\exist"));
    }

    [Fact]
    public void IsDesktopBundled_TrueOnlyUnderClaudeCodeFolder()
    {
        const string roaming = @"C:\Users\X\AppData\Roaming";
        Assert.True(ClaudeCliLocator.IsDesktopBundled(roaming + @"\Claude\claude-code\2.1.341\b\claude.exe", roaming));
        Assert.False(ClaudeCliLocator.IsDesktopBundled(@"C:\Users\X\AppData\Local\AnthropicClaude\claude.exe", roaming));
        Assert.False(ClaudeCliLocator.IsDesktopBundled(@"C:\Users\X\.local\bin\claude.exe", roaming));
        Assert.False(ClaudeCliLocator.IsDesktopBundled(roaming + @"\Claude\claude-codeX\1.0\a\claude.exe", roaming));
        Assert.False(ClaudeCliLocator.IsDesktopBundled(roaming + @"\Claude\claude-code\1.0\a\claude.exe", null));
        Assert.False(ClaudeCliLocator.IsDesktopBundled(null, roaming));
    }

    [Fact]
    public void ProcessCommandRunner_SetsQuietTrafficVariable()
    {
        var psi = ProcessCommandRunner.BuildStartInfo(@"C:\x\claude.exe", ["plugin", "list"]);
        Assert.NotNull(psi);
        Assert.Equal("1", psi!.Environment["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"]);
        Assert.Equal(@"C:\x\claude.exe", psi.FileName);
    }

    // ---- ProcessCommandRunner (real processes, harmless commands only) ----

    [Fact]
    public void ProcessRunner_CapturesStdoutAndExitCode_WithoutShell()
    {
        var r = new ProcessCommandRunner().Run("cmd.exe", ["/c", "echo hello & exit 3"], TimeSpan.FromSeconds(10));
        Assert.Equal(3, r.ExitCode);
        Assert.Contains("hello", r.StdOut);
        Assert.False(r.TimedOut);
    }

    [Fact]
    public void ProcessRunner_CmdShim_RunsThroughCmd()
    {
        using var t = new TempDir();
        var shim = Path.Combine(t.Path, "fake claude.cmd");
        File.WriteAllText(shim, "@echo shim %~1" + Environment.NewLine);
        var r = new ProcessCommandRunner().Run(shim, ["arg1"], TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("shim arg1", r.StdOut);
    }

    [Fact]
    public void ProcessRunner_Timeout_KillsAndFlags()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = new ProcessCommandRunner().Run("ping.exe", ["-n", "30", "127.0.0.1"], TimeSpan.FromMilliseconds(500));
        Assert.True(r.TimedOut);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ProcessRunner_MissingExecutable_ReturnsFailureNotThrow()
    {
        var r = new ProcessCommandRunner().Run(@"C:\definitely\missing\claude.exe", [], TimeSpan.FromSeconds(5));
        Assert.NotEqual(0, r.ExitCode);
        Assert.False(r.TimedOut);
    }

    // ---- Fix round 1 ----

    [Fact]
    public void ProcessRunner_CmdShim_PathWithSpaces_AndArgWithSpaces_ArriveIntact()
    {
        using var t = new TempDir();
        var dir = Path.Combine(t.Path, "my dir");
        Directory.CreateDirectory(dir);
        var shim = Path.Combine(dir, "fake claude.cmd");
        File.WriteAllText(shim, "@echo [%~1][%~2][%~3]" + Environment.NewLine);
        var r = new ProcessCommandRunner().Run(shim, ["plain", "two words", @"C:\a b\c"], TimeSpan.FromSeconds(10));
        Assert.Equal(0, r.ExitCode);
        Assert.Contains(@"[plain][two words][C:\a b\c]", r.StdOut);
    }

    [Theory]
    [InlineData("a&b")]
    [InlineData("a|b")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a^b")]
    [InlineData("%PATH%")]
    [InlineData("a\"b")]
    [InlineData("(x)")]
    [InlineData("hi!")]
    [InlineData("a\nb")]
    public void ProcessRunner_CmdShim_RefusesDangerousArgument_NoProcessStarted(string arg)
    {
        using var t = new TempDir();
        var marker = Path.Combine(t.Path, "ran.txt");
        var shim = Path.Combine(t.Path, "s.cmd");
        File.WriteAllText(shim, "@echo x > \"" + marker + "\"" + Environment.NewLine);
        var r = new ProcessCommandRunner().Run(shim, [arg], TimeSpan.FromSeconds(10));
        Assert.NotEqual(0, r.ExitCode);
        Assert.False(r.TimedOut);
        Assert.False(string.IsNullOrWhiteSpace(r.StdErr));
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void ProcessRunner_CmdShim_RefusesDangerousShimPath()
    {
        using var t = new TempDir();
        var dir = Path.Combine(t.Path, "a&b");
        Directory.CreateDirectory(dir);
        var shim = Path.Combine(dir, "s.cmd");
        File.WriteAllText(shim, "@echo hi" + Environment.NewLine);
        var r = new ProcessCommandRunner().Run(shim, [], TimeSpan.FromSeconds(10));
        Assert.NotEqual(0, r.ExitCode);
        Assert.DoesNotContain("hi", r.StdOut);
    }

    [Fact]
    public void ProcessRunner_DetachedGrandchildHoldingPipe_DoesNotHang()
    {
        using var t = new TempDir();
        var shim = Path.Combine(t.Path, "g.cmd");
        // The grandchild inherits our stdout pipe and outlives the shim.
        File.WriteAllText(shim, "@echo done" + Environment.NewLine +
            "@start \"\" /b ping.exe -n 15 127.0.0.1" + Environment.NewLine);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = new ProcessCommandRunner().Run(shim, [], TimeSpan.FromSeconds(30));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), sw.Elapsed.ToString());
        Assert.Equal(0, r.ExitCode);
    }

    [Fact]
    public void Install_MarketplaceAlreadyAtSameDir_SkipsAdd()
    {
        using var e = new Env();
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.ModDir);
        var r = e.Installer().Install();
        Assert.True(r.Success, r.Message);
        Assert.Equal(["plugin install khaiusage-feed@khaiusage --scope user --json"], e.Runner.Mutations);
    }

    [Fact]
    public void Remove_MarketplaceListFails_ReportsIt()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        e.Runner.Scripted["plugin marketplace list --json"] = new(1, "", "list broke", false);
        var r = e.Installer().Remove();
        Assert.False(r.Success);
        Assert.Contains("marketplace", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list broke", r.Message);
        Assert.Single(e.Runner.Mutations);
    }

    [Fact]
    public void Remove_MarketplaceListTimesOut_ReportsIt()
    {
        using var e = new Env();
        e.Runner.PluginListOut = ForMod(Fixture("plugin-list-installed.json"), e.ModDir);
        e.Runner.Scripted["plugin marketplace list --json"] = new(-1, "", "", true);
        var r = e.Installer().Remove();
        Assert.False(r.Success);
        Assert.Contains("timed out", r.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Remove_PluginAbsent_SkipsUninstall_RemovesOwnMarketplace_WithNote()
    {
        using var e = new Env();
        e.Runner.PluginListOut = Fixture("plugin-list-none.json");
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), e.ModDir);
        var r = e.Installer().Remove();
        Assert.True(r.Success, r.Message);
        Assert.Contains("already", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["plugin marketplace remove khaiusage"], e.Runner.Mutations);
    }

    [Fact]
    public void Remove_PluginAbsent_ForeignMarketplace_NoMutations()
    {
        using var e = new Env();
        var foreign = e.NewDir("elsewhere");
        Env.MakeMod(foreign, "someone-elses-plugin");
        e.Runner.PluginListOut = Fixture("plugin-list-none.json");
        e.Runner.MarketListOut = ForMod(Fixture("marketplace-list-khaiusage.json"), foreign);
        var r = e.Installer().Remove();
        Assert.True(r.Success, r.Message);
        Assert.Empty(e.Runner.Mutations);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    public void Remove_PluginListFails_FailureAndNoMutations(int exit, bool timedOut)
    {
        using var e = new Env();
        e.Runner.Scripted["plugin list --json"] = new(exit, "", "list broke", timedOut);
        var r = e.Installer().Remove();
        Assert.False(r.Success);
        Assert.Empty(e.Runner.Mutations);
    }

    [Fact]
    public void Remove_PluginListNotJson_FailureAndNoMutations()
    {
        using var e = new Env();
        e.Runner.PluginListOut = "garbage";
        var r = e.Installer().Remove();
        Assert.False(r.Success);
        Assert.Empty(e.Runner.Mutations);
    }
}
