using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.App.Views;
using Microsoft.Win32;
using Xunit.Abstractions;

namespace KhaiUSAGE.Tests;

/// <summary>
/// Opens and closes the real WPF windows many times and checks that closed windows can be
/// garbage-collected (no static/long-lived object keeps them alive).
/// </summary>
public class WindowLifetimeTests(ITestOutputHelper output)
{
    private const int Cycles = 40;

    [Fact]
    public void UsagePopup_ClosedInstances_AreCollectable()
    {
        var (alive, growthKb) = RunOnSta(() =>
        {
            var data = new PopupData(null, null, DisplayMode.Used);
            return CycleWindows(() => new UsagePopup(() => data, () => { }, () => { }));
        });

        output.WriteLine($"UsagePopup: alive after GC = {alive}/{Cycles}, managed growth = {growthKb} KB");
        Assert.Equal(0, alive);
    }

    [Fact]
    public void TaskbarOverlayWindow_ClosedInstances_AreCollectable()
    {
        var (alive, growthKb) = RunOnSta(() => CycleWindows(() =>
        {
            var window = new TaskbarOverlayWindow();
            window.SetRows(OverlayPresenter.Rows(
                QuotaPresenter.Present(null, DisplayMode.Used, DateTimeOffset.UtcNow, TimeZoneInfo.Utc),
                QuotaPresenter.Present(null, DisplayMode.Used, DateTimeOffset.UtcNow, TimeZoneInfo.Utc)));
            window.SetToolTipText("KhaiUSAGE — 5h N/A · 7d N/A");
            window.SetTaskbarTheme(light: false);
            return window;
        }));

        output.WriteLine($"TaskbarOverlayWindow: alive after GC = {alive}/{Cycles}, managed growth = {growthKb} KB");
        Assert.Equal(0, alive);
    }

    [Fact]
    public void SettingsWindow_ClosedInstances_AreCollectable()
    {
        using var dir = new TempDir();
        var runKey = @"Software\KhaiUSAGE.Tests\Run-" + Guid.NewGuid().ToString("N");
        try
        {
            var settingsPath = Path.Combine(dir.Path, "settings.json");
            File.WriteAllText(settingsPath, "{}\n");
            var (alive, growthKb) = RunOnSta(() => CycleWindows(() => new SettingsWindow(
                new AppSettings(),
                _ => true,
                new AutoStart(runKey),
                new ClaudeIntegration(settingsPath, Path.Combine(dir.Path, "KhaiUSAGE.Collector.exe"), Path.Combine(dir.Path, "backups")),
                new ClaudeModInstaller(new ProcessCommandRunner(), null, Path.Combine(dir.Path, "mod")),
                settingsPath,
                () => throw new InvalidOperationException("not used"),
                SettingsPresenter.Restrictions(dataDirectoryOverridden: true, claudeSettingsOverridden: true))));

            output.WriteLine($"SettingsWindow: alive after GC = {alive}/{Cycles}, managed growth = {growthKb} KB");
            Assert.Equal(0, alive);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(runKey, throwOnMissingSubKey: false);
        }
    }

    private static (int Alive, long GrowthKb) CycleWindows(Func<System.Windows.Window> create)
    {
        var refs = new List<WeakReference>();
        long baseline = 0;
        for (var i = 0; i < Cycles; i++)
        {
            refs.Add(OpenAndClose(create));
            if (i == 4) baseline = FullCollect();
        }

        // A closed window is legitimately reachable from its own in-flight background work (SettingsWindow's mod
        // status read is a Task.Run that captures the window) until that work ends. On a busy ThreadPool (a 4-core
        // CI runner, where xunit's blocking test bodies occupy the workers) that work can still be queued here, so
        // keep collecting for a while. A real leak (static event, timer, ...) keeps the windows alive past the deadline.
        var after = FullCollect();
        var deadline = Stopwatch.StartNew();
        while (refs.Any(r => r.IsAlive) && deadline.Elapsed < InFlightWorkGrace)
        {
            Thread.Sleep(50);
            after = FullCollect();
        }
        return (refs.Count(r => r.IsAlive), (after - baseline) / 1024);
    }

    private static readonly TimeSpan InFlightWorkGrace = TimeSpan.FromSeconds(15);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndClose(Func<System.Windows.Window> create)
    {
        var window = create();
        window.ShowActivated = false;
        window.Show();
        Pump();
        window.Close();
        Pump();
        return new WeakReference(window);
    }

    private static long FullCollect()
    {
        for (var i = 0; i < 3; i++)
        {
            Pump();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static T RunOnSta<T>(Func<T> body)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = body(); }
            catch (Exception e) { error = e; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new InvalidOperationException("STA body failed", error);
        return result;
    }
}
