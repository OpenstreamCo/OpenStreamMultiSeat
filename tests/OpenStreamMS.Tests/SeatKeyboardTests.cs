using OpenStreamMS.Services.Seats;
using Xunit;

namespace OpenStreamMS.Tests;

/// <summary>Teclado de un puesto en WinUSB: repetición de teclas e indicadores, que ya no pone el driver.</summary>
public class SeatKeyboardTests
{
    private const byte A = 0x04, Backspace = 0x2A, CapsLock = 0x39, LeftShift = 0x02 /* bit del modificador */;

    private static (HidTranslator Hid, List<SeatInputEvent> Events) Keyboard()
    {
        var events = new List<SeatInputEvent>();
        return (new HidTranslator(HidReportLayout.Boot(1)!, events.Add), events);
    }

    private static byte[] Report(byte modifiers, params byte[] keys)
    {
        var r = new byte[8];
        r[0] = modifiers;
        keys.CopyTo(r, 2);
        return r;
    }

    private static SeatInputEvent Key(ushort code, bool up = false, ushort prefix = 0, byte repeats = 1) =>
        new() { Kind = SeatInputEvent.Keyboard, Code = code, Flags = (ushort)((up ? 1 : 0) | prefix), Repeats = up ? (byte)0 : repeats };

    [Fact]
    public void OnlyKeysThatShouldRepeatAreMarked()
    {
        var (hid, events) = Keyboard();
        hid.OnReport(Report(0, Backspace));
        hid.OnReport(Report(0));
        hid.OnReport(Report(LeftShift));
        hid.OnReport(Report(LeftShift, CapsLock));

        Assert.Equal([(0x0E, 1), (0x0E, 0), (0x2A, 0), (0x3A, 0)], events.Select(e => ((int)e.Code, (int)e.Repeats)));
    }

    [Fact]
    public void HeldKeyRepeatsAfterTheDelayAndStopsWhenReleased()
    {
        var r = new KeyRepeat();
        r.OnKey(Key(0x0E), 1000, 500, 33);
        Assert.False(r.TryRepeat(1499, out _));
        Assert.True(r.TryRepeat(1500, out var ev));
        Assert.Equal(0x0E, ev.Code);
        Assert.False(r.TryRepeat(1532, out _));
        Assert.True(r.TryRepeat(1533, out _));

        r.OnKey(Key(0x0E, up: true), 1540, 500, 33);
        Assert.False(r.TryRepeat(5000, out _));
        Assert.Equal(250, r.WaitMs(5000, 250));
    }

    [Fact]
    public void ModifierDoesNotStopTheHeldKeyAndTheLastKeyWins()
    {
        var r = new KeyRepeat();
        r.OnKey(Key(0x1E), 0, 500, 33);
        r.OnKey(Key(0x2A, repeats: 0), 100, 500, 33);
        Assert.True(r.TryRepeat(500, out var ev));
        Assert.Equal(0x1E, ev.Code);

        r.OnKey(Key(0x30), 510, 500, 33);
        r.OnKey(Key(0x1E, up: true), 520, 500, 33);   // soltar la primera no corta la segunda
        Assert.False(r.TryRepeat(1009, out _));
        Assert.True(r.TryRepeat(1010, out ev));
        Assert.Equal(0x30, ev.Code);
    }

    [Fact]
    public void SameCodeWithAnotherPrefixIsAnotherKey()
    {
        var r = new KeyRepeat();
        r.OnKey(Key(0x4B, prefix: 2), 0, 500, 33);        // flecha izquierda
        r.OnKey(Key(0x4B, up: true), 10, 500, 33);        // 4 del teclado numérico
        Assert.True(r.TryRepeat(500, out _));
    }

    [Fact]
    public void AStallDoesNotReleaseABurst()
    {
        var r = new KeyRepeat();
        r.OnKey(Key(0x0E), 0, 500, 33);
        Assert.True(r.TryRepeat(3000, out _));
        Assert.False(r.TryRepeat(3001, out _));
        Assert.Equal(32, r.WaitMs(3001, 250));
    }

    [Theory]
    [InlineData(0, 250)]
    [InlineData(1, 500)]
    [InlineData(3, 1000)]
    public void DelayFollowsWindowsSetting(int setting, int ms) => Assert.Equal(ms, KeyRepeat.DelayMs(setting));

    [Theory]
    [InlineData(0, 400)]
    [InlineData(31, 33)]
    public void SpeedFollowsWindowsSetting(int setting, int ms) => Assert.Equal(ms, KeyRepeat.IntervalMs(setting));

    [Fact]
    public void BootKeyboardTakesOneByteOfIndicators()
    {
        var layout = HidReportLayout.Boot(1)!;
        Assert.Equal([0b011], layout.LedReport(0b011, out byte id)!);
        Assert.Equal(0, id);
        Assert.Null(HidReportLayout.Boot(2)!.LedReport(1, out _));
    }

    [Fact]
    public void IndicatorsFollowTheKeyboardsOwnDescriptor()
    {
        // Informe 5; tres bits de relleno y luego Mayús, Num y Despl en ese orden.
        var layout = HidReportLayout.Parse(Convert.FromHexString(
            "05010906A101" + "8505" + "0508" + "75019503" + "9101" + "090209010903" + "9503" + "9102" + "75029501" + "9101" + "C0"));
        Assert.Equal([5, 0b0000_1000], layout.LedReport(0b010, out byte id)!);
        Assert.Equal(5, id);
        Assert.Equal([5, 0b0011_1000], layout.LedReport(0b111, out _)!);
        Assert.Equal([5, 0], layout.LedReport(0, out _)!);
    }

    [Fact]
    public void OutputReportDoesNotMoveTheInputFields()
    {
        // Descriptor de teclado típico, con los indicadores entre los modificadores y las teclas.
        var layout = HidReportLayout.Parse(Convert.FromHexString(
            "05010906A101050719E029E71500250175019508810295017508810195057501050819012905910295017503910195067508150025650507190029658100C0"));
        var events = new List<SeatInputEvent>();
        new HidTranslator(layout, events.Add).OnReport(Report(0, A));
        Assert.Equal(0x1E, Assert.Single(events).Code);
        Assert.Equal([0b100], layout.LedReport(0b100, out _)!);
    }
}
