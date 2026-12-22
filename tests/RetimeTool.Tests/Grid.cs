using System.Collections.Concurrent;
using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.Tests;

/// <summary>Projects made of test clips, and a second, deliberately plain way to work out what they should look like.</summary>
internal static class Grid
{
    /// <summary>Cells of 320x180 for up to four lanes: the test clips come through at their own size.</summary>
    public const int SmallHeight = 360;

    private static readonly ConcurrentDictionary<string, SourceInfo> Sources = new();

    public sealed record Cut(TestMedia.Clip Clip, int In, int Out);

    public static SourceInfo Open(string path) => Sources.GetOrAdd(path, p => MediaProbe.Open(p));

    public static Lane Lane(string label, params Cut[] cuts)
    {
        var parts = new List<Part>();
        foreach (var cut in cuts)
        {
            var source = Open(cut.Clip.Path);
            var segment = new Segment(source.PtsOf(cut.In), source.PtsOf(cut.Out));
            if (parts.Count > 0 && parts[^1].Path == source.Path && parts[^1].Finish <= segment.In)
            {
                parts[^1] = parts[^1] with { Segments = new(parts[^1].Segments.Append(segment)) };
            }
            else
            {
                parts.Add(source.NewPart() with { Segments = [segment] });
            }
        }

        return new Lane { Label = label, Parts = new(parts) };
    }

    public static Project Project(ExportSettings settings, params Lane[] lanes)
    {
        var project = new Project { Export = settings };
        for (int i = 0; i < lanes.Length; i++) project = project.WithLane(i, lanes[i] with { Colour = Core.Model.Lane.DefaultColour(i) });
        return project;
    }

    public static ExportSettings Settings => new() { Height = SmallHeight, Encoder = "libx264", Quality = QualityPreset.High, Audio = AudioChoice.None, TailSeconds = 1 };

    /// <summary>When a frame of a clip begins, the clip's end included, from how the clip was made.</summary>
    private static Rational Time(TestMedia.Clip clip, int frame) =>
        clip.Rate is not null || frame < clip.Frames ? clip.Time(frame) : Open(clip.Path).Duration;

    public static Rational Length(Cut[] cuts) => cuts.Aggregate(Rational.Zero, (sum, c) => sum + Time(c.Clip, c.Out) - Time(c.Clip, c.In));

    /// <summary>
    /// The frame that should be on screen at output frame k, or null when the lane is over: walks
    /// the clip's own frame times from the start, the slow and obvious way.
    /// </summary>
    public static (int Id, int Number)? Expected(Cut[] cuts, long k, Rational rate)
    {
        var now = k / rate;
        foreach (var cut in cuts)
        {
            var slack = cut.Clip.Rate is null ? new Rational(1, 1000) : Rational.Zero;
            var length = Time(cut.Clip, cut.Out) - Time(cut.Clip, cut.In);
            if (now + slack >= length)
            {
                now -= length;
                continue;
            }

            int frame = cut.In;
            while (frame + 1 < cut.Out && Time(cut.Clip, frame + 1) - Time(cut.Clip, cut.In) <= now + slack) frame++;
            return (cut.Clip.Id, frame);
        }

        return null;
    }

    /// <summary>True when the cell shows neither grey nor picture at its edges, where the final time never reaches.</summary>
    public static bool IsBlack(VideoFrame frame, Box cell) =>
        TestMedia.Shade(frame, cell.X + 6, cell.Y + 40) < 28 && TestMedia.Shade(frame, cell.Right - 7, cell.Bottom - 40) < 28;
}
