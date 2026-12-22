using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core.Playback;

/// <summary>Whether a frame is counted, and why not: only what lies between counted parts was cut.</summary>
public enum FrameState { Kept, BeforeStart, Cut, AfterEnd }

/// <summary>
/// What a lane's timeline shows: its files end to end, whole, with what was cut out of them still
/// there to be seen and put back. A place on it is a frame number counted through all the files;
/// the number after the last frame is the end of the video.
/// </summary>
public sealed class LaneTimeline
{
    public sealed record Piece(int Part, SourceInfo Source, int FirstFrame, double Start)
    {
        public int EndFrame => FirstFrame + Source.FrameCount;

        public double Length { get; } = Source.Duration.ToDouble();
    }

    private readonly Lane _lane;

    private LaneTimeline(Lane lane, IReadOnlyList<Piece> pieces)
    {
        _lane = lane;
        Pieces = pieces;
        End = pieces[^1].EndFrame;
        Seconds = pieces[^1].Start + pieces[^1].Length;
    }

    public IReadOnlyList<Piece> Pieces { get; }

    /// <summary>The place after the last frame.</summary>
    public int End { get; }

    public double Seconds { get; }

    /// <summary>Null when the lane is empty or one of its files is not open.</summary>
    public static LaneTimeline? Of(Lane lane, Func<string, SourceInfo?> open)
    {
        var pieces = new List<Piece>();
        for (int i = 0; i < lane.Parts.Count; i++)
        {
            if (open(lane.Parts[i].Path) is not { } source) return null;
            pieces.Add(new Piece(i, source, pieces.Count == 0 ? 0 : pieces[^1].EndFrame, pieces.Count == 0 ? 0 : pieces[^1].Start + pieces[^1].Length));
        }

        return pieces.Count == 0 ? null : new LaneTimeline(lane, pieces);
    }

    public int Clamp(int place) => Math.Clamp(place, 0, End);

    /// <summary>The file at a place and the frame of it; at the end, the last file and its frame count.</summary>
    public (Piece Piece, int Frame) Locate(int place)
    {
        place = Clamp(place);
        var piece = Pieces[^1];
        for (int i = 0; i < Pieces.Count; i++)
        {
            if (place >= Pieces[i].EndFrame) continue;
            piece = Pieces[i];
            break;
        }

        return (piece, place - piece.FirstFrame);
    }

    /// <summary>For drawing.</summary>
    public double SecondsAt(int place)
    {
        var (piece, frame) = Locate(place);
        return piece.Start + piece.Source.TimeOf(frame).ToDouble();
    }

    /// <summary>The frame on screen at a point of the timeline; past the last one, the end.</summary>
    public int PlaceAt(double seconds)
    {
        if (seconds >= Seconds) return End;
        var piece = Pieces.LastOrDefault(p => p.Start <= seconds) ?? Pieces[0];
        long micro = (long)Math.Max(0, (seconds - piece.Start) * 1_000_000);
        return piece.FirstFrame + piece.Source.FrameAtTime(new Rational(micro, 1_000_000));
    }

    /// <summary>A step by time instead of by frames: at least one frame, and as near to it as there is.</summary>
    public int StepSeconds(int place, int seconds)
    {
        // A little past the instant, so that whole seconds on a 1/60 s grid land on their own frame.
        int to = PlaceAt(Math.Max(0, SecondsAt(place) + seconds + 0.0005));
        return to == place ? Clamp(place + Math.Sign(seconds)) : to;
    }

    /// <summary>The ranges that are kept, as places, in order.</summary>
    public IEnumerable<(int Part, int From, int Until)> Kept()
    {
        foreach (var piece in Pieces)
        {
            foreach (var segment in _lane.Parts[piece.Part].Segments)
            {
                yield return (piece.Part, piece.FirstFrame + piece.Source.FrameOf(segment.In), piece.FirstFrame + piece.Source.FrameOf(segment.Out));
            }
        }
    }

