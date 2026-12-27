using System.Runtime.InteropServices;
using OpenStreamMS.Services.Seats;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xunit;

namespace OpenStreamMS.Tests;

/// <summary>Cursores que invierten la pantalla: antes esa parte salía transparente y el cursor desaparecía.</summary>
public class CursorShapeTests
{
    private static uint[] Pixels(byte[]? b) => MemoryMarshal.Cast<byte, uint>(b).ToArray();

    // AND 0011, XOR 0101: negro, blanco, transparente, invertir.
    private static readonly byte[] MonoFour = [0b0011_0000, 0, 0b0101_0000, 0];

    [Fact]
    public void MonochromeHasFourCases()
    {
        var s = CursorShape.Convert(CursorShape.Monochrome, 4, 2, 2, MonoFour)!;
        Assert.Equal((4, 1), (s.Width, s.Height));
        Assert.Equal([0xFF000000, 0xFFFFFFFF, 0u, 0u], Pixels(s.Pixels));
        Assert.Equal([0u, 0u, 0u, 0xFFFFFFFF], Pixels(s.Invert));
    }

    [Fact]
    public void MaskedColorSeparatesOpaqueFromInverted()
    {
        uint[] data = [0x00102030, 0xFF000000, 0xFFFFFFFF];
        var s = CursorShape.Convert(CursorShape.MaskedColor, 3, 1, 12, MemoryMarshal.AsBytes<uint>(data))!;
        Assert.Equal([0xFF102030, 0u, 0u], Pixels(s.Pixels));
        Assert.Equal([0u, 0u, 0xFFFFFFFF], Pixels(s.Invert));
    }

    [Fact]
    public void PlainColorKeepsItsAlphaAndNeedsNoInversion()
    {
        uint[] data = [0x80102030, 0xDEADBEEF];   // el segundo es relleno de la fila
        var s = CursorShape.Convert(CursorShape.Color, 1, 1, 8, MemoryMarshal.AsBytes<uint>(data))!;
        Assert.Equal([0x80102030], Pixels(s.Pixels));
        Assert.Null(s.Invert);
    }

    [Fact]
    public void UnknownOrShortShapesAreRejected()
    {
        Assert.Null(CursorShape.Convert(3, 1, 1, 4, new byte[4]));
        Assert.Null(CursorShape.Convert(CursorShape.Color, 4, 4, 16, new byte[8]));
        Assert.Null(CursorShape.Convert(CursorShape.Monochrome, 32, 2, 1, new byte[8]));
    }

    [Fact]
    public void InvertedPixelsShowOnAnyBackground()
    {
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0],
                                out ID3D11Device? dev, out ID3D11DeviceContext? ctx).CheckError();
        using var _ = dev;
        using var __ = ctx;
        var desc = new Texture2DDescription
        {
            Width = 4, Height = 1, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget,
        };
        using var target = dev!.CreateTexture2D(desc);
        desc.Usage = ResourceUsage.Staging;
        desc.BindFlags = BindFlags.None;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var copy = dev.CreateTexture2D(desc);
        using var cursor = new CursorRenderer(dev, ctx!, 4, 1);
        cursor.UpdateShape(CursorShape.Monochrome, 4, 2, 2, 0, 0, MonoFour);

        foreach (var (background, inverted) in new[] { (0xFFFFFFFFu, 0xFF000000u), (0xFF000000u, 0xFFFFFFFFu), (0xFFFF0000u, 0xFF00FFFFu) })
        {
            uint[] row = [background, background, background, background];
            ctx!.UpdateSubresource(row.AsSpan(), target, 0, 16);
            cursor.DrawCursor(target, 0, 0, visible: true);
            ctx.CopyResource(copy, target);
            var map = ctx.Map(copy, 0, MapMode.Read);
            var got = new int[4];
            Marshal.Copy(map.DataPointer, got, 0, 4);
            ctx.Unmap(copy, 0);
            // Solo el color: el alfa de la pantalla no se usa.
            Assert.Equal(new[] { 0xFF000000, 0xFFFFFFFF, background, inverted }.Select(p => p & 0xFFFFFF), got.Select(p => (uint)p & 0xFFFFFF));
        }
    }
}
