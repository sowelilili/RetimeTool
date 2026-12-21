using RetimeGrid.Core.Export;

namespace RetimeGrid.Core.Model;

/// <summary>
/// A kept range of one source file, in that file's own timestamps. <see cref="In"/> is the first
/// frame shown. <see cref="Out"/> is the frame that marks the end instant and is not itself part of
/// the time: the length is timestamp(Out) - timestamp(In), the usual retime. When the range runs to
/// the end of the file there is no such frame, and Out is the end of the last frame instead.
/// </summary>
public sealed record Segment(long In, long Out);

/// <summary>
/// One source file in a lane with the ranges kept of it, in order and not touching each other.
/// First, End and the time base are the file's own, remembered so that a project whose file has
/// gone missing can still say what it had.
/// </summary>
public sealed record Part(string Path, long First, long End, long TimeBaseNum, long TimeBaseDen, EquatableList<Segment> Segments)
{
    public long Start => Segments[0].In;

    public long Finish => Segments[^1].Out;
}

/// <summary>
/// Where the picture sits in its cell. The point (<see cref="CenterX"/>, <see cref="CenterY"/>) of
/// the picture, as fractions of its width and height, lies in the middle of the cell, magnified
/// <see cref="Zoom"/> times from the size at which the whole picture just fits. Said this way it
/// means the same in a small preview and a large export.
/// </summary>
public sealed record PictureTransform(double Zoom, double CenterX, double CenterY)
{
    public const double MaxZoom = 16;

    public static readonly PictureTransform Whole = new(1, 0.5, 0.5);

    public bool IsWhole => Zoom <= 1.0001;
}

public sealed record Lane
{
    public const int Count = 4;

    public static readonly Lane Empty = new();

    /// <summary>The runner's name, or whatever tells this video from the others.</summary>
    public string Label { get; init; } = string.Empty;

    public EquatableList<Part> Parts { get; init; } = [];

    public PictureTransform Picture { get; init; } = PictureTransform.Whole;

    /// <summary>0xRRGGBB: the lane's outline and the mark on its label.</summary>
    public int Colour { get; init; }

    /// <summary>0 to 1.</summary>
    public double Volume { get; init; } = 1;

    public bool Muted { get; init; }

    public bool IsEmpty => Parts.Count == 0;

    public static int DefaultColour(int lane) => (lane % 4) switch
    {
        0 => 0x3B7DD8,
        1 => 0xD9822B,
        2 => 0x3A9D5D,
        _ => 0xA54FB5,
    };
}

public sealed record Project
{
    public EquatableList<Lane> Lanes { get; init; } = NewLanes();

    public ExportSettings Export { get; init; } = new();

    public bool IsEmpty => Lanes.All(l => l.IsEmpty);

    public Project WithLane(int index, Lane lane)
    {
        var lanes = Lanes.ToArray();
        lanes[index] = lane;
        return this with { Lanes = new EquatableList<Lane>(lanes) };
    }

    private static EquatableList<Lane> NewLanes() =>
        new(Enumerable.Range(0, Lane.Count).Select(i => Lane.Empty with { Colour = Lane.DefaultColour(i) }));
}
