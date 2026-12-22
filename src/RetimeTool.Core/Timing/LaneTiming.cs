using RetimeTool.Core.Media;
using RetimeTool.Core.Model;

namespace RetimeTool.Core.Timing;

/// <summary>One kept range with its file open: frames <see cref="In"/> up to but not including <see cref="Out"/>.</summary>
public sealed record TimedSegment(SourceInfo Source, int In, int Out, Rational Start, Rational Length)
{
    public Rational End => Start + Length;

    public int Frames => Out - In;
}

/// <summary>A lane's segments laid end to end in exact time. This is the only place a lane's time is worked out.</summary>
public sealed class LaneTiming
{
    private LaneTiming(IReadOnlyList<TimedSegment> segments)
    {
        Segments = segments;
        Duration = segments.Count == 0 ? Rational.Zero : segments[^1].End;
        Frames = segments.Sum(s => (long)s.Frames);
    }

    public IReadOnlyList<TimedSegment> Segments { get; }

    /// <summary>The retime.</summary>
    public Rational Duration { get; }

    public long Frames { get; }

    /// <summary>Null when a file of the lane is not open, because it is missing or still being read.</summary>
    public static LaneTiming? Of(Lane lane, Func<string, SourceInfo?> open)
    {
        var ranges = new List<(SourceInfo, int, int)>();
        foreach (var part in lane.Parts)
        {
            if (open(part.Path) is not { } source) return null;
            ranges.AddRange(part.Segments.Select(s => (source, source.FrameOf(s.In), source.FrameOf(s.Out))));
        }

        return Of(ranges);
    }

    /// <summary>Frame ranges, the second number not included, one after another. Empty ones are left out.</summary>
    public static LaneTiming Of(IEnumerable<(SourceInfo Source, int In, int Out)> ranges)
    {
        var segments = new List<TimedSegment>();
        var at = Rational.Zero;
        foreach (var (source, first, last) in ranges)
        {
            if (last <= first) continue;
            var length = source.TimeOf(last) - source.TimeOf(first);
            segments.Add(new TimedSegment(source, first, last, at, length));
            at += length;
        }

        return new LaneTiming(segments);
    }
}

/// <summary>
/// Which source frame each output frame shows, for one lane at one output rate.
/// <para>
/// Output frame k is the instant k / rate, and shows the source frame that is on screen at that
/// instant. Everything is worked out from k with integers, so frame one million is as exact as
/// frame one, and nothing is ever added up frame by frame.
/// </para>
/// </summary>
public sealed class LaneSchedule
{
    private readonly LaneTiming _timing;
    private readonly Rational _rate;

    public LaneSchedule(LaneTiming timing, Rational rate)
    {
        _timing = timing;
        _rate = rate;

        // The lane is over on the first output frame that is not before its end instant.
        var last = timing.Segments.Count == 0 ? Rational.Zero : timing.Segments[^1].End - Slack(timing.Segments[^1].Source);
        EndFrame = Math.Max(timing.Segments.Count == 0 ? 0 : 1, (last * rate).Ceiling());
    }

    public LaneTiming Timing => _timing;

    /// <summary>The first output frame at which the lane has finished: its cell is black from here on.</summary>
    public long EndFrame { get; }

    /// <summary>The instant of an output frame, which is also what the running timer reads.</summary>
    public Rational TimeAt(long outputFrame) => outputFrame / _rate;

    /// <summary>The segment and the frame of its source on screen at an output frame before <see cref="EndFrame"/>.</summary>
    public (TimedSegment Segment, int Frame) At(long outputFrame)
    {
        var time = TimeAt(outputFrame);
        var segments = _timing.Segments;
        int index = 0;
        while (index + 1 < segments.Count && time >= segments[index].End - Slack(segments[index].Source)) index++;

        var segment = segments[index];
        var elapsed = Rational.Max(Rational.Zero, time - segment.Start);
        return (segment, Math.Min(segment.Source.FrameAfter(segment.In, elapsed), segment.Out - 1));
    }

    /// <summary>
    /// The rounding a variable-rate file's timestamps are allowed, never more than a quarter of an
    /// output frame. It only decides which picture is due, not what the time reads.
    /// </summary>
    private Rational Slack(SourceInfo source) =>
        source.IsVariable ? Rational.Min(source.Tolerance, 1 / (_rate * 4)) : Rational.Zero;
}
