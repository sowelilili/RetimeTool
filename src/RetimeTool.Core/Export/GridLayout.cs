using RetimeTool.Core.Model;

namespace RetimeTool.Core.Export;

public readonly record struct Box(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;
}

/// <summary>The output frame and its cells. Every edge is an even number, because colour is stored for 2x2 pixels at a time.</summary>
public sealed record GridLayout(int Width, int Height, IReadOnlyList<Box> Cells)
{
    public static GridLayout For(int lanes, GridArrangement arrangement, int height, bool trim)
    {
        lanes = Math.Clamp(lanes, 1, Lane.Count);
        var (columns, rows) = arrangement switch
        {
            GridArrangement.SideBySide => (lanes, 1),
            GridArrangement.Stacked => (1, lanes),
            GridArrangement.Grid => lanes == 1 ? (1, 1) : (2, 2),
            _ => lanes switch { 1 => (1, 1), 2 => (2, 1), _ => (2, 2) },
        };

        int width = Even(height * 16.0 / 9);
        height = Even(height);
        if (trim)
        {
            // The largest frame inside the 16:9 one whose cells are themselves 16:9.
            double cell = Math.Min((double)width / columns, (double)height / rows * 16 / 9);
            width = Even(cell * columns);
            height = Even(cell * 9 / 16 * rows);
        }

        var cells = new List<Box>();
        for (int i = 0; i < lanes; i++)
        {
            int column = i % columns, row = i / columns;
            int left = Even((double)width * column / columns), right = Even((double)width * (column + 1) / columns);
            int top = Even((double)height * row / rows), bottom = Even((double)height * (row + 1) / rows);
            cells.Add(new Box(left, top, right - left, bottom - top));
        }

        return new GridLayout(width, height, cells);
    }

    internal static int Even(double value) => 2 * (int)Math.Round(value / 2);
}

/// <summary>
/// Which part of a picture lands on which part of its cell. The crop view, the comparison preview
/// and the export all take it from here, so they cannot disagree.
/// </summary>
public readonly record struct PicturePlacement(double SourceX, double SourceY, double SourceWidth, double SourceHeight, double X, double Y, double Width, double Height)
{
    /// <param name="sourceWidth">The width the picture is meant to be seen at, which is not its pixel count when pixels are not square.</param>
    public static PicturePlacement For(double sourceWidth, double sourceHeight, double cellWidth, double cellHeight, CropBox crop)
    {
        double partX = crop.Right - crop.Left, partY = crop.Bottom - crop.Top;
        double scale = Math.Min(cellWidth / (sourceWidth * partX), cellHeight / (sourceHeight * partY));
        double width = sourceWidth * partX * scale, height = sourceHeight * partY * scale;
        return new PicturePlacement(crop.Left, crop.Top, partX, partY, (cellWidth - width) / 2, (cellHeight - height) / 2, width, height);
    }
}
