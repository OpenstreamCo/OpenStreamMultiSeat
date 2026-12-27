using System.Runtime.InteropServices;
using NAudio.Wave;
using OpenStreamMS.Services.Seats;
using Xunit;

namespace OpenStreamMS.Tests;

/// <summary>Reserva del audio de un puesto y volumen de su sesión.</summary>
public class SeatAudioTests
{
    private const int Rate = 48000, Ms10 = Rate / 100;
    private long _now = 1000;

    private SeatJitterBuffer Buffer() => new(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2), () => _now);

    private static byte[] Sound(int frames, float value = 0.5f)
    {
        var s = new float[frames * 2];
        Array.Fill(s, value);
        return MemoryMarshal.AsBytes<float>(s).ToArray();
    }

    private static float[] Read(SeatJitterBuffer b, int frames = Ms10)
    {
        var bytes = new byte[frames * 8];
        Assert.Equal(bytes.Length, b.Read(bytes, 0, bytes.Length));
        return MemoryMarshal.Cast<byte, float>(bytes).ToArray();
    }

    private void Step(SeatJitterBuffer b, int frames = Ms10) { _now += 10; b.Add(Sound(frames)); Read(b); }

    [Fact]
    public void StartsOnlyWithItsReserve()
    {
        var b = Buffer();
        b.Add(Sound(2 * Ms10));                       // 20 ms: falta para 10 de lectura + 12 de reserva
        Assert.All(Read(b), s => Assert.Equal(0f, s));
        b.Add(Sound(Ms10));
        Assert.Contains(Read(b), s => s == 0.5f);
    }

    [Fact]
    public void ARealGapGrowsTheReserveUpToItsLimit()
    {
        var b = Buffer();
        for (int gap = 0; gap < 20; gap++)
        {
            for (int i = 0; i < 8; i++) b.Add(Sound(Ms10));
            for (int i = 0; i < 9; i++) Read(b);      // se vacía
            _now += 15;                               // y el siguiente paquete llega enseguida
        }
        b.Add(Sound(Ms10));
        Assert.Equal(SeatJitterBuffer.MaxReserveMs, b.ReserveMs);
        Assert.True(b.Underruns > 0);
    }

    [Fact]
    public void SilenceInTheSessionIsNotAGap()
    {
        var b = Buffer();
        for (int i = 0; i < 8; i++) b.Add(Sound(Ms10));
        for (int i = 0; i < 9; i++) Read(b);
        _now += 500;
        b.Add(Sound(Ms10));
        Assert.Equal(0, b.Underruns);
        Assert.Equal(SeatJitterBuffer.FirstReserveMs, b.ReserveMs);
    }

    [Fact]
    public void ExtraDelayIsWornDownWithoutCuts()
    {
        var b = Buffer();
        for (int i = 0; i < 6; i++) b.Add(Sound(Ms10));    // 60 ms: bastante más que la reserva
        Read(b);
        // Tras la entrada suave, el sonido sale entero mientras el retraso baja.
        for (int i = 0; i < 100 * 200; i++) Step(b);
        int left = 0;
        while (Read(b).All(s => s == 0.5f)) left++;
        Assert.Equal(0, b.Drops);
        Assert.Equal(0, b.Underruns);
        Assert.InRange(left, 1, 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ClockDriftCausesNeitherCutsNorJumps(int extraFrames)
    {
        var b = Buffer();
        for (int i = 0; i < 4; i++) b.Add(Sound(Ms10));
        // La sesión va un 0,1 % más rápida o más lenta que la tarjeta, diez minutos.
        for (int i = 0; i < 60_000; i++) Step(b, Ms10 + (i % 2 == 0 ? extraFrames : 0));
        Assert.Equal(0, b.Drops);
        Assert.Equal(0, b.Underruns);
    }

    [Fact]
    public void AHugeBacklogIsDroppedInOneJump()
    {
        var b = Buffer();
        for (int i = 0; i < 30; i++) b.Add(Sound(Ms10));
        Read(b);
        Assert.Equal(1, b.Drops);
    }

    [Fact]
    public void ResampleKeepsTheEdgesAndTheChannels()
    {
        float[] source = [0, 10, 1, 11, 2, 12, 3, 13, 4, 14];   // 5 fotogramas
        var target = new float[8];                              // en 4
        SeatJitterBuffer.Resample(source, target, 2);
        Assert.Equal((0f, 10f), (target[0], target[1]));
        Assert.Equal((4f, 14f), (target[6], target[7]));
        Assert.Equal(target[2] + 10, target[3], 4);
    }

    [Theory]
    [InlineData(false, 0f, 1f)]
    [InlineData(false, -20f, 0.1f)]
    [InlineData(true, 0f, 0f)]
    public void GainComesFromDecibels(bool mute, float db, float gain) => Assert.Equal(gain, SessionVolume.Gain(mute, db), 4);

    [Fact]
    public void VolumeChangesAlongTheBlock()
    {
        float[] s = [1, 1, 1, 1, 1, 1, 1, 1];
        SessionVolume.Ramp(s, 2, 1f, 0f);
        Assert.Equal([0.75f, 0.75f, 0.5f, 0.5f, 0.25f, 0.25f, 0f, 0f], s);
    }
}
