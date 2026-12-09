using KhaiUSAGE.App.Services;
using Microsoft.Win32;
using Xunit;

namespace KhaiUSAGE.Tests;

public sealed class AutoStartTests : IDisposable
{
    private const string Parent = @"Software\KhaiUSAGE.Tests";
    private readonly string _key = Parent + @"\Run-" + Guid.NewGuid().ToString("N");

    private AutoStart Create() => new(_key, "KhaiUSAGE");

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(Parent);
        if (parent is not null && parent.SubKeyCount == 0 && parent.ValueCount == 0)
        {
            parent.Close();
            Registry.CurrentUser.DeleteSubKey(Parent, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Enable_RegistersQuotedPath()
    {
        var a = Create();
        a.Enable(@"C:\a b\KhaiUSAGE.exe");

        Assert.Equal(@"""C:\a b\KhaiUSAGE.exe""", a.RegisteredCommand());
        Assert.True(a.IsEnabledFor(@"C:\a b\KhaiUSAGE.exe"));
        Assert.True(a.IsEnabledFor(@"c:\A B\khaiusage.exe"));
        Assert.False(a.IsEnabledFor(@"C:\other\KhaiUSAGE.exe"));
    }

    [Fact]
    public void Disable_RemovesValue()
    {
        var a = Create();
        a.Enable(@"C:\x\KhaiUSAGE.exe");
        a.Disable();

        Assert.Null(a.RegisteredCommand());
        Assert.False(a.IsEnabledFor(@"C:\x\KhaiUSAGE.exe"));
    }

    [Fact]
    public void Disable_WhenAbsent_DoesNotThrow()
    {
        var a = Create();
        a.Disable();
        a.Enable(@"C:\x\KhaiUSAGE.exe");
        a.Disable();
        a.Disable();
        Assert.Null(a.RegisteredCommand());
    }

    [Fact]
    public void RegisteredCommand_WhenKeyMissing_IsNull() => Assert.Null(Create().RegisteredCommand());
}
