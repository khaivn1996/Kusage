using System.Text.Json;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;

namespace KhaiUSAGE.Tests;

public sealed class SetupRunnerTests : IDisposable
{
    private const string Exe = @"C:\Users\u\AppData\Local\Programs\KhaiUSAGE\KhaiUSAGE.exe";
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 8, 30, 0, TimeSpan.FromHours(7));

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "khaiusage-setup-" + Guid.NewGuid().ToString("N"));
    private readonly FakeMod _mod = new();
    private readonly FakeAutoStart _autoStart = new();
    private readonly FakeStatusLine _statusLine = new();

    public SetupRunnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string MarkerPath => Path.Combine(_dir, SetupRunner.MarkerFileName);

    private void MarkInstalledBefore() => File.WriteAllText(MarkerPath, "{\"version\":\"0.9.0\"}");

    private SetupRunner Runner(bool testMode = false, bool statusLineWritable = true, bool markerWritable = true) =>
        new(_mod, _autoStart, _statusLine, MarkerPath, Exe, testMode, () => Now, statusLineWritable, markerWritable);

    private void WriteMarker(bool modConfigured) =>
        File.WriteAllText(MarkerPath, "{\"version\":\"1.0.0\",\"lastInstallUtc\":\"2026-12-01T00:00:00+00:00\",\"modConfigured\":"
            + (modConfigured ? "true" : "false") + "}");

    private bool? MarkerModConfigured()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(MarkerPath));
        return doc.RootElement.TryGetProperty("modConfigured", out var v) ? v.GetBoolean() : null;
    }

    private static SetupStep Step(SetupReport report, string name) => Assert.Single(report.Steps, s => s.Name == name);

    // ---- Install: mod ----

    [Fact]
    public void Install_TestMode_ModSkipped()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner(testMode: true).Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("test mode", step.Message);
        Assert.Equal(0, _mod.StatusCalls);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Theory]
    [InlineData(ModState.ClaudeNotFound)]
    [InlineData(ModState.TooOld)]
    public void Install_ClaudeNotFoundOrTooOld_SkippedWithGuidance(ModState state)
    {
        _mod.Status = new ModStatus(state, state == ModState.TooOld ? "2.0.1" : null, null, null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("Claude Desktop", step.Message);
        Assert.Contains("Settings → Claude Code → Install mod", step.Message);
        Assert.DoesNotContain("Connect", step.Message);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(0, report.ExitCode);
        Assert.False(MarkerModConfigured());
    }

    [Fact]
    public void Install_NotInstalledFirst_Installs()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Ok, step.Outcome);
        Assert.Equal(1, _mod.InstallCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void Install_NotInstalledFirst_InstallFails_Failed()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        _mod.InstallResult = new IntegrationResult(false, "'Install' failed: boom", null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Failed, step.Outcome);
        Assert.Contains("boom", step.Message);
        Assert.Equal(2, report.ExitCode);
        Assert.True(File.Exists(MarkerPath));
        Assert.False(MarkerModConfigured());
    }

    [Fact]
    public void Install_FirstRunClaudeNotFound_SecondRunInstalls()
    {
        _mod.Status = new ModStatus(ModState.ClaudeNotFound, null, null, null);
        Runner().Install();

        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "mod").Outcome);
        Assert.Equal(1, _mod.InstallCalls);
        Assert.True(MarkerModConfigured());
    }

    [Fact]
    public void Install_FirstRunInstallFailed_SecondRunRetries()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        _mod.InstallResult = new IntegrationResult(false, "'Install' failed: boom", null);
        Runner().Install();

        _mod.InstallResult = new IntegrationResult(true, "The KhaiUSAGE mod is installed.", null);
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "mod").Outcome);
        Assert.Equal(2, _mod.InstallCalls);
        Assert.True(MarkerModConfigured());
    }

    [Fact]
    public void Install_ModConfiguredFalse_NotInstalled_Installs()
    {
        WriteMarker(modConfigured: false);
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "mod").Outcome);
        Assert.Equal(1, _mod.InstallCalls);
    }

    [Fact]
    public void Install_ModConfigured_NotInstalled_SkippedRemovedEarlier()
    {
        WriteMarker(modConfigured: true);
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("removed earlier", step.Message);
        Assert.Contains("Settings → Claude Code → Install mod", step.Message);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.True(MarkerModConfigured());
    }

    [Fact]
    public void Install_CorruptMarker_TreatedAsConfiguredUpgrade()
    {
        File.WriteAllText(MarkerPath, "not json");
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Skipped, Step(report, "mod").Outcome);
        Assert.Equal(SetupOutcome.Skipped, Step(report, "autostart").Outcome);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(SetupOutcome.Ok, Step(report, "marker").Outcome);
        Assert.True(MarkerModConfigured());
    }

    [Theory]
    [InlineData(ModState.Installed)]
    [InlineData(ModState.Disabled)]
    [InlineData(ModState.InstalledElsewhere)]
    public void Install_ModPresent_MarkerModConfigured(ModState state)
    {
        WriteMarker(modConfigured: false);
        _mod.Status = new ModStatus(state, "2.1.341", @"C:\app\mod\khaiusage-feed", null);
        Runner().Install();

        Assert.True(MarkerModConfigured());
    }

    [Theory]
    [InlineData(ModState.ClaudeNotFound)]
    [InlineData(ModState.TooOld)]
    [InlineData(ModState.ModFilesMissing)]
    [InlineData(ModState.Unknown)]
    public void Install_ModNotSetUp_MarkerModConfiguredStaysFalse(ModState state)
    {
        WriteMarker(modConfigured: false);
        _mod.Status = new ModStatus(state, state == ModState.TooOld ? "2.0.1" : null, null, null);
        Runner().Install();

        Assert.False(MarkerModConfigured());
    }

    [Fact]
    public void Install_ModConfigured_StaysTrueWhenClaudeLaterMissing()
    {
        WriteMarker(modConfigured: true);
        _mod.Status = new ModStatus(ModState.ClaudeNotFound, null, null, null);
        Runner().Install();

        Assert.True(MarkerModConfigured());
    }

    [Fact]
    public void Install_TestMode_ModConfiguredUnchanged()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        Runner(testMode: true).Install();

        Assert.False(MarkerModConfigured());
    }

    [Fact]
    public void Install_NotInstalledNotFirst_DoesNotInstall()
    {
        MarkInstalledBefore();
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("removed earlier", step.Message);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void Install_Installed_OkWithoutReinstall()
    {
        MarkInstalledBefore();
        _mod.Status = new ModStatus(ModState.Installed, "2.1.341", @"C:\app\mod\khaiusage-feed", null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Ok, step.Outcome);
        Assert.Contains("up to date", step.Message);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(0, _mod.RemoveCalls);
    }

    [Fact]
    public void Install_Disabled_SkippedKeptDisabled()
    {
        _mod.Status = new ModStatus(ModState.Disabled, "2.1.341", @"C:\app\mod\khaiusage-feed", null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("kept disabled", step.Message);
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void Install_InstalledElsewhere_SkippedWithPath()
    {
        _mod.Status = new ModStatus(ModState.InstalledElsewhere, "2.1.341", @"C:\src\Kusage\mod\khaiusage-feed", null);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("another folder", step.Message);
        Assert.Contains(@"C:\src\Kusage\mod\khaiusage-feed", step.Message);
        Assert.Equal(0, _mod.InstallCalls);
    }

    [Theory]
    [InlineData(ModState.ModFilesMissing, null)]
    [InlineData(ModState.Unknown, "'plugin list' timed out.")]
    public void Install_ModFilesMissingOrUnknown_Failed(ModState state, string? detail)
    {
        _mod.Status = new ModStatus(state, "2.1.341", null, detail);
        var report = Runner().Install();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Failed, step.Outcome);
        if (detail is not null) Assert.Contains(detail, step.Message);
        Assert.False(string.IsNullOrWhiteSpace(step.Message));
        Assert.Equal(0, _mod.InstallCalls);
        Assert.Equal(2, report.ExitCode);
    }

    [Fact]
    public void Install_ModMessage_NamesClaudeSource()
    {
        _mod.Status = new ModStatus(ModState.Installed, "2.1.341", @"C:\app\mod\khaiusage-feed", null);
        _mod.ClaudeSource = "bundled with Claude Desktop";
        var step = Step(Runner().Install(), "mod");

        Assert.Contains("2.1.341", step.Message);
        Assert.Contains("bundled with Claude Desktop", step.Message);
    }

    // ---- Install: autostart ----

    [Fact]
    public void Install_TestMode_AutoStartSkipped()
    {
        _autoStart.Command = "\"C:\\old\\KhaiUSAGE.exe\"";
        var report = Runner(testMode: true).Install();

        Assert.Equal(SetupOutcome.Skipped, Step(report, "autostart").Outcome);
        Assert.Equal(0, _autoStart.EnableCalls);
    }

    [Fact]
    public void Install_AutoStartFirst_Enabled()
    {
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "autostart").Outcome);
        Assert.Equal([Exe], _autoStart.EnabledWith);
    }

    [Fact]
    public void Install_AutoStartWasOn_Enabled()
    {
        MarkInstalledBefore();
        _autoStart.Command = "\"C:\\old\\KhaiUSAGE.exe\"";
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "autostart").Outcome);
        Assert.Equal([Exe], _autoStart.EnabledWith);
    }

    [Fact]
    public void Install_AutoStartWasOff_SkippedKeptOff()
    {
        MarkInstalledBefore();
        var report = Runner().Install();

        var step = Step(report, "autostart");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("kept off", step.Message);
        Assert.Equal(0, _autoStart.EnableCalls);
    }

    // ---- Install: statusline ----

    [Fact]
    public void Install_StatusLineConnected_SkippedNotDisconnected()
    {
        _statusLine.State = IntegrationState.Connected;
        var report = Runner().Install();

        var step = Step(report, "statusline");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("Settings → Claude Code → Disconnect", step.Message);
        Assert.Equal(0, _statusLine.DisconnectCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Theory]
    [InlineData(IntegrationState.NotConnected)]
    [InlineData(IntegrationState.OtherStatusLine)]
    [InlineData(IntegrationState.ConnectedElsewhere)]
    [InlineData(IntegrationState.Invalid)]
    public void Install_StatusLineNotConnected_Ok(IntegrationState state)
    {
        _statusLine.State = state;
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "statusline").Outcome);
        Assert.Equal(0, _statusLine.DisconnectCalls);
    }

    // ---- Install: marker ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Install_Marker_WrittenOk(bool testMode)
    {
        var report = Runner(testMode).Install();

        Assert.Equal(SetupOutcome.Ok, Step(report, "marker").Outcome);
        Assert.True(File.Exists(MarkerPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(MarkerPath));
        Assert.Equal(AppInfo.Version, doc.RootElement.GetProperty("version").GetString());
        Assert.Equal(Now.UtcDateTime, doc.RootElement.GetProperty("lastInstallUtc").GetDateTimeOffset().UtcDateTime);
        // The fake mod is Installed: set up in a real run, never looked at in test mode.
        Assert.Equal(!testMode, doc.RootElement.GetProperty("modConfigured").GetBoolean());
    }

    [Fact]
    public void Install_MarkerNotWritable_SkippedTestModeNotWritten()
    {
        var report = Runner(testMode: true, markerWritable: false).Install();

        var step = Step(report, "marker");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("test mode", step.Message);
        Assert.False(File.Exists(MarkerPath));
    }

    [Fact]
    public void Install_MarkerNotWritable_ExistingMarkerUnchanged()
    {
        WriteMarker(modConfigured: true);
        var before = File.ReadAllText(MarkerPath);
        Runner(testMode: true, markerWritable: false).Install();

        Assert.Equal(before, File.ReadAllText(MarkerPath));
    }

    [Theory]
    [InlineData(false, false, false, true, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, true, true, false)]
    public void ModeFor_TestModeStatusLineAndMarker(
        bool dataDirOverridden, bool claudeSettingsOverridden, bool testMode, bool statusLineWritable, bool markerWritable)
    {
        Assert.Equal(new SetupMode(testMode, statusLineWritable, markerWritable),
            SetupRunner.ModeFor(dataDirOverridden, claudeSettingsOverridden));
    }

    [Fact]
    public void Install_Report_StepOrderActionAndVersion()
    {
        var report = Runner().Install();

        Assert.Equal("install", report.Action);
        Assert.Equal(AppInfo.Version, report.Version);
        Assert.Equal(["mod", "autostart", "statusline", "marker"], report.Steps.Select(s => s.Name));
    }

    [Fact]
    public void Install_SecondRun_IsNotFirst()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        Runner().Install();
        _autoStart.Command = null;
        _autoStart.EnabledWith.Clear();

        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Skipped, Step(report, "mod").Outcome);
        Assert.Equal(SetupOutcome.Skipped, Step(report, "autostart").Outcome);
        Assert.Equal(1, _mod.InstallCalls);
        Assert.Empty(_autoStart.EnabledWith);
    }

    // ---- Uninstall ----

    [Fact]
    public void Uninstall_TestMode_ModAndAutoStartSkipped()
    {
        _mod.Status = new ModStatus(ModState.Installed, "2.1.341", null, null);
        var report = Runner(testMode: true).Uninstall();

        Assert.Equal(SetupOutcome.Skipped, Step(report, "mod").Outcome);
        Assert.Equal(SetupOutcome.Skipped, Step(report, "autostart").Outcome);
        Assert.Equal(0, _mod.RemoveCalls);
        Assert.Equal(0, _autoStart.DisableCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void Uninstall_ClaudeNotFound_SkippedWithGuidance()
    {
        _mod.Status = new ModStatus(ModState.ClaudeNotFound, null, null, null);
        var report = Runner().Uninstall();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("claude plugin uninstall " + ClaudeModInstaller.PluginId, step.Message);
        Assert.Contains("claude plugin marketplace remove " + ClaudeModInstaller.MarketplaceName, step.Message);
        Assert.Equal(0, _mod.RemoveCalls);
    }

    [Fact]
    public void Uninstall_InstalledElsewhere_SkippedNotRemoved()
    {
        _mod.Status = new ModStatus(ModState.InstalledElsewhere, "2.1.341", @"C:\src\Kusage\mod\khaiusage-feed", null);
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Skipped, Step(report, "mod").Outcome);
        Assert.Equal(0, _mod.RemoveCalls);
    }

    [Fact]
    public void Uninstall_NotInstalled_OkNotRemoved()
    {
        _mod.Status = new ModStatus(ModState.NotInstalled, "2.1.341", null, null);
        var report = Runner().Uninstall();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Ok, step.Outcome);
        Assert.Contains("not installed", step.Message);
        Assert.Equal(0, _mod.RemoveCalls);
    }

    [Theory]
    [InlineData(ModState.Installed)]
    [InlineData(ModState.Disabled)]
    public void Uninstall_Installed_Removes(ModState state)
    {
        _mod.Status = new ModStatus(state, "2.1.341", null, null);
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Ok, Step(report, "mod").Outcome);
        Assert.Equal(1, _mod.RemoveCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void Uninstall_RemoveFails_Failed()
    {
        _mod.Status = new ModStatus(ModState.Installed, "2.1.341", null, null);
        _mod.RemoveResult = new IntegrationResult(false, "'Uninstall' failed: nope", null);
        var report = Runner().Uninstall();

        var step = Step(report, "mod");
        Assert.Equal(SetupOutcome.Failed, step.Outcome);
        Assert.Contains("nope", step.Message);
        Assert.Equal(2, report.ExitCode);
    }

    [Fact]
    public void Uninstall_StatusLineConnected_Disconnects()
    {
        _statusLine.State = IntegrationState.Connected;
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Ok, Step(report, "statusline").Outcome);
        Assert.Equal([Now], _statusLine.DisconnectedAt);
    }

    [Fact]
    public void Uninstall_DisconnectFails_Failed()
    {
        _statusLine.State = IntegrationState.Connected;
        _statusLine.DisconnectResult = new IntegrationResult(false, "settings.json is locked", null);
        var report = Runner().Uninstall();

        var step = Step(report, "statusline");
        Assert.Equal(SetupOutcome.Failed, step.Outcome);
        Assert.Contains("locked", step.Message);
        Assert.Equal(2, report.ExitCode);
    }

    [Fact]
    public void Uninstall_StatusLineConnectedNotWritable_SkippedNotDisconnected()
    {
        _statusLine.State = IntegrationState.Connected;
        var report = Runner(testMode: true, statusLineWritable: false).Uninstall();

        Assert.Equal(SetupOutcome.Skipped, Step(report, "statusline").Outcome);
        Assert.Equal(0, _statusLine.DisconnectCalls);
    }

    [Theory]
    [InlineData(IntegrationState.NotConnected)]
    [InlineData(IntegrationState.OtherStatusLine)]
    [InlineData(IntegrationState.ConnectedElsewhere)]
    public void Uninstall_StatusLineNone_OkNotDisconnected(IntegrationState state)
    {
        _statusLine.State = state;
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Ok, Step(report, "statusline").Outcome);
        Assert.Equal(0, _statusLine.DisconnectCalls);
    }

    [Fact]
    public void Uninstall_StatusLineInvalid_SkippedNotChecked()
    {
        _statusLine.State = IntegrationState.Invalid;
        var report = Runner().Uninstall();

        var step = Step(report, "statusline");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("not checked", step.Message);
        Assert.Equal(0, _statusLine.DisconnectCalls);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void Uninstall_MarkerNotWritable_SkippedNotDeleted()
    {
        MarkInstalledBefore();
        var report = Runner(testMode: true, markerWritable: false).Uninstall();

        var step = Step(report, "marker");
        Assert.Equal(SetupOutcome.Skipped, step.Outcome);
        Assert.Contains("test mode", step.Message);
        Assert.True(File.Exists(MarkerPath));
    }

    [Fact]
    public void Uninstall_AutoStart_Disabled()
    {
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Ok, Step(report, "autostart").Outcome);
        Assert.Equal(1, _autoStart.DisableCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Uninstall_Marker_DeletedOk(bool present)
    {
        if (present) MarkInstalledBefore();
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Ok, Step(report, "marker").Outcome);
        Assert.False(File.Exists(MarkerPath));
    }

    [Fact]
    public void Uninstall_Report_StepOrderAndAction()
    {
        var report = Runner().Uninstall();

        Assert.Equal("uninstall", report.Action);
        Assert.Equal(["mod", "statusline", "autostart", "marker"], report.Steps.Select(s => s.Name));
    }

    // ---- Report and errors ----

    [Fact]
    public void Report_SerializesCamelCaseStringEnums()
    {
        var report = new SetupReport("install", "1.0.0",
        [
            new SetupStep("mod", SetupOutcome.Skipped, "test mode"),
            new SetupStep("marker", SetupOutcome.Failed, "disk full"),
        ]);

        using var doc = JsonDocument.Parse(SetupReportJson.Serialize(report));
        var root = doc.RootElement;
        Assert.Equal("install", root.GetProperty("action").GetString());
        Assert.Equal("1.0.0", root.GetProperty("version").GetString());
        Assert.Equal(2, root.GetProperty("exitCode").GetInt32());
        var first = root.GetProperty("steps")[0];
        Assert.Equal("mod", first.GetProperty("name").GetString());
        Assert.Equal("Skipped", first.GetProperty("outcome").GetString());
        Assert.Equal("test mode", first.GetProperty("message").GetString());
    }

    [Fact]
    public void StepException_RecordedAsFailed_OtherStepsRun()
    {
        _mod.Throw = new InvalidOperationException("claude crashed");
        _autoStart.Throw = new UnauthorizedAccessException("registry denied");
        var report = Runner().Install();

        Assert.Equal(SetupOutcome.Failed, Step(report, "mod").Outcome);
        Assert.Equal("claude crashed", Step(report, "mod").Message);
        Assert.Equal(SetupOutcome.Failed, Step(report, "autostart").Outcome);
        Assert.Equal("registry denied", Step(report, "autostart").Message);
        Assert.Equal(SetupOutcome.Ok, Step(report, "statusline").Outcome);
        Assert.Equal(SetupOutcome.Ok, Step(report, "marker").Outcome);
        Assert.True(File.Exists(MarkerPath));
        Assert.Equal(2, report.ExitCode);
    }

    [Fact]
    public void Uninstall_StepException_OtherStepsRun()
    {
        _mod.Status = new ModStatus(ModState.Installed, "2.1.341", null, null);
        _mod.Throw = new InvalidOperationException("claude crashed");
        MarkInstalledBefore();
        var report = Runner().Uninstall();

        Assert.Equal(SetupOutcome.Failed, Step(report, "mod").Outcome);
        Assert.Equal(1, _autoStart.DisableCalls);
        Assert.False(File.Exists(MarkerPath));
        Assert.Equal(2, report.ExitCode);
    }

    // ---- Fakes ----

    private sealed class FakeMod : IModOps
    {
        public ModStatus Status { get; set; } = new(ModState.Installed, "2.1.341", null, null);
        public IntegrationResult InstallResult { get; set; } = new(true, "The KhaiUSAGE mod is installed.", null);
        public IntegrationResult RemoveResult { get; set; } = new(true, "The KhaiUSAGE mod was removed.", null);
        public string? ClaudeSource { get; set; }
        public Exception? Throw { get; set; }
        public int StatusCalls { get; private set; }
        public int InstallCalls { get; private set; }
        public int RemoveCalls { get; private set; }

        public ModStatus GetStatus()
        {
            StatusCalls++;
            if (Throw is not null) throw Throw;
            return Status;
        }

        public IntegrationResult Install()
        {
            InstallCalls++;
            return InstallResult;
        }

        public IntegrationResult Remove()
        {
            RemoveCalls++;
            return RemoveResult;
        }
    }

    private sealed class FakeAutoStart : IAutoStartOps
    {
        public string? Command { get; set; }
        public Exception? Throw { get; set; }
        public List<string> EnabledWith { get; } = [];
        public int EnableCalls => EnabledWith.Count;
        public int DisableCalls { get; private set; }

        public string? RegisteredCommand()
        {
            if (Throw is not null) throw Throw;
            return Command;
        }

        public void Enable(string exePath)
        {
            if (Throw is not null) throw Throw;
            EnabledWith.Add(exePath);
            Command = "\"" + exePath + "\"";
        }

        public void Disable()
        {
            if (Throw is not null) throw Throw;
            DisableCalls++;
            Command = null;
        }
    }

    private sealed class FakeStatusLine : IStatusLineOps
    {
        public IntegrationState State { get; set; } = IntegrationState.NotConnected;
        public IntegrationResult DisconnectResult { get; set; } = new(true, "Disconnected from Claude Code.", null);
        public List<DateTimeOffset> DisconnectedAt { get; } = [];
        public int DisconnectCalls => DisconnectedAt.Count;

        public IntegrationState GetState() => State;

        public IntegrationResult Disconnect(DateTimeOffset now)
        {
            DisconnectedAt.Add(now);
            return DisconnectResult;
        }
    }
}