    public bool IsKept(int place) => Kept().Any(k => place >= k.From && place < k.Until);

    public FrameState StateAt(int place)
    {
        var kept = Kept().ToList();
        if (kept.Any(k => place >= k.From && place < k.Until)) return FrameState.Kept;
        if (kept.Count == 0) return FrameState.Cut;
        return place < kept[0].From ? FrameState.BeforeStart : place >= kept[^1].Until ? FrameState.AfterEnd : FrameState.Cut;
    }

    /// <summary>
    /// The lane's own time at a place: what its timer reads there. Null before the start, in a cut
    /// and after the end, except exactly on an end, where it is the time up to it.
    /// </summary>
    public Rational? TimeAt(int place)
    {
        var at = Rational.Zero;
        foreach (var (part, from, until) in Kept())
        {
            var piece = Pieces[part];
            var start = piece.Source.TimeOf(from - piece.FirstFrame);
            if (place >= from && place <= until) return at + piece.Source.TimeOf(place - piece.FirstFrame) - start;
            at += piece.Source.TimeOf(until - piece.FirstFrame) - start;
        }

        return null;
    }

    /// <summary>
    /// What Play plays from a place. From inside the kept picture, the rest of the lane as it will
    /// be exported, joins and all; from anything cut away, that too, up to where the lane goes on.
    /// </summary>
    public PlayRun PlayFrom(int place)
    {
        var ranges = new List<(int Part, int From, int Until)>();
        var kept = Kept().ToList();
        int next = kept.FindIndex(k => k.Until > place);
        if (next < 0)
        {
            var (piece, _) = Locate(place);
            ranges.Add((piece.Part, place, piece.EndFrame));
            for (int i = piece.Part + 1; i < Pieces.Count; i++) ranges.Add((i, Pieces[i].FirstFrame, Pieces[i].EndFrame));
        }
        else
        {
            if (place < kept[next].From)
            {
                foreach (var piece in Pieces.Where(p => p.EndFrame > place && p.FirstFrame < kept[next].From))
                {
                    ranges.Add((piece.Part, Math.Max(place, piece.FirstFrame), Math.Min(kept[next].From, piece.EndFrame)));
                }
            }
            else
            {
                kept[next] = kept[next] with { From = place };
            }

            ranges.AddRange(kept.Skip(next));
        }

        return new PlayRun(this, ranges.Where(r => r.Until > r.From).ToList());
    }
}

/// <summary>A stretch being played: from seconds since Play was pressed to places on the timeline.</summary>
public sealed class PlayRun
{
    /// <summary>The clock is read in milliseconds, so a millisecond is the "output frame" of the schedule.</summary>
    private const int Ticks = 1000;

    private readonly List<int> _offsets;
    private readonly LaneSchedule _schedule;
    private readonly int _end;

    internal PlayRun(LaneTimeline timeline, List<(int Part, int From, int Until)> ranges)
    {
        Timing = LaneTiming.Of(ranges.Select(r =>
        {
            var piece = timeline.Pieces[r.Part];
            return (piece.Source, r.From - piece.FirstFrame, r.Until - piece.FirstFrame);
        }));
        _offsets = ranges.Select(r => timeline.Pieces[r.Part].FirstFrame).ToList();
        _schedule = new LaneSchedule(Timing, Ticks);
        _end = ranges.Count == 0 ? timeline.End : ranges[^1].Until;
    }

    public LaneTiming Timing { get; }

    /// <summary>The place on screen, and whether the stretch is over.</summary>
    public (int Place, bool Ended) At(double seconds)
    {
        long tick = (long)(Math.Max(0, seconds) * Ticks);
        if (tick >= _schedule.EndFrame) return (_end, true);
        var (segment, frame) = _schedule.At(tick);
        for (int i = 0; i < Timing.Segments.Count; i++)
        {
            if (ReferenceEquals(Timing.Segments[i], segment)) return (_offsets[i] + frame, false);
        }

        return (_end, true);
    }
}
