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
}
