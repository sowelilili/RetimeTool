namespace RetimeGrid.Core.Model;

/// <summary>
/// The part of a picture that is shown: its edges as fractions of the picture's width and height,
/// so that it means the same for a small preview and a large export. Any shape is allowed; the cell
/// shows all of it, as large as it goes and never stretched.
/// </summary>
public sealed record CropBox(double Left, double Top, double Right, double Bottom)
{
    public static readonly CropBox Whole = new(0, 0, 1, 1);

    public bool IsWhole => this == Whole;

    /// <summary>
    /// The crops of version 1 projects: a point of the picture and how many times it was magnified.
    /// That is a box of 1 / zoom of the picture both ways around the point, held inside it.
    /// </summary>
    public static CropBox FromZoom(double zoom, double centerX, double centerY)
    {
        if (!double.IsFinite(zoom + centerX + centerY) || zoom <= 1.0001) return Whole;
        double size = 1 / Math.Min(zoom, 16);
        double left = Math.Clamp(centerX - size / 2, 0, 1 - size), top = Math.Clamp(centerY - size / 2, 0, 1 - size);
        return new CropBox(left, top, left + size, top + size);
    }

    /// <summary>What a file says, held inside the picture; the whole picture when it makes no sense.</summary>
    public static CropBox Sane(CropBox? box)
    {
        if (box is null || !double.IsFinite(box.Left + box.Top + box.Right + box.Bottom)) return Whole;
        var held = new CropBox(Math.Clamp(box.Left, 0, 1), Math.Clamp(box.Top, 0, 1), Math.Clamp(box.Right, 0, 1), Math.Clamp(box.Bottom, 0, 1));
        return held.Right - held.Left < 1e-4 || held.Bottom - held.Top < 1e-4 ? Whole : held;
    }

    /// <summary>The size of the box in the pixels of a picture.</summary>
    public (int Width, int Height) SizeIn(int width, int height) =>
        ((int)Math.Round((Right - Left) * width), (int)Math.Round((Bottom - Top) * height));
}

/// <summary>
/// The gestures of the crop view as arithmetic. Everything is in pixels of the source, and every
/// edge that comes out is on one. A ratio is width / height in those pixels, or null for any shape.
/// </summary>
public sealed class CropEdit(int width, int height)
{
    /// <summary>The smallest box, each way.</summary>
    public const int Minimum = 16;

    private double MinWidth => Math.Min(Minimum, width);

    private double MinHeight => Math.Min(Minimum, height);

    /// <summary>
    /// Drags a handle to a point. <paramref name="x"/> is -1 for the left edge, 1 for the right and 0
    /// for neither, <paramref name="y"/> the same for top and bottom: a corner has both, a side one.
    /// </summary>
    /// <param name="start">The box as the drag began; the edges that are not dragged are its.</param>
    /// <param name="snap">How near to the picture's border an edge is taken to be on it.</param>
    public CropBox Resize(CropBox start, int x, int y, double toX, double toY, double? ratio, double snap = 0)
    {
        var (left, top, right, bottom) = Pixels(start);
        toX = Border(toX, width, snap);
        toY = Border(toY, height, snap);
        if (ratio is not { } shape)
        {
            // Where the box is already smaller than the minimum, the picture's border still wins.
            if (x < 0) left = Math.Max(0, Math.Min(toX, right - MinWidth));
            if (x > 0) right = Math.Min(width, Math.Max(toX, left + MinWidth));
            if (y < 0) top = Math.Max(0, Math.Min(toY, bottom - MinHeight));
            if (y > 0) bottom = Math.Min(height, Math.Max(toY, top + MinHeight));
            return Fractions(left, top, right, bottom);
        }

        // The size the pointer asks for, by whichever way it asks for more, inside what there is
        // room for on the far side of the edge or corner that stays.
        double wanted = Math.Max(x == 0 ? 0 : x < 0 ? right - toX : toX - left, (y == 0 ? 0 : y < 0 ? bottom - toY : toY - top) * shape);
        double roomX = x == 0 ? width : x < 0 ? right : width - left;
        double roomY = y == 0 ? height : y < 0 ? bottom : height - top;
        var (w, h) = Shaped(wanted, shape, roomX, roomY);

        // A side takes the other two with it, evenly, as far as the picture lets it.
        double newLeft = x < 0 ? right - w : x > 0 ? left : Math.Clamp((left + right - w) / 2, 0, width - w);
        double newTop = y < 0 ? bottom - h : y > 0 ? top : Math.Clamp((top + bottom - h) / 2, 0, height - h);
        return Placed(newLeft, newTop, w, h);
    }

