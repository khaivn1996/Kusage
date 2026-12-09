using KhaiUSAGE.Collector;
using static KhaiUSAGE.Tests.TestPayloads;

namespace KhaiUSAGE.Tests;

public class CollectorRunnerTests
{
    [Fact]
    public void ValidPayload_WritesSnapshot_AndPrintsUsage()
    {
        using var dir = new TempDir();

        var line = CollectorRunner.Run(Bytes(Full(fiveHourUsed: 13, sevenDayUsed: 7)), dir.Path, Now);

        Assert.Equal("5h 13% | 7d 7%", line);
        var snapshot = new SnapshotStore(dir.Path).TryRead();
        Assert.Equal(13, snapshot!.FiveHour!.UsedPercentage);
        Assert.Equal(7, snapshot.SevenDay!.UsedPercentage);
    }

    [Fact]
    public void SensitiveFields_NeverPersisted()
    {
        using var dir = new TempDir();

        CollectorRunner.Run(Bytes(Full()), dir.Path, Now);

        foreach (var file in Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("SECRET", text);
            Assert.DoesNotContain("cwd", text);
            Assert.DoesNotContain("session", text);
            Assert.DoesNotContain("transcript", text);
            Assert.DoesNotContain("workspace", text);
            Assert.DoesNotContain("cost", text);
        }
    }

    [Fact]
    public void FirstInvocationWithoutQuota_DoesNotOverwriteSnapshot()
    {
        using var dir = new TempDir();
        CollectorRunner.Run(Bytes(Full(fiveHourUsed: 13)), dir.Path, Now);
        var before = File.ReadAllText(new SnapshotStore(dir.Path).FilePath);

        var line = CollectorRunner.Run(Bytes(WithoutRateLimits), dir.Path, Now.AddMinutes(1));

        Assert.Equal(before, File.ReadAllText(new SnapshotStore(dir.Path).FilePath));
        Assert.Equal("5h 13% | 7d 7%", line);
    }

    [Fact]
    public void NoQuotaAndNoSnapshot_PrintsNoData_WritesNothing()
    {
        using var dir = new TempDir();

        var line = CollectorRunner.Run(Bytes(WithoutRateLimits), dir.Path, Now);

        Assert.Equal("KhaiUSAGE: no quota data", line);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void InvalidJson_KeepsSnapshot()
    {
        using var dir = new TempDir();
        CollectorRunner.Run(Bytes(Full(fiveHourUsed: 13)), dir.Path, Now);
        var before = File.ReadAllText(new SnapshotStore(dir.Path).FilePath);

        CollectorRunner.Run(Bytes("{ broken"), dir.Path, Now.AddMinutes(1));

        Assert.Equal(before, File.ReadAllText(new SnapshotStore(dir.Path).FilePath));
    }

    [Fact]
    public void OnlyOneWindowKnown_PrintsUnknownForOther()
    {
        using var dir = new TempDir();
        var json = WithRateLimits("{\"seven_day\":" + Window("7.25", SevenDayResetEpoch.ToString()) + "}");

        Assert.Equal("5h ? | 7d 7%", CollectorRunner.Run(Bytes(json), dir.Path, Now));
    }

    [Fact]
    public void OversizedInput_IsRejected_WithoutThrowing()
    {
        using var dir = new TempDir();
        var huge = new byte[CollectorRunner.MaxInputBytes + 1];

        Assert.Equal("KhaiUSAGE: no quota data", CollectorRunner.Run(huge, dir.Path, Now));
    }

    [Fact]
    public void UnwritableDataDirectory_DoesNotThrow()
    {
        using var dir = new TempDir();
        var blocker = Path.Combine(dir.Path, "file-not-dir");
        File.WriteAllText(blocker, "x");

        var line = CollectorRunner.Run(Bytes(Full()), blocker, Now);

        Assert.Equal("KhaiUSAGE: error", line);
    }

    [Fact]
    public async Task ConcurrentCollectors_LeaveValidSnapshot_WithHighestUsageOfSameWindow()
    {
        using var dir = new TempDir();
        var values = Enumerable.Range(1, 40).ToArray();

        await Task.WhenAll(values.Select(v => Task.Run(() =>
            CollectorRunner.Run(Bytes(Full(fiveHourUsed: v, sevenDayUsed: v)), dir.Path, Now.AddMilliseconds(v)))));

        var snapshot = new SnapshotStore(dir.Path).TryRead();
        Assert.NotNull(snapshot);
        Assert.Equal(40, snapshot.FiveHour!.UsedPercentage);
        Assert.Equal(40, snapshot.SevenDay!.UsedPercentage);
        Assert.Equal([SnapshotStore.FileName], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }
}
