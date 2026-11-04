using PCustom.Core.Shell;
using Xunit;

namespace PCustom.Tests;

public class OsdTests
{
    [Fact]
    public void Lock_keys_have_spanish_names_and_other_keys_none()
    {
        Assert.Equal("Bloq Mayús", LockKeys.Name(LockKeys.CapsLock));
        Assert.Equal("Bloq Num", LockKeys.Name(LockKeys.NumLock));
        Assert.Equal("Bloq Despl", LockKeys.Name(LockKeys.ScrollLock));
        Assert.Null(LockKeys.Name(0x41));
    }

    [Fact]
    public void An_app_is_named_by_its_session_then_its_description_then_its_file()
    {
        var exe = @"C:\Apps\chrome.exe";
        Assert.Equal("Mi juego", AppVolumes.Identify(false, "Mi juego", exe, "Google Chrome").Name);
        Assert.Equal("Google Chrome", AppVolumes.Identify(false, @"@%SystemRoot%\x.dll,-1", exe, "Google Chrome").Name);
        Assert.Equal("chrome", AppVolumes.Identify(false, "", exe, null).Name);
        Assert.Equal(exe, AppVolumes.Identify(false, "", exe, null).Key);
        var system = AppVolumes.Identify(true, @"@%SystemRoot%\audiosrv.dll", null, null);
        Assert.Equal((AppVolumes.SystemKey, AppVolumes.SystemName), (system.Key, system.Name));
    }

    [Fact]
    public void Percent_and_wheel_steps_stay_within_bounds()
    {
        Assert.Equal(43, AppVolumes.Percent(0.426f));
        Assert.Equal(100, AppVolumes.Percent(1.2f));
        Assert.Equal(0.45f, AppVolumes.Step(0.43f, 120), 3);
        Assert.Equal(0.41f, AppVolumes.Step(0.43f, -120), 3);
        Assert.Equal(1f, AppVolumes.Step(0.99f, 120), 3);
        Assert.Equal(0f, AppVolumes.Step(0.01f, -120), 3);
    }
}
