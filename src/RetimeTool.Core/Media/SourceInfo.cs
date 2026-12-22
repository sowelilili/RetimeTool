using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core.Media;

public enum ColourMatrix { Bt601, Bt709, Bt2020 }

/// <summary>
/// One video file with every frame's timestamp. The whole app counts in frame numbers of this list,
/// so a frame number and a timestamp are always two names for the same picture.
/// </summary>
public sealed class SourceInfo
{
    /// <summary>
    /// A frame counts as due this much before its timestamp says, for variable-rate files only.
    /// Their timestamps are often whole milliseconds, and without it a frame meant for 16.667 ms and
    /// written as 17 would miss its output frame and be shown one late.
    /// </summary>
    private static readonly Rational Rounding = new(1, 1000);

    private readonly long[] _pts;
    private readonly int[] _keyFrames;

    public SourceInfo(string path, Rational timeBase, long[] pts, int[] keyFrames, long end, Rational? constantRate)
    {
        if (pts.Length == 0) throw new MediaException($"{System.IO.Path.GetFileName(path)} has no video frames");
        Path = path;
        TimeBase = timeBase;
        _pts = pts;
        _keyFrames = keyFrames;
        End = end;
        ConstantRate = constantRate;

        var span = (End - First) * timeBase;
        Rate = constantRate ?? FrameRates.Snap(span.IsPositive ? new Rational(pts.Length, 1) / span : FrameRates.Fps60);
        Tolerance = constantRate is null ? Rational.Max(timeBase, Rounding) : Rational.Zero;
    }

    public string Path { get; }

    public string Name => System.IO.Path.GetFileName(Path);

    public Rational TimeBase { get; }

    public int FrameCount => _pts.Length;

    public long First => _pts[0];

    /// <summary>The end of the last frame: what an out point at the end of the video is.</summary>
    public long End { get; }

    /// <summary>The rate every frame of the file keeps to, or null for a variable-rate file.</summary>
    public Rational? ConstantRate { get; }

    public bool IsVariable => ConstantRate is null;

    /// <summary>The constant rate, or the average for a variable-rate file.</summary>
    public Rational Rate { get; }

    /// <inheritdoc cref="Rounding"/>
    public Rational Tolerance { get; }

    public IReadOnlyList<int> KeyFrames => _keyFrames;

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>How wide a pixel is for its height; 1 for nearly everything.</summary>
    public double PixelAspect { get; init; } = 1;

    /// <summary>The width the picture is meant to be seen at.</summary>
    public double DisplayWidth => Width * PixelAspect;

    public string Codec { get; init; } = string.Empty;

    public ColourMatrix Matrix { get; init; } = ColourMatrix.Bt709;

    public bool FullRange { get; init; }

    public int VideoStream { get; init; }

    /// <summary>-1 when there is no sound.</summary>
    public int AudioStream { get; init; } = -1;

    public bool HasAudio => AudioStream >= 0;

    /// <summary>The timestamp of a frame; the frame count itself stands for the end of the video.</summary>
    public long PtsOf(int frame) => frame >= _pts.Length ? End : _pts[Math.Max(0, frame)];

    /// <summary>
    /// When a frame begins, counted from the first one: frames / fps when the rate is constant, the
    /// timestamps themselves when it is not. The frame count itself gives the length of the video.
    /// </summary>
    public Rational TimeOf(int frame) =>
        ConstantRate is { } fps ? frame / fps : (PtsOf(frame) - First) * TimeBase;

    /// <summary>The position of a timestamp in the file's own clock, which its sound shares.</summary>
    public Rational ClockOf(int frame) => First * TimeBase + TimeOf(frame);

    public Rational Duration => TimeOf(FrameCount);

    /// <summary>The frame with this timestamp, or the last one before it; the frame count for the end of the video.</summary>
    public int FrameOf(long pts)
    {
        if (pts >= End) return FrameCount;
        int found = Array.BinarySearch(_pts, pts);
        return found >= 0 ? found : Math.Max(0, ~found - 1);
    }

    public bool HasFrameAt(long pts) => pts == End || Array.BinarySearch(_pts, pts) >= 0;

    /// <summary>The frame on screen <paramref name="elapsed"/> after <paramref name="from"/> began, not looking past the last frame.</summary>
    public int FrameAfter(int from, Rational elapsed)
    {
        int frame;
        if (ConstantRate is { } fps)
        {
            long steps = (elapsed * fps).Floor();
            frame = (int)Math.Clamp(from + steps, 0, FrameCount - 1);
        }
        else
        {
            long due = PtsOf(from) + ((elapsed + Tolerance) / TimeBase).Floor();
            frame = Math.Min(FrameOf(due), FrameCount - 1);
        }

        return Math.Max(frame, from);
    }

    /// <summary>The frame on screen at a time from the start of the file.</summary>
    public int FrameAtTime(Rational time) => FrameAfter(0, Rational.Max(Rational.Zero, time));

    /// <summary>The nearest frame at or before this one that decoding can start from.</summary>
    public int KeyFrameFor(int frame)
    {
        int found = Array.BinarySearch(_keyFrames, frame);
        int at = found >= 0 ? found : ~found - 1;
        return at < 0 ? 0 : _keyFrames[at];
    }

    /// <summary>The whole file as a lane part.</summary>
    public Part NewPart() => new(Path, First, End, (long)TimeBase.Num, (long)TimeBase.Den, [new Segment(First, End)]);

    /// <summary>
    /// A part's cuts on this file, for when it stands in for the one they were made on: the same
    /// ones when the files have the same clock, otherwise the frames nearest in time. Null when
    /// they do not fit into it.
    /// </summary>
    public Part? Adopt(Part part)
    {
        if (part.First == First && part.End == End && new Rational(part.TimeBaseNum, part.TimeBaseDen) == TimeBase
            && part.Segments.All(s => HasFrameAt(s.In) && HasFrameAt(s.Out))) return part with { Path = Path };

        var clock = new Rational(part.TimeBaseNum, part.TimeBaseDen);
        long Move(long pts)
        {
            var time = (pts - part.First) * clock;
            int frame = FrameAtTime(time);
            if (frame + 1 <= FrameCount && time - TimeOf(frame) > TimeOf(frame + 1) - time) frame++;
            return PtsOf(frame);
        }

        var moved = part.Segments.Select(s => new Segment(Move(s.In), Move(s.Out))).ToList();
        for (int i = 0; i < moved.Count; i++)
        {
            if (moved[i].Out <= moved[i].In || (i > 0 && moved[i].In < moved[i - 1].Out)) return null;
        }

        return NewPart() with { Segments = new(moved) };
    }
}

/// <summary>A file that cannot be read as video, with words for the person who opened it.</summary>
public sealed class MediaException(string message, Exception? inner = null) : Exception(message, inner);
