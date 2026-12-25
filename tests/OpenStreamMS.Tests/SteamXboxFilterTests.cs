using OpenStreamMS.Core.Helpers;
using OpenStreamMS.Services.Gamepad;
using Xunit;

namespace OpenStreamMS.Tests;

/// <summary>Filtro steamxbox de Steam, que publica los mandos a todas las sesiones (issue #162).</summary>
public class SteamXboxFilterTests
{
    [Fact]
    public void Detects_the_filter_below_HidHide()
    {
        Assert.True(SteamXboxFilter.StackHasFilter([@"\Driver\HidHide", @"\Driver\xusb22", @"\Driver\SteamXbox", @"\Driver\ViGEmBus"]));
    }

    [Fact]
    public void Ignores_stacks_without_it()
    {
        Assert.False(SteamXboxFilter.StackHasFilter([]));
        Assert.False(SteamXboxFilter.StackHasFilter([@"\Driver\HidHide", @"\Driver\notsteamxbox", @"\Driver\ViGEmBus"]));
    }

    [Fact]
    public void Steam_log_tells_the_path_without_serial_or_address()
    {
        string[] log =
        [
            "[2026-12-20 11:11:56] Added HIDAPI device 'Xbox Series X Controller' VID 0x045e, PID 0x0b13, bluetooth 1, version 1289, serial AABBCCDDEEFF, interface 0, usage 0x0000, path = nvagipman:aabbccddeeff:0:0:0, driver = SDL_JOYSTICK_HIDAPI_XBOX_ONE (ENABLED)",
            "[2026-12-20 11:12:00] otra línea cualquiera",
            @"[2026-12-20 11:12:01] Removing HIDAPI device 'PS4 Controller' VID 0x054c, PID 0x05c4, bluetooth 0, version 256, serial NONE, interface -1, path = \\?\hid#vid_054c&pid_05c4#1, driver = SDL_JOYSTICK_HIDAPI_PS4 (ENABLED)",
        ];

        var found = DiagnosticsBundle.SteamControllers(log).ToList();

        Assert.Equal(2, found.Count);
        Assert.Contains("por nvagipman", found[0]);
        Assert.DoesNotContain("nvagipman", found[1]);
        Assert.DoesNotContain(found, l => l.Contains("aabbccddeeff", StringComparison.OrdinalIgnoreCase));
    }
}
