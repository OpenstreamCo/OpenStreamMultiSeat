using System.Runtime.InteropServices;

namespace OpenStreamMS.Services.Seats;

/// <summary>
/// Forma de cursor de Desktop Duplication en una o dos capas BGRA: la normal, que se mezcla con su
/// alfa, y la de inversión, que hace XOR con lo que haya debajo (la barra de texto clásica, la cruz
/// de precisión). El hueco se vio al repasar second-seat (https://github.com/cziberpv/second-seat).
/// </summary>
internal sealed record CursorShape(int Width, int Height, byte[] Pixels, byte[]? Invert)
{
    public const uint Monochrome = 1, Color = 2, MaskedColor = 4;

    /// <summary>Convierte la forma; null si el tipo no se conoce o faltan datos.</summary>
    public static CursorShape? Convert(uint type, int width, int height, int pitch, ReadOnlySpan<byte> data)
    {
        if (width <= 0 || height <= 0 || pitch <= 0 || (long)height * pitch > data.Length) return null;
        return type switch
        {
            Monochrome => FromMonochrome(width, height / 2, pitch, data),
            Color or MaskedColor when pitch >= width * 4 => FromColor(width, height, pitch, data, masked: type == MaskedColor),
            _ => null,
        };
    }

    /// <summary>Dos máscaras de 1 bit, una debajo de otra: AND (conservar la pantalla) y XOR (invertirla).</summary>
    private static CursorShape? FromMonochrome(int width, int height, int pitch, ReadOnlySpan<byte> data)
    {
        if (height == 0 || pitch * 8 < width) return null;
        var pixels = new uint[width * height];
        uint[]? invert = null;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int at = y * pitch + x / 8, bit = 0x80 >> (x % 8);
                bool keep = (data[at] & bit) != 0, flip = (data[at + height * pitch] & bit) != 0;
                if (!keep) pixels[y * width + x] = flip ? 0xFFFFFFFF : 0xFF000000;
                else if (flip) (invert ??= new uint[width * height])[y * width + x] = 0xFFFFFFFF;
            }
        return new(width, height, Bytes(pixels), invert is null ? null : Bytes(invert));
    }

    /// <summary>
    /// 32 bits por píxel. Con máscara, el byte alto no es alfa: 0 = poner el color tal cual,
    /// 0xFF = XOR del color con la pantalla (y XOR con negro es dejarla como está).
    /// </summary>
    private static CursorShape FromColor(int width, int height, int pitch, ReadOnlySpan<byte> data, bool masked)
    {
        var pixels = new uint[width * height];
        uint[]? invert = null;
        for (int y = 0; y < height; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(data.Slice(y * pitch, width * 4));
            for (int x = 0; x < width; x++)
            {
                uint p = row[x];
                if (!masked) pixels[y * width + x] = p;
                else if (p >> 24 == 0) pixels[y * width + x] = p | 0xFF000000;
                else if ((p & 0xFFFFFF) != 0) (invert ??= new uint[width * height])[y * width + x] = p;
            }
        }
        return new(width, height, Bytes(pixels), invert is null ? null : Bytes(invert));
    }

    private static byte[] Bytes(uint[] pixels) => MemoryMarshal.AsBytes<uint>(pixels).ToArray();
}
