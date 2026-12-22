using System.Globalization;
using SkiaSharp;

namespace RetimeTool.Core.Export;

/// <summary>A small picture with transparency, already in the output's colours, to lay over a canvas.</summary>
public sealed class OverlayImage
{
    private readonly byte[][] _planes = new byte[3][];
    private readonly byte[][] _keep = new byte[2][];

    /// <summary>Takes premultiplied RGBA of an even size.</summary>
    internal unsafe OverlayImage(SKBitmap bitmap)
    {
        Width = bitmap.Width;
        Height = bitmap.Height;
        int half = Width / 2 * (Height / 2);
        _planes[0] = new byte[Width * Height];
        _planes[1] = new byte[half];
        _planes[2] = new byte[half];
        _keep[0] = new byte[Width * Height];
        _keep[1] = new byte[half];

        byte* pixels = (byte*)bitmap.GetPixels();
        int stride = bitmap.RowBytes;
        for (int y = 0; y < Height; y++)
        {
            byte* row = pixels + y * stride;
            for (int x = 0; x < Width; x++, row += 4)
            {
                int a = row[3];
                _keep[0][y * Width + x] = (byte)(255 - a);
                _planes[0][y * Width + x] = Clamp(a * 16f / 255 + 0.1826f * row[0] + 0.6142f * row[1] + 0.0620f * row[2]);
            }
        }

        for (int y = 0; y < Height / 2; y++)
        {
            for (int x = 0; x < Width / 2; x++)
            {
                byte* p = pixels + 2 * y * stride + 8 * x;
                float r = (p[0] + p[4] + p[stride] + p[stride + 4]) / 4f;
                float g = (p[1] + p[5] + p[stride + 1] + p[stride + 5]) / 4f;
                float b = (p[2] + p[6] + p[stride + 2] + p[stride + 6]) / 4f;
                float a = (p[3] + p[7] + p[stride + 3] + p[stride + 7]) / 4f;
                int at = y * (Width / 2) + x;
                _keep[1][at] = Clamp(255 - a);
                _planes[1][at] = Clamp(a * 128 / 255 - 0.1006f * r - 0.3386f * g + 0.4392f * b);
                _planes[2][at] = Clamp(a * 128 / 255 + 0.4392f * r - 0.3989f * g - 0.0403f * b);
            }
        }
    }

    public int Width { get; }

    public int Height { get; }

    private static byte Clamp(float value) => (byte)Math.Clamp((int)(value + 0.5f), 0, 255);

    /// <summary>Lays it over the canvas, cut off at <paramref name="clip"/>. The place is made even.</summary>
    public unsafe void Draw(Canvas canvas, int x, int y, Box clip)
    {
        x &= ~1;
        y &= ~1;
        int left = Math.Max(0, clip.X - x), right = Math.Min(Width, clip.Right - x);
        int top = Math.Max(0, clip.Y - y), bottom = Math.Min(Height, clip.Bottom - y);
        if (right <= left || bottom <= top) return;

        for (int plane = 0; plane < 3; plane++)
        {
            int shift = plane == 0 ? 0 : 1;
            int width = Width >> shift;
            byte[] add = _planes[plane], keep = _keep[shift];
            int stride = canvas.StrideOf(plane);
            for (int row = top >> shift; row < bottom >> shift; row++)
            {
                byte* to = canvas.Plane(plane) + ((y >> shift) + row) * stride + (x >> shift);
                int at = row * width;
                for (int column = left >> shift; column < right >> shift; column++)
                {
                    int under = to[column] * keep[at + column];
                    to[column] = (byte)Math.Min(255, add[at + column] + (under + 128 + (under >> 8) >> 8));
                }
            }
        }
    }
}

/// <summary>
/// Draws the words of the grid. The text goes straight to the glyphs, so there is nothing in a name
/// that needs escaping, and letters the main font does not have come from whichever installed font does.
/// </summary>
public sealed class TextPainter : IDisposable
{
    private readonly SKTypeface _face =
        SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;

    private readonly SKTypeface _bold =
        SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;

    private readonly Dictionary<int, SKTypeface> _others = [];

    public static readonly SKColor White = new(0xFF, 0xFF, 0xFF);

    /// <summary>LiveSplit's own colour for time gained.</summary>
    public static readonly SKColor Winner = new(0x00, 0xCC, 0x36);

    /// <summary>LiveSplit's own colour for time lost.</summary>
    public static readonly SKColor Behind = new(0xCC, 0x12, 0x00);

    public static readonly SKColor Quiet = new(0xC8, 0xCC, 0xD4);
    private static readonly SKColor Backdrop = new(0, 0, 0, 165);

    private sealed record Run(string Text, SKTypeface Face, float Width);

    /// <summary>
    /// A line on a dark rounded plate. <paramref name="mark"/> puts a bar of the lane's colour in
    /// front. Digits all take the same room, so a running timer stands still.
    /// </summary>
    public OverlayImage Plate(string text, float size, SKColor colour, float maxWidth, SKColor? mark = null)
    {
        float pad = size * 0.32f;
        float bar = mark is null ? 0 : size * 0.38f;
        text = Fit(text, size, maxWidth - 2 * pad - bar);
        float width = Measure(text, size);

        return Paint(width + 2 * pad + bar, size * 1.42f, canvas =>
        {
            using var paint = new SKPaint { IsAntialias = true, Color = Backdrop };
            canvas.DrawRoundRect(0, 0, width + 2 * pad + bar, size * 1.42f, size * 0.22f, size * 0.22f, paint);
            if (mark is { } stripe)
            {
                paint.Color = stripe;
                canvas.DrawRoundRect(pad * 0.75f, size * 0.32f, size * 0.17f, size * 0.78f, size * 0.08f, size * 0.08f, paint);
            }

            Write(canvas, text, pad + bar, size * 1.06f, size, colour);
        });
    }

