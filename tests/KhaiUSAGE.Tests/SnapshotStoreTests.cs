using System.Text.Json;
using KhaiUSAGE.Collector;
using static KhaiUSAGE.Tests.TestPayloads;

namespace KhaiUSAGE.Tests;

public class SnapshotStoreTests
{
    private static readonly UsageSnapshot Sample = new()
    {
        UpdatedAtUtc = Now,
        FiveHour = new QuotaWindow(38.5, DateTimeOffset.FromUnixTimeSeconds(FiveHourResetEpoch), Now),
        SevenDay = new QuotaWindow(76, DateTimeOffset.FromUnixTimeSeconds(SevenDayResetEpoch), Now),
    };

    [Fact]
    public void Write_ThenRead_RoundTrips()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);

        store.Write(Sample);

        Assert.Equal(Sample, store.TryRead());
    }

    [Fact]
    public void Write_CreatesMissingDirectory()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(Path.Combine(dir.Path, "nested"));

        store.Write(Sample);

        Assert.True(File.Exists(store.FilePath));
    }

    [Fact]
    public void Write_LeavesNoTempFiles()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);

        store.Write(Sample);
        store.Write(Sample with { UpdatedAtUtc = Now.AddMinutes(1) });

        Assert.Equal([SnapshotStore.FileName], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void WrittenJson_ContainsOnlyAllowlistedKeys()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);
        store.Write(Sample);

        using var doc = JsonDocument.Parse(File.ReadAllText(store.FilePath));
        var keys = new List<string>();
        Collect(doc.RootElement, "", keys);

        Assert.Equal(
            new[]
            {
                "schemaVersion", "source", "updatedAtUtc",
                "fiveHour", "fiveHour.usedPercentage", "fiveHour.resetsAtUtc", "fiveHour.receivedAtUtc",
                "sevenDay", "sevenDay.usedPercentage", "sevenDay.resetsAtUtc", "sevenDay.receivedAtUtc",
            }.Order(),
            keys.Order());
    }

    private static void Collect(JsonElement e, string prefix, List<string> keys)
    {
        if (e.ValueKind != JsonValueKind.Object) return;
        foreach (var p in e.EnumerateObject())
        {
            var key = prefix.Length == 0 ? p.Name : prefix + "." + p.Name;
            keys.Add(key);
            Collect(p.Value, key, keys);
        }
    }

    [Fact]
    public void TryRead_MissingFile_ReturnsNull()
    {
        using var dir = new TempDir();

        Assert.Null(new SnapshotStore(dir.Path).TryRead());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ half")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":2,\"source\":\"claude-code-statusline\",\"updatedAtUtc\":\"2026-12-09T00:00:00+00:00\"}")]
    [InlineData("{\"schemaVersion\":1,\"source\":\"claude-code-statusline\",\"updatedAtUtc\":\"2026-12-09T00:00:00+00:00\"," +
                "\"fiveHour\":{\"usedPercentage\":150,\"resetsAtUtc\":\"2026-12-09T04:20:00+00:00\",\"receivedAtUtc\":\"2026-12-09T00:00:00+00:00\"}}")]
    public void TryRead_CorruptOrUnknownFile_ReturnsNull(string content)
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);
        File.WriteAllText(store.FilePath, content);

        Assert.Null(store.TryRead());
    }

    [Fact]
    public void Write_SucceedsWhileReaderHoldsFile()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);
        store.Write(Sample);

        using (var s = store.OpenForRead())
        {
            store.Write(Sample with { UpdatedAtUtc = Now.AddMinutes(1) });
        }

        Assert.Equal(Now.AddMinutes(1), store.TryRead()!.UpdatedAtUtc);
    }

    [Fact]
    public void Delete_RemovesSnapshot()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);
        store.Write(Sample);

        Assert.True(store.Delete(TimeSpan.FromSeconds(2)));

        Assert.Null(store.TryRead());
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void Delete_WhenMissing_ReturnsTrue()
    {
        using var dir = new TempDir();

        Assert.True(new SnapshotStore(dir.Path).Delete(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void Update_MergeReturnsNull_DoesNotWrite()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);
        store.Write(Sample);
        var before = File.ReadAllText(store.FilePath);

        var onDisk = store.Update(_ => null, TimeSpan.FromSeconds(2));

        Assert.Equal(Sample, onDisk);
        Assert.Equal(before, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Update_PassesExistingSnapshotToMerge()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path);
        store.Write(Sample);
        UsageSnapshot? seen = null;

        store.Update(existing => { seen = existing; return null; }, TimeSpan.FromSeconds(2));

        Assert.Equal(Sample, seen);
    }

    [Fact]
    public void Update_ExistingBrieflyUnreadable_RetriesAndMergesWithIt()
    {
        using var dir = new TempDir();
        new SnapshotStore(dir.Path).Write(Sample); // 5h 38.5, 7d 76
        // No read sharing (like an AV scanner) but delete sharing: without the retry a replace would go through.
        var holder = new FileStream(Path.Combine(dir.Path, SnapshotStore.FileName), FileMode.Open, FileAccess.Read,
            FileShare.Write | FileShare.Delete);
        var waits = new List<int>();
        var store = new SnapshotStore(dir.Path, ms =>
        {
            waits.Add(ms);
            holder.Dispose(); // the lock goes away during the retry window
        });
        var incoming = StatusLineParser.Parse(Bytes(Full(fiveHourUsed: 20, sevenDayUsed: 80)), Now.AddMinutes(1));
        UsageSnapshot? seen = null;

        try
        {
            var onDisk = store.Update(existing =>
            {
                seen = existing;
                return SnapshotMerger.Merge(existing, incoming, Now.AddMinutes(1));
            }, TimeSpan.FromSeconds(30));

            Assert.Single(waits);
            Assert.Equal(Sample, seen);
            Assert.Equal(38.5, onDisk!.FiveHour!.UsedPercentage); // lower incoming 20 did not win
            Assert.Equal(80, onDisk.SevenDay!.UsedPercentage);
            Assert.Equal(onDisk, store.TryRead());
        }
        finally
        {
            holder.Dispose();
        }
    }

    [Fact]
    public void Update_ExistingUnreadable_GivesUpAfterRetries_WritesNothing()
    {
        using var dir = new TempDir();
        var store0 = new SnapshotStore(dir.Path);
        store0.Write(Sample);
        var before = File.ReadAllBytes(store0.FilePath);
        var waits = new List<int>();
        var store = new SnapshotStore(dir.Path, waits.Add);
        var mergeCalled = false;

        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Write | FileShare.Delete))
        {
            Assert.ThrowsAny<IOException>(() =>
                store.Update(_ => { mergeCalled = true; return Sample with { UpdatedAtUtc = Now.AddHours(1) }; },
                    TimeSpan.FromSeconds(30)));
        }

        Assert.False(mergeCalled);
        Assert.Equal([50, 100, 200, 400], waits);
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
    }

    [Theory]
    [InlineData("{ half")]
    [InlineData("{\"schemaVersion\":2,\"source\":\"claude-code-statusline\",\"updatedAtUtc\":\"2026-12-09T00:00:00+00:00\"}")]
    public void Update_CorruptOrUnknownFile_MergesFromNothing_AndHealsIt(string content)
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(dir.Path, _ => throw new InvalidOperationException("no retry expected"));
        File.WriteAllText(store.FilePath, content);
        UsageSnapshot? seen = Sample;

        store.Update(existing => { seen = existing; return Sample; }, TimeSpan.FromSeconds(30));

        Assert.Null(seen);
        Assert.Equal(Sample, store.TryRead());
    }

    [Fact]
    public void Update_MissingDirectory_MergesFromNothing()
    {
        using var dir = new TempDir();
        var store = new SnapshotStore(Path.Combine(dir.Path, "not-yet"), _ => throw new InvalidOperationException("no retry expected"));
        UsageSnapshot? seen = Sample;

        store.Update(existing => { seen = existing; return Sample; }, TimeSpan.FromSeconds(30));

        Assert.Null(seen);
        Assert.Equal(Sample, store.TryRead());
    }
}
