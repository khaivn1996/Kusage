using System.Runtime.CompilerServices;

namespace KhaiUSAGE.Tests;

/// <summary>
/// xunit 2 runs test bodies on ThreadPool workers, and many tests block while they wait (processes, files,
/// mutexes, STA threads). The pool starts with one worker per CPU and adds more only about twice a second, so on a
/// 4-core CI runner a few blocking tests left the timers, FileSystemWatcher callbacks and Task.Run work that other
/// tests wait for queued for seconds (a dev machine with 20 cores never noticed). Give the test host enough
/// workers up front; it does not change any product code path.
/// </summary>
internal static class TestHostThreadPool
{
    private const int MinWorkers = 64;

    [ModuleInitializer]
    internal static void RaiseMinimumWorkers()
    {
        ThreadPool.GetMinThreads(out var workers, out var io);
        if (workers < MinWorkers) ThreadPool.SetMinThreads(MinWorkers, io);
    }
}