    /// <summary>A finished lane's cell: name, time and gap in the middle, each made smaller if it has to be.</summary>
    public OverlayImage Finish(int width, int height, float size, string? label, SKColor mark, string time, SKColor timeColour, string? gap)
    {
        return Paint(width, height, canvas =>
        {
            float room = width * 0.92f;
            float big = size * 2.1f;
            big = Math.Min(big, big * room / Math.Max(1, Measure(time, big)));
            float labelSize = size * 1.05f, gapSize = size * 1.45f;

            float total = big * 1.2f + (label is null ? 0 : labelSize * 1.5f) + (gap is null ? 0 : gapSize * 1.3f);
            float y = (height - total) / 2;
            if (label is not null)
            {
                float smaller = labelSize;
                while (smaller > labelSize * 0.6f && Measure(label, smaller) > room) smaller -= 1;
                string name = Fit(label, smaller, room);
                float nameWidth = Measure(name, smaller);
                Write(canvas, name, (width - nameWidth) / 2, y + labelSize * 1.05f, smaller, Quiet);
                using var paint = new SKPaint { IsAntialias = true, Color = mark };
                canvas.DrawRoundRect((width - nameWidth) / 2, y + labelSize * 1.36f, nameWidth, Math.Max(2, size * 0.09f), 2, 2, paint);
                y += labelSize * 1.5f;
            }

            Write(canvas, time, (width - Measure(time, big)) / 2, y + big * 0.98f, big, timeColour);
            y += big * 1.2f;

            // A dark red on black: large and bold, or it is lost in a small export.
            if (gap is not null) Write(canvas, gap, (width - Measure(gap, gapSize, _bold)) / 2, y + gapSize * 0.98f, gapSize, Behind, _bold);
        });
    }

    private static OverlayImage Paint(float width, float height, Action<SKCanvas> draw)
    {
        int w = Math.Max(2, ((int)Math.Ceiling(width) + 1) & ~1), h = Math.Max(2, ((int)Math.Ceiling(height) + 1) & ~1);
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            draw(canvas);
            canvas.Flush();
        }

        return new OverlayImage(bitmap);
    }

    /// <summary>The text cut to a width with an ellipsis, never through the middle of a character.</summary>
    private string Fit(string text, float size, float width)
    {
        if (Measure(text, size) <= width) return text;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        for (int keep = starts.Length - 1; keep > 0; keep--)
        {
            string cut = text[..starts[keep]].TrimEnd() + "…";
            if (Measure(cut, size) <= width) return cut;
        }

        return "…";
    }

    private float Measure(string text, float size, SKTypeface? main = null) => Runs(text, size, main ?? _face).Sum(r => r.Width);

    private void Write(SKCanvas canvas, string text, float x, float y, float size, SKColor colour, SKTypeface? main = null)
    {
        using var paint = Pen(size);
        paint.Color = colour;
        foreach (var run in Runs(text, size, main ?? _face))
        {
            paint.Typeface = run.Face;

            // A digit stands in the middle of its room; everything else fills its own exactly.
            canvas.DrawText(run.Text, x + (run.Width - paint.MeasureText(run.Text)) / 2, y, paint);
            x += run.Width;
        }
    }

    private static SKPaint Pen(float size) => new() { IsAntialias = true, SubpixelText = true, TextSize = size };

    /// <summary>The text in stretches of one font each, with every digit a stretch of its own.</summary>
    private List<Run> Runs(string text, float size, SKTypeface main)
    {
        var runs = new List<Run>();
        using var paint = Pen(size);
        paint.Typeface = main;
        float digit = 0;
        for (char c = '0'; c <= '9'; c++) digit = Math.Max(digit, paint.MeasureText(c.ToString()));

        var pending = new System.Text.StringBuilder();
        SKTypeface face = main;

        void Close()
        {
            if (pending.Length == 0) return;
            paint.Typeface = face;
            string done = pending.ToString();
            runs.Add(new Run(done, face, paint.MeasureText(done)));
            pending.Clear();
        }

        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            if (element.Length == 1 && char.IsAsciiDigit(element[0]))
            {
                Close();
                runs.Add(new Run(element, main, digit));
                continue;
            }

            // Tabs and line breaks have no glyph; a lone half of a pair has no meaning.
            if (element.Length == 1 && (char.IsControl(element[0]) || char.IsSurrogate(element[0]))) element = " ";
            int character = char.ConvertToUtf32(element, 0);
            var wanted = character < 0x7F || main.ContainsGlyph(character) ? main : FaceFor(character);
            if (!ReferenceEquals(wanted, face)) Close();
            face = wanted;
            pending.Append(element);
        }

        Close();
        return runs;
    }

    private SKTypeface FaceFor(int character)
    {
        if (_others.TryGetValue(character, out var known)) return known;

        var found = SKFontManager.Default.MatchCharacter(_face.FamilyName, SKFontStyleWeight.SemiBold,
            SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, character);

        // The same family found again is the same face, or every letter would be a run of its own.
        found = found is null ? _face : _others.Values.FirstOrDefault(f => f.FamilyName == found.FamilyName) ?? found;
        return _others[character] = found;
    }

    public void Dispose()
    {
        foreach (var face in _others.Values.Distinct()) face.Dispose();
        _face.Dispose();
        _bold.Dispose();
    }
}
