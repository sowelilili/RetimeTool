using System.Runtime.InteropServices;

namespace RetimeGrid.Core.Export;

/// <summary>A picture in the form the encoder is fed: 8-bit planar 4:2:0, BT.709, limited range, planes without gaps.</summary>
public sealed unsafe class Canvas : IDisposable
{
    public const byte BlackY = 16;
    public const byte Neutral = 128;

    private byte* _data;

    public Canvas(int width, int height)
    {
        if (width <= 0 || height <= 0 || (width & 1) != 0 || (height & 1) != 0)
        {
            throw new ArgumentException($"A 4:2:0 picture cannot be {width}x{height}");
        }

        Width = width;
        Height = height;
        Bytes = width * height * 3 / 2;
        _data = (byte*)NativeMemory.AlignedAlloc((nuint)Bytes, 64);
    }

    public int Width { get; }

    public int Height { get; }

    public int Bytes { get; }

    public byte* Y => _data;

    public byte* U => _data + Width * Height;

    public byte* V => _data + Width * Height * 5 / 4;

    public ReadOnlySpan<byte> Data => new(_data, Bytes);

    /// <summary>A plane's pointer, stride and size, plane 0 being Y.</summary>
    public byte* Plane(int plane) => plane switch { 0 => Y, 1 => U, _ => V };

    public int StrideOf(int plane) => plane == 0 ? Width : Width / 2;

    public void Clear() => Fill(new Box(0, 0, Width, Height), BlackY, Neutral, Neutral);

    public void Fill(Box box, byte y, byte u, byte v)
    {
        for (int row = box.Y; row < box.Bottom; row++) new Span<byte>(Y + row * Width + box.X, box.Width).Fill(y);
        for (int row = box.Y / 2; row < box.Bottom / 2; row++)
        {
            new Span<byte>(U + row * (Width / 2) + box.X / 2, box.Width / 2).Fill(u);
            new Span<byte>(V + row * (Width / 2) + box.X / 2, box.Width / 2).Fill(v);
        }
    }

    /// <summary>Copies a whole smaller picture to a place in this one; the place is even.</summary>
    public void Put(Canvas from, int x, int y)
    {
        for (int row = 0; row < from.Height; row++)
        {
            Buffer.MemoryCopy(from.Y + row * from.Width, Y + (y + row) * Width + x, from.Width, from.Width);
        }

        int half = from.Width / 2, stride = Width / 2;
        for (int row = 0; row < from.Height / 2; row++)
        {
            Buffer.MemoryCopy(from.U + row * half, U + (y / 2 + row) * stride + x / 2, half, half);
            Buffer.MemoryCopy(from.V + row * half, V + (y / 2 + row) * stride + x / 2, half, half);
        }
    }

    public void Dispose()
    {
        NativeMemory.AlignedFree(_data);
        _data = null;
    }
}
