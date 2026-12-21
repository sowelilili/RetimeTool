using RetimeGrid.Core.Media;
using RetimeGrid.Core.Model;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.Core.Export;

/// <summary>One video of the grid: its cell, its words and which frame it shows when.</summary>
public sealed record RenderLane(int LaneIndex, string Label, int Colour, PictureTransform Picture, Box Cell, LaneSchedule Schedule, double Volume = 1, bool Muted = false)
{
    public Rational Time => Schedule.Timing.Duration;
}

/// <summary>
/// Everything about an export that can be decided before a single frame is decoded: the layout, the
/// exact number of output frames, and for every one of them which source frame each cell shows and
/// what its timer reads.
/// </summary>
public sealed class RenderPlan
{
    private RenderPlan(ExportSettings settings, Rational rate, GridLayout layout, IReadOnlyList<RenderLane> lanes)
    {
        Settings = settings;
        Rate = rate;
        Layout = layout;
        Lanes = lanes;
        Fastest = lanes.Select(l => l.Time).Aggregate(Rational.Min);
        SlowestEnd = lanes.Max(l => l.Schedule.EndFrame);
        TotalFrames = SlowestEnd + Math.Max(1, (Math.Clamp(settings.TailSeconds, 0, 60) * rate).Ceiling());
    }

    public ExportSettings Settings { get; }

    public Rational Rate { get; }

    public GridLayout Layout { get; }

    public IReadOnlyList<RenderLane> Lanes { get; }

    public Rational Fastest { get; }

    /// <summary>The first output frame on which every lane has finished.</summary>
    public long SlowestEnd { get; }

    /// <summary>Lanes and the held ending together. There is always at least one frame with every final time on it.</summary>
    public long TotalFrames { get; }

    public Rational Duration => TotalFrames / Rate;

    /// <exception cref="MediaException">When there is nothing to show, or a file is not open.</exception>
    public static RenderPlan Create(Project project, Func<string, SourceInfo?> open)
    {
        var settings = project.Export;
        var used = project.Lanes.Select((lane, index) => (Lane: lane, Index: index)).Where(l => !l.Lane.IsEmpty).ToList();
        if (used.Count == 0) throw new MediaException("There are no videos in the project");

        var timings = new List<LaneTiming>();
        foreach (var (lane, index) in used)
        {
            timings.Add(LaneTiming.Of(lane, open) ?? throw new MediaException($"A file of {Name(lane, index)} is missing or not read yet"));
        }

        var rate = settings.FixedRate ?? FrameRates.ForExport(timings.SelectMany(t => t.Segments).Select(s => s.Source.Rate));
        var layout = GridLayout.For(used.Count, settings.Arrangement, settings.Height, settings.TrimFrame);
        var lanes = used.Select((l, i) => new RenderLane(l.Index, Name(l.Lane, l.Index), l.Lane.Colour, l.Lane.Picture,
            layout.Cells[i], new LaneSchedule(timings[i], rate), l.Lane.Volume, l.Lane.Muted)).ToList();
        return new RenderPlan(settings, rate, layout, lanes);
    }

    public static string Name(Lane lane, int index) =>
        string.IsNullOrWhiteSpace(lane.Label) ? $"Video {index + 1}" : lane.Label.Trim();

    /// <summary>
    /// What the running timer of a lane reads on an output frame: the frame's own number over the
    /// output rate, cut off after the last digit. Null once the lane has finished.
    /// </summary>
    public string? TimerText(int lane, long outputFrame)
    {
        var schedule = Lanes[lane].Schedule;
        if (outputFrame >= schedule.EndFrame) return null;

        // A variable-rate file may be over a rounding's width before its last timestamp says so.
        var time = Rational.Min(schedule.TimeAt(outputFrame), Lanes[lane].Time);
        return TimeText.Format(time, Settings.TimerDecimals);
    }

    /// <summary>The final time as the app shows it, always to the millisecond.</summary>
    public string FinalText(int lane) => TimeText.Format(Lanes[lane].Time);

    /// <summary>"+0.900", or null for the fastest lane, for a lane on its own, and when gaps are off.</summary>
    public string? GapText(int lane)
    {
        if (!Settings.Gaps || Lanes.Count < 2 || IsFastest(lane)) return null;
        return TimeText.FormatGap(Lanes[lane].Time, Fastest);
    }

    /// <summary>By the times as shown: two runs that read the same are both the fastest.</summary>
    public bool IsFastest(int lane) => TimeText.Milliseconds(Lanes[lane].Time) == TimeText.Milliseconds(Fastest);
}
