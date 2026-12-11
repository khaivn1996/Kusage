using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.Tests;

/// <summary>Tests that saturate the process-wide ThreadPool on purpose run alone, so they cannot starve other tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ThreadPoolSaturationCollection
{
    public const string Name = "ThreadPool saturation";
}

/// <summary>Keeps every ThreadPool worker blocked, with a backlog of further blockers queued, until disposed.</summary>
internal sealed class SaturatedThreadPool : IDisposable
{
    private const int Backlog = 40;
    private readonly ManualResetEventSlim _release = new(); // not disposed: queued blockers still wait on it

    public SaturatedThreadPool()
    {
        ThreadPool.GetMinThreads(out var workers, out _);
        var running = 0;
        for (var i = 0; i < workers + Backlog; i++)
        {
            ThreadPool.UnsafeQueueUserWorkItem(_ =>
            {
                Interlocked.Increment(ref running);
                _release.Wait();
            }, null);
        }

        // The calling test may itself occupy a worker; the pool adds threads slowly once it is saturated.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref running) < workers - 1 && sw.Elapsed < TimeSpan.FromSeconds(10))
            Thread.Sleep(10);
    }

    /// <summary>True when a newly queued work item does not get to run within <paramref name="wait"/>.</summary>
    public static bool IsSaturated(TimeSpan wait)
    {
        var ran = new ManualResetEventSlim(); // not disposed: the probe may run after we return
        ThreadPool.UnsafeQueueUserWorkItem(_ => ran.Set(), null);
        return !ran.Wait(wait);
    }

    public void Dispose() => _release.Set();
}

[Collection(ThreadPoolSaturationCollection.Name)]
public class ThreadPoolSaturationTests
{
    // CI regression: on a 4-core runner the pool was busy and the pipe reads (ReadToEndAsync on synchronous
    // pipes = blocking pool work) had not run when the 2 s drain bound expired, so a successful command
    // came back with empty stdout.
    [Fact]
    public void ProcessRunner_CapturesOutput_WhileThreadPoolIsSaturated()
    {
        using var t = new TempDir();
        var shim = Path.Combine(t.Path, "fake claude.cmd");
        File.WriteAllText(shim, "@echo shim %~1" + Environment.NewLine + "@echo oops 1>&2" + Environment.NewLine);

        CommandResult r;
        using (new SaturatedThreadPool())
        {
            Assert.True(SaturatedThreadPool.IsSaturated(TimeSpan.FromMilliseconds(300)), "precondition: the ThreadPool is saturated");
            r = new ProcessCommandRunner().Run(shim, ["arg1"], TimeSpan.FromSeconds(10));
        }

        Assert.Equal(0, r.ExitCode);
        Assert.False(r.TimedOut);
        Assert.Contains("shim arg1", r.StdOut);
        Assert.Contains("oops", r.StdErr);
    }
}
