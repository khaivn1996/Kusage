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
}
