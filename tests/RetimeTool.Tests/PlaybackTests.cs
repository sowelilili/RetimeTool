using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Playback;
using RetimeTool.Core.Timing;

namespace RetimeTool.Tests;

public sealed class PlaybackTests(SharedMedia shared) : IClassFixture<SharedMedia>
{
    private readonly TestMedia media = shared.Media;

    private static SourceInfo Source(string name, int frames, Rational rate) =>
        new(name, rate.Inverse(), Enumerable.Range(0, frames).Select(i => (long)i).ToArray(), [0], frames, rate);

    private static (LaneTimeline Timeline, Lane Lane) Make()
    {
        var a = Source("a", 600, 60);
        var b = Source("b", 300, 30);
        var lane = new Lane { Parts = [a.NewPart() with { Segments = [new(60, 120), new(180, 240)] }, b.NewPart() with { Segments = [new(30, 60)] }] };
        return (LaneTimeline.Of(lane, p => p == "a" ? a : b)!, lane);
    }

    [Fact]
    public void Places_and_times_match_across_files()
    {
        var (timeline, _) = Make();
        Assert.Equal((900, 20.0), (timeline.End, timeline.Seconds));
        Assert.Equal((0, 599), (timeline.Locate(599).Piece.Part, timeline.Locate(599).Frame));
        Assert.Equal((1, 0), (timeline.Locate(600).Piece.Part, timeline.Locate(600).Frame));
        Assert.Equal((1, 300), (timeline.Locate(900).Piece.Part, timeline.Locate(900).Frame));
        for (int place = 0; place <= timeline.End; place++) Assert.Equal(place, timeline.PlaceAt(timeline.SecondsAt(place) + 0.0005));
        Assert.Equal(660, timeline.StepSeconds(630, 1));
        Assert.Equal(540, timeline.StepSeconds(600, -1));
        Assert.Equal(900, timeline.StepSeconds(899, 1));
        Assert.Equal(0, timeline.StepSeconds(20, -1));
    }

    [Fact]
    public void The_timer_at_the_playhead_counts_only_what_is_kept()
    {
        var (timeline, lane) = Make();
        Assert.Null(timeline.TimeAt(59));
        Assert.Equal(Rational.Zero, timeline.TimeAt(60));
        Assert.Equal(new Rational(1, 2), timeline.TimeAt(90));
        Assert.Equal(1, timeline.TimeAt(120));
        Assert.Null(timeline.TimeAt(150));
        Assert.Equal(new Rational(3, 2), timeline.TimeAt(210));
        Assert.Equal(3, timeline.TimeAt(660));
        Assert.Equal(LaneTiming.Of(lane, p => timeline.Pieces.First(x => x.Source.Path == p).Source)!.Duration, timeline.TimeAt(660));
        Assert.Null(timeline.TimeAt(661));
    }

    [Fact]
    public void Only_what_lies_between_counted_parts_is_a_cut()
    {
        var (timeline, _) = Make();
        foreach (var (place, state) in new[]
                 {
                     (0, FrameState.BeforeStart), (59, FrameState.BeforeStart), (60, FrameState.Kept), (119, FrameState.Kept), (120, FrameState.Cut), (179, FrameState.Cut),
                     (180, FrameState.Kept), (240, FrameState.Cut), (629, FrameState.Cut), (630, FrameState.Kept), (660, FrameState.AfterEnd), (899, FrameState.AfterEnd),
                 })
        {
            Assert.Equal((place, state), (place, timeline.StateAt(place)));
            Assert.Equal(state == FrameState.Kept, timeline.IsKept(place));
        }
    }

    [Fact]
    public void Playing_goes_over_the_cuts_as_the_export_does()
    {
        var (timeline, _) = Make();
        var run = timeline.PlayFrom(90);
        Assert.Equal((90, false), run.At(0));
        Assert.Equal((119, false), run.At(0.499));
        Assert.Equal((180, false), run.At(0.5));
        Assert.Equal((630, false), run.At(1.5));
        Assert.Equal((660, true), run.At(2.5));

        // From something cut away, that is what is played, on into the lane.
        var before = timeline.PlayFrom(0);
        Assert.Equal((30, false), before.At(0.5));
        Assert.Equal((180, false), before.At(2));
        Assert.Equal((150, false), timeline.PlayFrom(150).At(0));
        Assert.Equal((180, false), timeline.PlayFrom(150).At(0.5));
        Assert.Equal((780, false), timeline.PlayFrom(750).At(1));
    }

    [Fact]
    public void The_comparison_preview_shows_the_exports_own_frames()
    {
        Grid.Cut[] first = [new(media.H264At60, 100, 220)], second = [new(media.H264At30, 10, 40)];
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings, Grid.Lane("a", first) with { Crop = new CropBox(0.25, 0, 0.5, 1) }, Grid.Lane("b", second) with { Crop = new CropBox(0, 0.3, 1, 0.6) }), Grid.Open);
        using var player = new ComparisonPlayer(plan, DecodeMode.SoftwareOnly, sound: false);
        foreach (long frame in new long[] { 0, 1, 2, 90, 30, 119, 120, 179, 0 })
        {
            player.Seek(frame);
            long shown = -1;
            var until = DateTime.UtcNow.AddSeconds(10);
            byte[]? drawn = null;
            while (shown != frame && DateTime.UtcNow < until)
            {
                player.Tick(ref shown, canvas => drawn = canvas.Data.ToArray());
                Thread.Sleep(1);
            }

            Assert.Null(player.Error);
            Assert.Equal(frame, shown);
            using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly, frame);
            using var expected = new Canvas(plan.Layout.Width, plan.Layout.Height);
            renderer.Next(expected);
            Assert.True(expected.Data.SequenceEqual(drawn));
        }
    }
}
