using System.IO;
using System.Text;
using System.Text.Json;
using KhaiUSAGE.App.Services;
using Xunit;

namespace KhaiUSAGE.Tests;

/// <summary>All tests run on temp files only; the real ~/.claude/settings.json is never touched.</summary>
public class ClaudeIntegrationTests
{
    private const string Exe = @"C:\Users\X\AppData\Local\Programs\KhaiUSAGE\KhaiUSAGE.Collector.exe";
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 20, 30, TimeSpan.FromHours(7));
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static string Cmd => ClaudeIntegration.BuildCommand(Exe);

    /// <summary>The command as a JSON string literal (quotes escaped), for embedding in test JSON.</summary>
    private static string CmdJson(string command) => JsonSerializer.Serialize(command);

    private sealed class Fixture : IDisposable
    {
        private readonly TempDir _dir = new();
        public string SettingsPath { get; }
        public string BackupDir { get; }
        public ClaudeIntegration Integration { get; }

        public Fixture(string exe = Exe)
        {
            SettingsPath = Path.Combine(_dir.Path, "claude", "settings.json");
            BackupDir = Path.Combine(_dir.Path, "backups");
            Integration = new ClaudeIntegration(SettingsPath, exe, BackupDir);
        }

        public void Put(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllBytes(SettingsPath, Utf8NoBom.GetBytes(text));
        }

        public byte[] Bytes() => File.ReadAllBytes(SettingsPath);
        public string Text() => Utf8NoBom.GetString(Bytes());

        public string[] TempFiles() =>
            Directory.GetFiles(Path.GetDirectoryName(SettingsPath)!, "*.tmp");

        public void Dispose() => _dir.Dispose();
    }

    private const string SpacedExe = @"C:\Program Files\KhaiUSAGE\KhaiUSAGE.Collector.exe";

    /// <summary>
    /// A bare path runs in both Git Bash and PowerShell (Claude Code uses PowerShell when Git Bash is missing);
    /// in PowerShell a lone quoted string is only an expression that prints the path.
    /// </summary>
    [Theory]
    [InlineData(@"C:\x\KhaiUSAGE.Collector.exe", "C:/x/KhaiUSAGE.Collector.exe")]
    [InlineData(Exe, "C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe")]
    [InlineData(@"D:\Tools_1\Khai-USAGE.v2\KhaiUSAGE.Collector.exe", "D:/Tools_1/Khai-USAGE.v2/KhaiUSAGE.Collector.exe")]
    [InlineData(@"C:\Users\Khải\KhaiUSAGE.Collector.exe", "C:/Users/Khải/KhaiUSAGE.Collector.exe")]
    public void BuildCommand_SafePath_BareForwardSlashPath(string exe, string expected)
    {
        Assert.Equal(CommandForm.Bare, ClaudeIntegration.FormFor(exe));
        Assert.Equal(expected, ClaudeIntegration.BuildCommand(exe));
        Assert.Null(ClaudeIntegration.InstallPathNote(exe));
    }

    [Theory]
    [InlineData(SpacedExe, "\"C:/Program Files/KhaiUSAGE/KhaiUSAGE.Collector.exe\"")]
    [InlineData(@"C:\Apps (x86)\K&U;O'Brien\KhaiUSAGE.Collector.exe", "\"C:/Apps (x86)/K&U;O'Brien/KhaiUSAGE.Collector.exe\"")]
    public void BuildCommand_PathWithSpacesOrSpecials_DoubleQuoted_WithGitBashWarning(string exe, string expected)
    {
        Assert.Equal(CommandForm.Quoted, ClaudeIntegration.FormFor(exe));
        Assert.Equal(expected, ClaudeIntegration.BuildCommand(exe));
        Assert.Equal(ClaudeIntegration.QuotedPathWarning, ClaudeIntegration.InstallPathNote(exe));
        Assert.Equal(
            "Install path contains spaces or special characters; this works only when Claude Code uses Git Bash. " +
            @"Install to a path without spaces (the default %LOCALAPPDATA%\Programs\KhaiUSAGE is fine).",
            ClaudeIntegration.QuotedPathWarning);
    }

    [Theory]
    [InlineData(@"C:\a$b\KhaiUSAGE.Collector.exe")]
    [InlineData(@"C:\a`b\KhaiUSAGE.Collector.exe")]
    [InlineData("C:\\a\"b\\KhaiUSAGE.Collector.exe")]
    public void UnquotablePath_ConnectRefused_NothingWritten(string exe)
    {
        Assert.Equal(CommandForm.Unsupported, ClaudeIntegration.FormFor(exe));
        Assert.Throws<ArgumentException>(() => ClaudeIntegration.BuildCommand(exe));
        Assert.Equal(ClaudeIntegration.UnsupportedPathMessage, ClaudeIntegration.InstallPathNote(exe));

        using var f = new Fixture(exe);
        f.Put("{\"model\":\"x\"}");
        var before = f.Bytes();

        var result = f.Integration.Connect(Now);

        Assert.False(result.Success);
        Assert.Equal(ClaudeIntegration.UnsupportedPathMessage, result.Message);
        Assert.Contains("cannot", result.Message);
        Assert.Null(result.BackupPath);
        Assert.Equal(before, f.Bytes());
        Assert.False(Directory.Exists(f.BackupDir));
        Assert.Empty(f.TempFiles());
    }

    [Fact]
    public void UnquotablePath_NoFile_ConnectDoesNotCreateIt()
    {
        using var f = new Fixture(@"C:\a$b\KhaiUSAGE.Collector.exe");

        Assert.False(f.Integration.Connect(Now).Success);
        Assert.False(File.Exists(f.SettingsPath));
    }

    [Fact]
    public void Connect_SpacedPath_WritesQuotedCommand_WarnsGitBashOnly_RoundTrips()
    {
        using var f = new Fixture(SpacedExe);
        const string original = "{\n  \"model\": \"opus\"\n}\n";
        f.Put(original);

        var connect = f.Integration.Connect(Now);

        Assert.True(connect.Success, connect.Message);
        Assert.Contains(ClaudeIntegration.QuotedPathWarning, connect.Message);
        Assert.Equal(IntegrationState.Connected, f.Integration.GetState());
        var expected = "{\n  \"model\": \"opus\",\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": " +
                       "\"\\\"C:/Program Files/KhaiUSAGE/KhaiUSAGE.Collector.exe\\\"\"\n  }\n}\n";
        Assert.Equal(expected, f.Text());

        Assert.True(f.Integration.Disconnect(Now).Success);
        Assert.Equal(original, f.Text());
    }

    [Theory]
    // the configured (safe) exe, bare and quoted, any case: Connected
    [InlineData(Exe, "C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe", IntegrationState.Connected)]
    [InlineData(Exe, "\"C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe\"", IntegrationState.Connected)]
    [InlineData(Exe, "c:/users/x/appdata/local/programs/khaiusage/khaiusage.collector.exe", IntegrationState.Connected)]
    // backslashes break in bash: offer Reconnect
    [InlineData(Exe, @"""C:\Users\X\AppData\Local\Programs\KhaiUSAGE\KhaiUSAGE.Collector.exe""", IntegrationState.ConnectedElsewhere)]
    // another copy, bare and quoted: ConnectedElsewhere
    [InlineData(Exe, "D:/Other/KhaiUSAGE.Collector.exe", IntegrationState.ConnectedElsewhere)]
    [InlineData(Exe, "\"D:/Other/KhaiUSAGE.Collector.exe\"", IntegrationState.ConnectedElsewhere)]
    // the configured spaced exe: only the quoted form is a single path
    [InlineData(SpacedExe, "\"C:/Program Files/KhaiUSAGE/KhaiUSAGE.Collector.exe\"", IntegrationState.Connected)]
    [InlineData(SpacedExe, "C:/Program Files/KhaiUSAGE/KhaiUSAGE.Collector.exe", IntegrationState.OtherStatusLine)]
    [InlineData(SpacedExe, "C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe", IntegrationState.ConnectedElsewhere)]
    // not a single path: never ours
    [InlineData(Exe, "C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe --x", IntegrationState.OtherStatusLine)]
    [InlineData(Exe, "& \"C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe\"", IntegrationState.OtherStatusLine)]
    public void GetState_BareAndQuotedForms(string exe, string command, IntegrationState expected)
    {
        using var f = new Fixture(exe);
        f.Put("{\"statusLine\":{\"type\":\"command\",\"command\":" + CmdJson(command) + "}}");

        Assert.Equal(expected, f.Integration.GetState());
    }

    [Theory]
    [InlineData(null, IntegrationState.NotConnected)]
    [InlineData("{}", IntegrationState.NotConnected)]
    [InlineData("{\"model\":\"x\"}", IntegrationState.NotConnected)]
    [InlineData("{\"statusLine\":{\"type\":\"command\",\"command\":CMD}}", IntegrationState.Connected)]
    [InlineData("{\"statusLine\":{\"type\":\"command\",\"command\":ELSEWHERE}}", IntegrationState.ConnectedElsewhere)]
    [InlineData("{\"statusLine\":{\"type\":\"command\",\"command\":\"~/.claude/x.sh\"}}", IntegrationState.OtherStatusLine)]
    [InlineData("{\"statusLine\":\"weird\"}", IntegrationState.OtherStatusLine)]
    [InlineData("not json", IntegrationState.Invalid)]
    [InlineData("[]", IntegrationState.Invalid)]
    [InlineData("{\"a\":1,\"a\":2}", IntegrationState.Invalid)]
    [InlineData("{\"a\":1,}", IntegrationState.Invalid)]
    [InlineData("", IntegrationState.Invalid)]
    public void GetState_Classifies(string? content, IntegrationState expected)
    {
        using var f = new Fixture();
        if (content is not null)
        {
            f.Put(content
                .Replace("ELSEWHERE", CmdJson("\"D:/Old/KhaiUSAGE/KhaiUSAGE.Collector.exe\""))
                .Replace("CMD", CmdJson(Cmd)));
        }

        Assert.Equal(expected, f.Integration.GetState());
    }

    [Theory]
    [InlineData("\"D:/Old/KhaiUSAGE/KhaiUSAGE.Collector.exe\"", IntegrationState.ConnectedElsewhere)]
    [InlineData("  \"D:/Old Dir/khaiusage.collector.EXE\"  ", IntegrationState.ConnectedElsewhere)]
    [InlineData("D:/Old/KhaiUSAGE.Collector.exe", IntegrationState.ConnectedElsewhere)]
    [InlineData("\"C:\\Apps\\KhaiUSAGE.Collector.exe\"", IntegrationState.ConnectedElsewhere)]
    [InlineData("bash -c \"other && C:/x/KhaiUSAGE.Collector.exe\"", IntegrationState.OtherStatusLine)]
    [InlineData("other.sh && \"C:/x/KhaiUSAGE.Collector.exe\"", IntegrationState.OtherStatusLine)]
    [InlineData("\"C:/x/KhaiUSAGE.Collector.exe\" --flag", IntegrationState.OtherStatusLine)]
    [InlineData("\"C:/x/KhaiUSAGE.Collector.exe\" | tee log", IntegrationState.OtherStatusLine)]
    [InlineData("C:/x/KhaiUSAGE.Collector.exe;rm", IntegrationState.OtherStatusLine)]
    [InlineData("\"C:/x/KhaiUSAGE.Collector.exe.bak\"", IntegrationState.OtherStatusLine)]
    [InlineData("\"C:/x/NotKhaiUSAGE.Collector.exe\"", IntegrationState.OtherStatusLine)]
    [InlineData("\"$(evil)/KhaiUSAGE.Collector.exe\"", IntegrationState.OtherStatusLine)]
    [InlineData("\"C:/x/KhaiUSAGE.Collector.exe", IntegrationState.OtherStatusLine)]
    public void GetState_ConnectedElsewhere_OnlyForASinglePath(string command, IntegrationState expected)
    {
        using var f = new Fixture();
        f.Put("{\"statusLine\":{\"type\":\"command\",\"command\":" + CmdJson(command) + "}}");

        Assert.Equal(expected, f.Integration.GetState());
    }

    [Fact]
    public void CompositeCommand_ContainingCollector_IsNotTouched()
    {
        using var f = new Fixture();
        f.Put("{\"statusLine\":{\"type\":\"command\",\"command\":" + CmdJson("bash -c \"other && C:/x/KhaiUSAGE.Collector.exe\"") + "}}");
        var before = f.Bytes();

        Assert.False(f.Integration.Connect(Now).Success);
        Assert.Equal(before, f.Bytes());
        Assert.False(f.Integration.Disconnect(Now).Success);
        Assert.Equal(before, f.Bytes());
    }

    [Fact]
    public void GetState_NestedDuplicateKeys_Invalid()
    {
        using var f = new Fixture();
        f.Put("{\"env\":{\"A\":\"1\",\"A\":\"2\"}}");

        Assert.Equal(IntegrationState.Invalid, f.Integration.GetState());
        Assert.False(f.Integration.Connect(Now).Success);
    }

    /// <summary>
    /// Creating a symlink needs Developer Mode or the SeCreateSymbolicLink privilege; when the machine does not
    /// allow it the test returns early (passes without asserting) because the scenario cannot be set up.
    /// </summary>
    [Fact]
    public void SymlinkedSettings_Refused_LinkAndTargetUnchanged()
    {
        using var f = new Fixture();
        var targetPath = Path.Combine(Path.GetDirectoryName(f.BackupDir)!, "real-settings.json");
        const string original = "{\n  \"model\": \"opus\"\n}\n";
        File.WriteAllText(targetPath, original);
        Directory.CreateDirectory(Path.GetDirectoryName(f.SettingsPath)!);
        try
        {
            File.CreateSymbolicLink(f.SettingsPath, targetPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // symlinks not permitted on this machine
        }

        var connect = f.Integration.Connect(Now);

        Assert.False(connect.Success);
        Assert.Contains("link", connect.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllText(targetPath));
        Assert.NotNull(new FileInfo(f.SettingsPath).LinkTarget);
        Assert.Empty(f.TempFiles());
        Assert.False(Directory.Exists(f.BackupDir) && Directory.EnumerateFiles(f.BackupDir).Any());

        // Linked file that already has our statusLine: Disconnect refuses too.
        var connected = "{\"statusLine\":{\"type\":\"command\",\"command\":" + CmdJson(Cmd) + "}}";
        File.WriteAllText(targetPath, connected);
        Assert.Equal(IntegrationState.Connected, f.Integration.GetState());
        var disconnect = f.Integration.Disconnect(Now);
        Assert.False(disconnect.Success);
        Assert.Contains("link", disconnect.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(connected, File.ReadAllText(targetPath));
        Assert.NotNull(new FileInfo(f.SettingsPath).LinkTarget);
    }

    /// <summary>
    /// A directory junction is a reparse point that a standard user can create (unlike a symlink), so this
    /// exercises the reparse-point guard on every machine: the settings path itself is a junction.
    /// </summary>
    [Fact]
    public void ReparsePointAtSettingsPath_Refused_Untouched()
    {
        using var f = new Fixture();
        var targetDir = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(f.BackupDir)!, "junction-target")).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(f.SettingsPath)!);
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                   "cmd.exe", ["/c", "mklink", "/J", f.SettingsPath, targetDir])
               { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            mklink.StandardOutput.ReadToEnd();
            mklink.StandardError.ReadToEnd();
            mklink.WaitForExit();
            Assert.Equal(0, mklink.ExitCode);
        }
        Assert.True(File.GetAttributes(f.SettingsPath).HasFlag(FileAttributes.ReparsePoint));

        foreach (var result in new[] { f.Integration.Connect(Now), f.Integration.Disconnect(Now) })
        {
            Assert.False(result.Success);
            Assert.Contains("link", result.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.BackupPath);
        }
        Assert.True(File.GetAttributes(f.SettingsPath).HasFlag(FileAttributes.ReparsePoint));
        Assert.Empty(Directory.EnumerateFileSystemEntries(targetDir));
        Assert.Empty(f.TempFiles());
        Directory.Delete(f.SettingsPath); // removes the junction only
    }

    [Fact]
    public void Connect_AddsOnlyStatusLine_AtEnd_KeepsOthers()
    {
        using var f = new Fixture();
        const string original = "{\n  \"permissions\": {\n    \"allow\": [\n      \"Bash(ls:*)\"\n    ]\n  },\n  \"model\": \"opus\",\n  \"theme\": \"dark\"\n}\n";
        f.Put(original);

        var result = f.Integration.Connect(Now);

        Assert.True(result.Success, result.Message);
        using var doc = JsonDocument.Parse(f.Bytes());
        Assert.Equal(["permissions", "model", "theme", "statusLine"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("Bash(ls:*)", doc.RootElement.GetProperty("permissions").GetProperty("allow")[0].GetString());
        Assert.Equal("opus", doc.RootElement.GetProperty("model").GetString());
        Assert.Equal("dark", doc.RootElement.GetProperty("theme").GetString());
        var statusLine = doc.RootElement.GetProperty("statusLine");
        Assert.Equal(["type", "command"], statusLine.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("command", statusLine.GetProperty("type").GetString());
        Assert.Equal(Cmd, statusLine.GetProperty("command").GetString());

        Assert.NotNull(result.BackupPath);
        Assert.Equal(Path.Combine(f.BackupDir, "claude-settings.20261209-102030.json"), result.BackupPath);
        Assert.Equal(Utf8NoBom.GetBytes(original), File.ReadAllBytes(result.BackupPath!));
        Assert.Equal(IntegrationState.Connected, f.Integration.GetState());
        Assert.Empty(f.TempFiles());
    }

    [Fact]
    public void Connect_WritesClaudeCodeStyle_Exactly()
    {
        using var f = new Fixture();
        f.Put("{\n  \"model\": \"opus\"\n}\n");

        Assert.True(f.Integration.Connect(Now).Success);

        var expected = "{\n  \"model\": \"opus\",\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": " +
                       "\"C:/Users/X/AppData/Local/Programs/KhaiUSAGE/KhaiUSAGE.Collector.exe\"\n  }\n}\n";
        Assert.Equal(Utf8NoBom.GetBytes(expected), f.Bytes());
    }

    public static TheoryData<string> PreservedFiles => new()
    {
        // LF + trailing newline (Claude Code's own style)
        "{\n  \"model\": \"opus\",\n  \"theme\": \"dark\"\n}\n",
        // CRLF + no trailing newline
        "{\r\n  \"model\": \"opus\",\r\n  \"permissions\": {\r\n    \"allow\": [\r\n      \"Read\"\r\n    ]\r\n  }\r\n}",
        // non-ASCII and HTML-sensitive characters stay raw
        "{\n  \"note\": \"Tiếng Việt <&> 'q' + 日本 😀\",\n  \"model\": \"x\"\n}\n",
        // empty containers are written as {} and [] (JSON.stringify style)
        "{\n  \"env\": {},\n  \"list\": [],\n  \"nested\": {\n    \"inner\": []\n  }\n}\n",
        // numbers keep their text; booleans and null
        "{\n  \"big\": 1000000,\n  \"half\": 0.5,\n  \"neg\": -3,\n  \"on\": true,\n  \"off\": false,\n  \"none\": null\n}\n",
        // escapes as JSON.stringify writes them
        "{\n  \"path\": \"C:\\\\Users\\\\x\",\n  \"quote\": \"say \\\"hi\\\"\",\n  \"ctl\": \"a\\nb\\tc\\u0001\",\n  \"slash\": \"a/b\"\n}\n",
        // empty root object
        "{}\n",
        // arrays of objects and nested arrays
        "{\n  \"hooks\": {\n    \"Stop\": [\n      {\n        \"matcher\": \"\",\n        \"hooks\": [\n          {\n            \"type\": \"command\",\n            \"command\": \"echo done\"\n          }\n        ]\n      }\n    ]\n  },\n  \"matrix\": [\n    [\n      1,\n      2\n    ],\n    []\n  ]\n}\n",
    };

    [Theory]
    [MemberData(nameof(PreservedFiles))]
    public void ConnectThenDisconnect_PreservesBytes(string original)
    {
        using var f = new Fixture();
        f.Put(original);
        var before = f.Bytes();

        var connect = f.Integration.Connect(Now);
        Assert.True(connect.Success, connect.Message);
        Assert.Equal(IntegrationState.Connected, f.Integration.GetState());

        var disconnect = f.Integration.Disconnect(Now);
        Assert.True(disconnect.Success, disconnect.Message);

        Assert.Equal(before, f.Bytes());
        Assert.Equal(IntegrationState.NotConnected, f.Integration.GetState());
        Assert.Empty(f.TempFiles());
    }

    [Fact]
    public void Connect_CrlfFile_KeepsCrlf()
    {
        using var f = new Fixture();
        f.Put("{\r\n  \"model\": \"opus\"\r\n}\r\n");

        Assert.True(f.Integration.Connect(Now).Success);

        var text = f.Text();
        Assert.Contains("\"statusLine\": {\r\n    \"type\": \"command\",\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.EndsWith("}\r\n", text);
    }

    [Fact]
    public void Connect_OtherStatusLine_Refuses_FileUnchanged()
    {
        using var f = new Fixture();
        f.Put("{\"statusLine\":{\"type\":\"command\",\"command\":\"~/.claude/x.sh\"}}");
        var before = f.Bytes();

        var result = f.Integration.Connect(Now);

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.Equal(before, f.Bytes());
        Assert.False(Directory.Exists(f.BackupDir) && Directory.EnumerateFiles(f.BackupDir).Any());
    }

    [Fact]
    public void Connect_Invalid_Refuses_FileUnchanged()
    {
        using var f = new Fixture();
        f.Put("{ \"model\": \"x\", // comment\n}");
        var before = f.Bytes();

        var result = f.Integration.Connect(Now);

        Assert.False(result.Success);
        Assert.Equal(before, f.Bytes());
        Assert.Empty(f.TempFiles());
    }

    [Fact]
    public void Disconnect_OtherStatusLine_Refuses()
    {
        using var f = new Fixture();
        f.Put("{\"statusLine\":{\"type\":\"command\",\"command\":\"~/.claude/x.sh\"}}");
        var before = f.Bytes();

        var result = f.Integration.Disconnect(Now);

        Assert.False(result.Success);
        Assert.Equal(before, f.Bytes());
    }

    [Fact]
    public void Disconnect_Invalid_Refuses()
    {
        using var f = new Fixture();
        f.Put("not json");

        Assert.False(f.Integration.Disconnect(Now).Success);
        Assert.Equal("not json", f.Text());
    }

    [Fact]
    public void Connect_ConnectedElsewhere_Repoints()
    {
        using var f = new Fixture();
        var old = CmdJson("\"D:/Old/KhaiUSAGE.Collector.exe\"");
        f.Put("{\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": " + old + "\n  },\n  \"model\": \"opus\"\n}\n");
        Assert.Equal(IntegrationState.ConnectedElsewhere, f.Integration.GetState());

        var result = f.Integration.Connect(Now);

        Assert.True(result.Success, result.Message);
        Assert.Equal(IntegrationState.Connected, f.Integration.GetState());
        using var doc = JsonDocument.Parse(f.Bytes());
        // the existing statusLine keeps its position
        Assert.Equal(["statusLine", "model"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(Cmd, doc.RootElement.GetProperty("statusLine").GetProperty("command").GetString());
        Assert.NotNull(result.BackupPath);
    }

    [Fact]
    public void Connect_AlreadyConnected_NoWrite()
    {
        using var f = new Fixture();
        f.Put("{\"statusLine\":{\"type\":\"command\",\"command\":" + CmdJson(Cmd) + "}}");
        var before = f.Bytes();

        var result = f.Integration.Connect(Now);

        Assert.True(result.Success);
        Assert.Null(result.BackupPath);
        Assert.Equal(before, f.Bytes());
    }

    [Fact]
    public void Disconnect_ConnectedElsewhere_RemovesStatusLine()
    {
        using var f = new Fixture();
        f.Put("{\n  \"model\": \"opus\",\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": " +
              CmdJson("\"D:/Old/KhaiUSAGE.Collector.exe\"") + "\n  }\n}\n");

        var result = f.Integration.Disconnect(Now);

        Assert.True(result.Success, result.Message);
        Assert.Equal("{\n  \"model\": \"opus\"\n}\n", f.Text());
        Assert.NotNull(result.BackupPath);
    }

    [Fact]
    public void Disconnect_NotConnected_NoWrite()
    {
        using var f = new Fixture();
        f.Put("{\"model\":\"x\"}");

        var result = f.Integration.Disconnect(Now);

        Assert.True(result.Success);
        Assert.Null(result.BackupPath);
        Assert.Equal("{\"model\":\"x\"}", f.Text());
    }

    [Fact]
    public void Connect_NoFile_CreatesFile_ThenDisconnect_LeavesEmptyObject()
    {
        using var f = new Fixture();

        var connect = f.Integration.Connect(Now);

        Assert.True(connect.Success, connect.Message);
        Assert.Null(connect.BackupPath);
        Assert.Equal(IntegrationState.Connected, f.Integration.GetState());
        Assert.EndsWith("}\n", f.Text());
        Assert.DoesNotContain("\r", f.Text());

        var disconnect = f.Integration.Disconnect(Now);

        Assert.True(disconnect.Success, disconnect.Message);
        Assert.Equal("{}\n", f.Text());
    }

    [Fact]
    public void Backups_SameSecond_GetSuffix()
    {
        using var f = new Fixture();
        f.Put("{\"model\":\"x\"}");

        var first = f.Integration.Connect(Now);
        var second = f.Integration.Disconnect(Now);

        Assert.Equal(Path.Combine(f.BackupDir, "claude-settings.20261209-102030.json"), first.BackupPath);
        Assert.Equal(Path.Combine(f.BackupDir, "claude-settings.20261209-102030-1.json"), second.BackupPath);
        Assert.Equal("{\"model\":\"x\"}", File.ReadAllText(first.BackupPath!));
        Assert.Contains("statusLine", File.ReadAllText(second.BackupPath!));
    }

    [Fact]
    public void Connect_FileChangedDuringWrite_Aborts()
    {
        using var f = new Fixture();
        f.Put("{\n  \"model\": \"opus\"\n}\n");
        const string modified = "{\n  \"model\": \"opus\",\n  \"theme\": \"light\"\n}\n";
        f.Integration.BeforeCommitForTest = () => File.WriteAllText(f.SettingsPath, modified);

        var result = f.Integration.Connect(Now);

        Assert.False(result.Success);
        Assert.Contains("changed", result.Message);
        Assert.Equal(modified, f.Text());
        Assert.Empty(f.TempFiles());
    }

    [Fact]
    public void Connect_FileCreatedDuringWrite_Aborts()
    {
        using var f = new Fixture();
        f.Integration.BeforeCommitForTest = () => f.Put("{\"model\":\"x\"}");

        var result = f.Integration.Connect(Now);

        Assert.False(result.Success);
        Assert.Contains("changed", result.Message);
        Assert.Equal("{\"model\":\"x\"}", f.Text());
        Assert.Empty(f.TempFiles());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("{\"model\":\"x\"}", false)]
    [InlineData("{\"disableAllHooks\":false}", false)]
    [InlineData("{\"disableAllHooks\":true}", true)]
    [InlineData("{\"allowManagedHooksOnly\":true}", true)]
    [InlineData("{\"statusLine\":{}}", true)]
    [InlineData("{\"statusLine\":1,\"statusLine\":2}", true)]
    [InlineData("{\"env\":{\"A\":1,\"A\":2}}", true)]
    [InlineData("garbage {", true)]
    [InlineData("[]", true)]
    [InlineData("{\"pluginConfigs\":{\"cc-plugin-sec-default@builtin\":{\"options\":{\"allowManagedModsOnly\":true}}}}", true)]
    [InlineData("{\"pluginConfigs\":{\"cc-plugin-sec-default@builtin\":{\"options\":{\"allowManagedModsOnly\":false}}}}", false)]
    public void ManagedPolicyWarning_Detects(string? json, bool warns)
    {
        var warning = ClaudeIntegration.ManagedPolicyWarning(json);
        if (warns) Assert.False(string.IsNullOrWhiteSpace(warning));
        else Assert.Null(warning);
    }

    [Fact]
    public void ManagedPolicyWarning_ManagedStatusLine_OnlyAffectsLegacyStatusLine()
    {
        var w = ClaudeIntegration.ManagedPolicyWarning("{\"statusLine\":{\"type\":\"command\",\"command\":\"x\"}}")!;
        Assert.Contains("legacy", w, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("may block the KhaiUSAGE mod", w);
    }

    [Theory]
    [InlineData("{\"disableAllHooks\":true}", "disableAllHooks")]
    [InlineData("{\"allowManagedHooksOnly\":true}", "allowManagedHooksOnly")]
    [InlineData("{\"pluginConfigs\":{\"cc-plugin-sec-default@builtin\":{\"options\":{\"allowManagedModsOnly\":true}}}}", "allowManagedModsOnly")]
    public void ManagedPolicyWarning_ModBlockingReasons_SayTheModMayBeBlocked(string json, string reason)
    {
        var w = ClaudeIntegration.ManagedPolicyWarning(json)!;
        Assert.Contains("may block the KhaiUSAGE mod", w);
        Assert.Contains(reason, w);
    }

    [Fact]
    public void ManagedPolicyWarning_StatusLineAndModBlocker_MentionsBoth()
    {
        var w = ClaudeIntegration.ManagedPolicyWarning("{\"statusLine\":{},\"disableAllHooks\":true}")!;
        Assert.Contains("may block the KhaiUSAGE mod", w);
        Assert.Contains("legacy", w, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManagedPolicyWarning_Unparseable_SaysCannotVerify()
    {
        var warning = ClaudeIntegration.ManagedPolicyWarning("{\"statusLine\":1,\"statusLine\":2}");
        Assert.NotNull(warning);
        Assert.Contains("could not be read", warning);
        Assert.Contains("could not be read", ClaudeIntegration.ManagedPolicyWarning("garbage {"));
    }

    [Fact]
    public void ManagedPolicyWarning_AnySourceCounts()
    {
        Assert.Null(ClaudeIntegration.ManagedPolicyWarning(Array.Empty<string>()));
        Assert.Null(ClaudeIntegration.ManagedPolicyWarning(["{\"model\":\"x\"}", "{}"]));
        Assert.NotNull(ClaudeIntegration.ManagedPolicyWarning(["{\"model\":\"x\"}", "{\"allowManagedHooksOnly\":true}"]));
        Assert.NotNull(ClaudeIntegration.ManagedPolicyWarning(["{\"statusLine\":{\"type\":\"command\",\"command\":\"x\"}}", "{}"]));
    }

    [Fact]
    public void ReadManagedSettingsSources_ReadsFileAndDropIns()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "managed-settings.json"), "{\"model\":\"x\"}");
        var dropIns = Directory.CreateDirectory(Path.Combine(dir.Path, "managed-settings.d")).FullName;
        File.WriteAllText(Path.Combine(dropIns, "20-hooks.json"), "{\"disableAllHooks\":true}");
        File.WriteAllText(Path.Combine(dropIns, "10-base.json"), "{\"theme\":\"dark\"}");
        File.WriteAllText(Path.Combine(dropIns, "notes.txt"), "ignored");

        var sources = ClaudeIntegration.ReadManagedSettingsSources(dir.Path, includeRegistry: false);

        Assert.Equal(["{\"model\":\"x\"}", "{\"theme\":\"dark\"}", "{\"disableAllHooks\":true}"], sources);
        Assert.NotNull(ClaudeIntegration.ManagedPolicyWarning(sources));
    }

    [Fact]
    public void ReadManagedSettingsSources_OnlyDropIn_OrNothing()
    {
        using var dir = new TempDir();
        Assert.Empty(ClaudeIntegration.ReadManagedSettingsSources(dir.Path, includeRegistry: false));
        Assert.Empty(ClaudeIntegration.ReadManagedSettingsSources(Path.Combine(dir.Path, "missing"), includeRegistry: false));

        var dropIns = Directory.CreateDirectory(Path.Combine(dir.Path, "managed-settings.d")).FullName;
        File.WriteAllText(Path.Combine(dropIns, "a.json"), "{\"statusLine\":{}}");

        var sources = ClaudeIntegration.ReadManagedSettingsSources(dir.Path, includeRegistry: false);

        Assert.Equal(["{\"statusLine\":{}}"], sources);
        Assert.NotNull(ClaudeIntegration.ManagedPolicyWarning(sources));
    }
}