    /// <summary>Moves the box, which keeps its size and stays in the picture.</summary>
    public CropBox Move(CropBox start, double byX, double byY, double snap = 0)
    {
        var (left, top, right, bottom) = Pixels(start);
        double w = right - left, h = bottom - top;
        return Placed(Slide(left + byX, w, width), Slide(top + byY, h, height), w, h);

        double Slide(double at, double size, double all)
        {
            if (at < snap) return 0;
            return at + size > all - snap ? all - size : at;
        }
    }

    /// <summary>Makes the box larger or smaller with the point under the cursor staying where it is in it.</summary>
    public CropBox Zoom(CropBox start, double factor, double aroundX, double aroundY, double? ratio)
    {
        var (left, top, right, bottom) = Pixels(start);
        double w = right - left, h = bottom - top;
        double fractionX = Math.Clamp((aroundX - left) / w, 0, 1), fractionY = Math.Clamp((aroundY - top) / h, 0, 1);

        // Both ways by the same amount down to the smallest size, so that shrinking keeps the shape.
        factor = Math.Max(factor, Math.Min(1, Math.Max(MinWidth / w, MinHeight / h)));
        var (newW, newH) = ratio is { } shape
            ? Shaped(w * factor, shape, width, height)
            : (Math.Clamp(Math.Round(w * factor), MinWidth, width), Math.Clamp(Math.Round(h * factor), MinHeight, height));
        return Placed(Math.Clamp(left + fractionX * (w - newW), 0, width - newW), Math.Clamp(top + fractionY * (h - newH), 0, height - newH), newW, newH);
    }

    /// <summary>The box in another shape: about as large and in the same place.</summary>
    public CropBox Reshape(CropBox start, double ratio)
    {
        var (left, top, right, bottom) = Pixels(start);
        var (w, h) = Shaped(Math.Sqrt((right - left) * (bottom - top) * ratio), ratio, width, height);
        return Placed(Math.Clamp((left + right - w) / 2, 0, width - w), Math.Clamp((top + bottom - h) / 2, 0, height - h), w, h);
    }

    public (double Left, double Top, double Right, double Bottom) Pixels(CropBox box) =>
        (Math.Round(box.Left * width), Math.Round(box.Top * height), Math.Round(box.Right * width), Math.Round(box.Bottom * height));

    /// <summary>A size of a shape, not below the minimum and not above the room there is, which wins.</summary>
    private (double Width, double Height) Shaped(double wanted, double ratio, double roomX, double roomY)
    {
        double w = Math.Min(Math.Max(wanted, Math.Max(MinWidth, MinHeight * ratio)), Math.Min(roomX, roomY * ratio));
        return (Math.Clamp(Math.Round(w), 1, roomX), Math.Clamp(Math.Round(w / ratio), 1, roomY));
    }

    private static double Border(double at, double end, double snap) => at < snap ? 0 : at > end - snap ? end : Math.Round(at);

    private CropBox Placed(double left, double top, double w, double h)
    {
        left = Math.Round(left);
        top = Math.Round(top);
        return Fractions(left, top, left + w, top + h);
    }

    private CropBox Fractions(double left, double top, double right, double bottom) =>
        new(left / width, top / height, right / width, bottom / height);
}
