using KhaiUSAGE.App.Shell;

namespace KhaiUSAGE.Tests;

public class AppShellTests
{
    [Fact]
    public void Options_DataDir()
    {
        Assert.Equal(@"C:\tmp\kd", AppOptions.Parse(["--data-dir", @"C:\tmp\kd"]).DataDirectory);
    }

    [Fact]
    public void Options_UnknownArgsIgnored()
    {
        var o = AppOptions.Parse(["--foo", "bar", "--data-dir", @"C:\d", "--baz"]);
        Assert.Equal(@"C:\d", o.DataDirectory);
    }

    [Theory]
    [InlineData]
    [InlineData("--data-dir")]
    [InlineData("--data-dir", "")]
    [InlineData("--data-dir", "--other")]
    public void Options_MissingValue_Ignored(params string[] args)
    {
        Assert.Null(AppOptions.Parse(args).DataDirectory);
    }

    [Fact]
    public void Options_ClaudeSettings()
    {
        var o = AppOptions.Parse(["--claude-settings", @"C:\temp\claude\settings.json", "--data-dir", @"C:\d"]);
        Assert.Equal(@"C:\temp\claude\settings.json", o.ClaudeSettingsPath);
        Assert.Equal(@"C:\d", o.DataDirectory);
    }

    [Theory]
    [InlineData]
    [InlineData("--claude-settings")]
    [InlineData("--claude-settings", " ")]
    [InlineData("--claude-settings", "--data-dir", @"C:\d")]
    public void Options_ClaudeSettings_MissingValue_Ignored(params string[] args)
    {
        Assert.Null(AppOptions.Parse(args).ClaudeSettingsPath);
    }

    [Theory]
    [InlineData(@"C:\src\Kusage\src\KhaiUSAGE.App\bin\Release\net10.0-windows\", true)]
    [InlineData(@"C:\src\Kusage\src\KhaiUSAGE.App\bin\debug\net10.0-windows\", true)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\KhaiUSAGE\", false)]
    public void IsBuildPath(string path, bool expected)
    {
        Assert.Equal(expected, AppPaths.IsBuildPath(path));
    }

    [Fact]
    public void Suffix_EmptyForDefault_StableAndCaseInsensitiveForOverride()
    {
        Assert.Equal("", SingleInstance.SuffixFor(null));
        var a = SingleInstance.SuffixFor(@"C:\Temp\KhaiData");
        Assert.Matches("^\\.[0-9A-F]{16}$", a);
        Assert.Equal(a, SingleInstance.SuffixFor(@"c:\temp\khaidata\"));
        Assert.NotEqual(a, SingleInstance.SuffixFor(@"C:\Temp\Other"));
    }

    [Fact]
    public void SecondInstance_SignalsFirstAndIsRefused()
    {
        var suffix = ".Test" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryAcquire(suffix);
        Assert.NotNull(first);

        using var signalled = new ManualResetEventSlim();
        first.ListenForShowRequests(signalled.Set);

        Assert.Null(SingleInstance.TryAcquire(suffix));
        Assert.True(signalled.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Parse_SetupFlags()
    {
        var o = AppOptions.Parse(["--install", "--result", @"C:\x y\r.json"]);
        Assert.True(o.Install);
        Assert.False(o.Uninstall);
        Assert.False(o.Exit);
        Assert.Equal(@"C:\x y\r.json", o.ResultPath);

        var u = AppOptions.Parse(["--data-dir", @"C:\d", "--uninstall", "--exit"]);
        Assert.True(u.Uninstall);
        Assert.True(u.Exit);
        Assert.False(u.Install);
        Assert.Null(u.ResultPath);
        Assert.Equal(@"C:\d", u.DataDirectory);
    }

    [Theory]
    [InlineData("--install", "--result")]
    [InlineData("--install", "--result", "")]
    [InlineData("--result", "--install")]
    public void Parse_ResultMissingValue_Ignored(params string[] args)
    {
        var o = AppOptions.Parse(args);
        Assert.Null(o.ResultPath);
        Assert.True(o.Install);
    }

    [Fact]
    public void RequestExit_NoInstance_ReturnsTrue()
    {
        var suffix = ".Test" + Guid.NewGuid().ToString("N");
        Assert.True(SingleInstance.RequestExit(suffix, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void RequestExit_SignalsListener_AndReturnsTrueAfterRelease()
    {
        var suffix = ".Test" + Guid.NewGuid().ToString("N");
        var first = SingleInstance.TryAcquire(suffix);
        Assert.NotNull(first);
        try
        {
            using var signalled = new ManualResetEventSlim();
            first.ListenForExitRequests(signalled.Set);

            var request = ExitRequest.Start(suffix, TimeSpan.FromSeconds(10));
            Assert.True(signalled.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(request.IsCompleted);

            // Synchronous on purpose: the mutex must be released by the thread that acquired it.
            first.Dispose();
            Assert.True(request.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(request.Result);
        }
        finally
        {
            first.Dispose();
        }
    }

    [Fact]
    public void RequestExit_InstanceKeepsRunning_ReturnsFalseAfterTimeout()
    {
        var suffix = ".Test" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryAcquire(suffix);
        Assert.NotNull(first);

        var request = ExitRequest.Start(suffix, TimeSpan.FromMilliseconds(200));
        Assert.True(request.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(request.Result);
    }

    [Fact]
    public void ShowAndExitRequests_AreSeparate()
    {
        var suffix = ".Test" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryAcquire(suffix);
        Assert.NotNull(first);
        using var shown = new ManualResetEventSlim();
        using var exited = new ManualResetEventSlim();
        first.ListenForShowRequests(shown.Set);
        first.ListenForExitRequests(exited.Set);

        Assert.True(ExitRequest.Start(suffix, TimeSpan.FromMilliseconds(100)).Wait(TimeSpan.FromSeconds(5)));
        Assert.True(exited.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(shown.IsSet);
    }

    /// <summary>RequestExit on its own thread: it must not run on the thread that owns the mutex (re-entrant).</summary>
    private sealed class ExitRequest
    {
        private readonly Thread _thread;
        private bool _result;

        private ExitRequest(string suffix, TimeSpan timeout) =>
            _thread = new Thread(() => _result = SingleInstance.RequestExit(suffix, timeout)) { IsBackground = true };

        public static ExitRequest Start(string suffix, TimeSpan timeout)
        {
            var request = new ExitRequest(suffix, timeout);
            request._thread.Start();
            return request;
        }

        public bool IsCompleted => !_thread.IsAlive;
        public bool Wait(TimeSpan timeout) => _thread.Join(timeout);
        public bool Result => _result;
    }

    [Theory]
    [InlineData("1.0.0+0123456789abcdef", "1.0.0")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData(null, "unknown")]
    [InlineData("1.2.3-beta.1+abc", "1.2.3-beta.1")]
    public void AppInfo_PlainVersion(string? input, string expected)
    {
        Assert.Equal(expected, AppInfo.PlainVersion(input));
    }

    [Theory]
    [InlineData("1.0.0+0123456789abcdef", "1.0.0 (0123456)")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData(null, "unknown")]
    [InlineData("1.0.0+abc", "1.0.0 (abc)")]
    public void AppInfo_FormatVersion(string? input, string expected)
    {
        Assert.Equal(expected, AppInfo.FormatVersion(input));
    }
}
