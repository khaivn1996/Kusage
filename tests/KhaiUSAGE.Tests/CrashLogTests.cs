using System.Runtime.CompilerServices;
using KhaiUSAGE.App.Shell;

namespace KhaiUSAGE.Tests;

/// <summary>CrashLog only ever writes under the temp directory given to it here.</summary>
public sealed class CrashLogTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 3, 5, 7, TimeSpan.Zero);
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string LogPath => Path.Combine(_dir.Path, CrashLog.FileName);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Exception Thrown(string message)
    {
        try
        {
            throw new InvalidOperationException(message);
        }
        catch (InvalidOperationException e)
        {
            return e;
        }
    }

    [Fact]
    public void Write_AppendsEntry_TimestampVersionTypeMessageStack()
    {
        CrashLog.Write(_dir.Path, Thrown("first boom"), "DispatcherUnhandledException", At);
        CrashLog.Write(_dir.Path, Thrown("second boom"), "Startup", At.AddSeconds(1));

        var text = File.ReadAllText(LogPath);
        Assert.Contains("2026-12-09T03:05:07", text);
        Assert.Contains("2026-12-09T03:05:08", text);
        Assert.Contains("KhaiUSAGE " + CrashLog.AppVersion, text);
        Assert.False(string.IsNullOrWhiteSpace(CrashLog.AppVersion));
        Assert.Contains("DispatcherUnhandledException", text);
        Assert.Contains("System.InvalidOperationException: first boom", text);
        Assert.Contains("System.InvalidOperationException: second boom", text);
        Assert.Contains(nameof(Thrown), text); // stack trace
        Assert.True(text.IndexOf("first boom", StringComparison.Ordinal) < text.IndexOf("second boom", StringComparison.Ordinal));
    }

    [Fact]
    public void Write_CreatesMissingDirectory()
    {
        var nested = Path.Combine(_dir.Path, "a", "b");

        CrashLog.Write(nested, Thrown("x"), "Test", At);

        Assert.True(File.Exists(Path.Combine(nested, CrashLog.FileName)));
    }

    [Fact]
    public void Write_OverLimit_StartsNewFile_KeepsOnePrevious()
    {
        File.WriteAllText(LogPath + ".1", "oldest");
        var big = new string('x', (int)CrashLog.MaxBytes);
        File.WriteAllText(LogPath, big);

        CrashLog.Write(_dir.Path, Thrown("after rotation"), "Test", At);

        Assert.Equal(big, File.ReadAllText(LogPath + ".1"));
        var current = File.ReadAllText(LogPath);
        Assert.Contains("after rotation", current);
        Assert.DoesNotContain("xxxx", current);
        Assert.True(new FileInfo(LogPath).Length <= CrashLog.MaxBytes);
        Assert.Equal(2, Directory.GetFiles(_dir.Path).Length);
    }

    [Fact]
    public void Write_EntryThatWouldCrossLimit_Rotates()
    {
        var almost = new string('y', (int)CrashLog.MaxBytes - 10);
        File.WriteAllText(LogPath, almost);

        CrashLog.Write(_dir.Path, Thrown("crossing"), "Test", At);

        Assert.Equal(almost, File.ReadAllText(LogPath + ".1"));
        Assert.True(new FileInfo(LogPath).Length <= CrashLog.MaxBytes);
    }

    [Fact]
    public void Write_HugeMessage_FileStaysWithinLimit()
    {
        CrashLog.Write(_dir.Path, Thrown(new string('m', 1_000_000)), "Test", At);

        Assert.True(new FileInfo(LogPath).Length <= CrashLog.MaxBytes);
        Assert.Contains("InvalidOperationException", File.ReadAllText(LogPath));
    }

    [Fact]
    public void Write_NeverThrows_WhenDirectoryUnusable()
    {
        var blocker = Path.Combine(_dir.Path, "file-not-dir");
        File.WriteAllText(blocker, "x");

        CrashLog.Write(blocker, Thrown("x"), "Test", At);                       // directory path is a file
        CrashLog.Write(Path.Combine(blocker, "sub"), Thrown("x"), "Test", At);  // parent is a file
        CrashLog.Write("C:\\bad\0dir", Thrown("x"), "Test", At);                // invalid path
        CrashLog.Write("", Thrown("x"), "Test", At);

        Assert.Equal("x", File.ReadAllText(blocker));
    }

    [Fact]
    public void Write_NeverThrows_WhenLogFileLocked()
    {
        CrashLog.Write(_dir.Path, Thrown("before"), "Test", At);
        using (new FileStream(LogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            CrashLog.Write(_dir.Path, Thrown("while locked"), "Test", At);
        }

        Assert.DoesNotContain("while locked", File.ReadAllText(LogPath));
    }
}
