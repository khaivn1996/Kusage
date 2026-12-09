using System.Diagnostics;
using KhaiUSAGE.Collector;
using static KhaiUSAGE.Tests.TestPayloads;

namespace KhaiUSAGE.Tests;

/// <summary>Runs the real Collector executable the way Claude Code does: JSON on stdin, one line on stdout.</summary>
public class ProcessEndToEndTests
{
    private static (int ExitCode, string StdOut) RunCollector(string stdin, params string[] args)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "KhaiUSAGE.Collector.dll");
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        psi.ArgumentList.Add(dll);
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi)!;
        p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        var stdout = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(30_000), "collector did not exit");
        return (p.ExitCode, stdout.TrimEnd());
    }

    [Fact]
    public void ValidPayload_ExitsZero_PrintsLine_PersistsOnlyQuota()
    {
        using var dir = new TempDir();

        var (exit, stdout) = RunCollector(Full(fiveHourUsed: 13, sevenDayUsed: 7), "--data-dir", dir.Path);

        Assert.Equal(0, exit);
        Assert.Equal("5h 13% | 7d 7%", stdout);
        var text = File.ReadAllText(Path.Combine(dir.Path, SnapshotStore.FileName));
        Assert.DoesNotContain("SECRET", text);
        Assert.Equal(13, new SnapshotStore(dir.Path).TryRead()!.FiveHour!.UsedPercentage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    public void BadInput_ExitsZero(string stdin)
    {
        using var dir = new TempDir();

        var (exit, stdout) = RunCollector(stdin, "--data-dir", dir.Path);

        Assert.Equal(0, exit);
        Assert.Equal("KhaiUSAGE: no quota data", stdout);
    }

    [Fact]
    public void UnknownArguments_ExitZero_WithoutWriting()
    {
        using var dir = new TempDir();

        var (exit, stdout) = RunCollector(Full(), "--data-dir");

        Assert.Equal(0, exit);
        Assert.Equal("KhaiUSAGE: error", stdout);
    }
}
