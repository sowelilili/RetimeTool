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

    /// <summary>What the player shows once it has settled on a frame, and that it says so only when it has.</summary>
    private static byte[] Settle(ComparisonPlayer player, long frame)
    {
        byte[]? drawn = null;
        var until = DateTime.UtcNow.AddSeconds(30);
        do
        {
            player.Tick(canvas => drawn = canvas.Data.ToArray());
            Assert.Null(player.Error);
            Thread.Sleep(1);
        }
        while (!player.IsReady && DateTime.UtcNow < until);
        Assert.Equal((frame, true), (player.ShownFrame, player.IsReady));

        // Standing still nothing is drawn again, so the last one handed over is the one on the screen.
        player.Tick(_ => Assert.Fail("Drawn again without a reason"));
        return drawn!;
    }

    private static void ShowsTheExportsFrames(RenderPlan plan, IEnumerable<long> frames)
    {
        using var player = new ComparisonPlayer(plan, DecodeMode.SoftwareOnly, sound: false);
        using var expected = new Canvas(plan.Layout.Width, plan.Layout.Height);
        byte[] drawn = [];
        foreach (long frame in frames)
        {
            // Asking for the frame that is there already draws nothing.
            if (frame != player.ShownFrame || !player.IsExact)
            {
                player.Seek(frame);
                drawn = Settle(player, frame);
            }

            using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly, frame);
            renderer.Next(expected);
            Assert.True(expected.Data.SequenceEqual(drawn), $"Frame {frame} is not the export's");
        }
    }

    [Fact]
    public void The_comparison_preview_shows_the_exports_own_frames()
    {
        Grid.Cut[] first = [new(media.H264At60, 100, 220)], second = [new(media.H264At30, 10, 40)];
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings, Grid.Lane("a", first) with { Crop = new CropBox(0.25, 0, 0.5, 1) }, Grid.Lane("b", second) with { Crop = new CropBox(0, 0.3, 1, 0.6) }), Grid.Open);
        ShowsTheExportsFrames(plan, [0, 1, 2, 90, 30, 119, 120, 179, 0]);
    }

    /// <summary>Joins of files and cuts, a variable rate, a rate that skips frames, and lanes that end at other times.</summary>
    [Theory]
    [InlineData(OutputRate.Fps60)]
    [InlineData(OutputRate.Fps30)]
    public void The_preview_is_the_export_over_joins_and_in_any_order(OutputRate rate)
    {
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings with { Rate = rate },
            Grid.Lane("joined", new(media.Hevc, 240, 262), new(media.Hevc, 500, 520), new(media.H264At5994, 30, 60), new(media.Hevc, 10, 40)),
            Grid.Lane("variable", new Grid.Cut(media.Variable, 80, 190)),
            Grid.Lane("thirty", new Grid.Cut(media.H264At30, 100, 130), new Grid.Cut(media.H264At30, 249, 262)),
            Grid.Lane("short", new Grid.Cut(media.Offset, 5, 9))), Grid.Open);
        var random = new Random(11);
        long last = plan.TotalFrames - 1, at = 0;
        var frames = Enumerable.Range(0, 90).Select(i => at = Math.Clamp(i switch
        {
            < 30 => at + 1,
            30 => last,
            < 60 => at - (i % 5 == 0 ? 7 : 1),
            _ => random.NextInt64(last + 1),
        }, 0, last)).ToList();
        ShowsTheExportsFrames(plan, frames);
    }

    /// <summary>
    /// A hand that never waits. Whatever is on the screen meanwhile, the words on it are those of the
    /// frame that was asked for, and it is called exact only when the pictures are its own as well.
    /// </summary>
    [Fact]
    public void While_scrubbing_nothing_is_called_exact_that_is_not()
    {
        Grid.Cut[] first = [new(media.Hevc, 20, 640)], second = [new(media.H264At60, 100, 900)];
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings with { Labels = false, Timer = false }, Grid.Lane("a", first), Grid.Lane("b", second)), Grid.Open);
        using var player = new ComparisonPlayer(plan, DecodeMode.SoftwareOnly, sound: false);
        Settle(player, 0);
        int exact = 0, standIns = 0;
        for (int i = 0; i < 900; i++)
        {
            long to = i switch { < 300 => i * 2, < 600 => 600 - (i - 300) * 2, < 750 => (i - 600) * 4, _ => 600 - (i - 750) * 3 };
            player.Seek(to);
            player.Tick(canvas =>
            {
                Assert.Equal(to, player.ShownFrame);
                for (int lane = 0; lane < 2; lane++)
                {
                    var cell = plan.Layout.Cells[lane];
                    int number = Number(canvas, new Box(cell.X, cell.Y + (cell.Height - 180) / 2, 320, 180)), own = lane == 0 ? 20 + (int)to : 100 + (int)to;
                    if (player.IsExact) Assert.Equal(own, number);
                    else Assert.InRange(Math.Abs(own - number), 0, player.Off);
                }

                if (player.IsExact) exact++;
                else standIns++;
            });
            Thread.Sleep(i % 4 == 0 ? 1 : 0);
        }

        Assert.True(exact + standIns > 500, $"{exact} exact, {standIns} stand-ins");
        Settle(player, player.Position);
    }

    /// <summary>The number in the blocks of a test picture, read from a canvas.</summary>
    private static unsafe int Number(Canvas canvas, Box picture)
    {
        int code = 0;
        for (int bit = 0; bit < 16; bit++) code = code << 1 | (canvas.Y[(picture.Y + 90) * canvas.Width + picture.X + bit * 20 + 10] > 120 ? 1 : 0);
        return code & 0x1FFF;
    }

    [Fact]
    public void Playing_shows_every_frame_in_its_turn_and_stops_on_the_last()
    {
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings, Grid.Lane("a", new Grid.Cut(media.H264At60, 100, 160)), Grid.Lane("b", new Grid.Cut(media.H264At30, 10, 40))), Grid.Open);
        using var player = new ComparisonPlayer(plan, DecodeMode.SoftwareOnly, sound: false);
        Settle(player, 0);
        player.Play();
        long before = 0;
        var until = DateTime.UtcNow.AddSeconds(20);
        while (player.IsPlaying && DateTime.UtcNow < until)
        {
            player.Tick(_ =>
            {
                Assert.True(player.IsExact && player.ShownFrame > before && player.ShownFrame <= player.Position);
                before = player.ShownFrame;
            });
            Thread.Sleep(1);
        }

        Settle(player, plan.TotalFrames - 1);
    }

    [Theory]
    [InlineData(1 / 60.0)]
    [InlineData(1 / 59.94)]
    [InlineData(1 / 144.0)]
    [InlineData(1 / 180.0)]
    public void An_uneven_look_at_the_clock_does_not_make_the_time_uneven(double screen)
    {
        var random = new Random(2);
        var steady = new SteadyTime();
        double before = 0;
        int uneven = 0;
        for (int i = 1; i < 6000; i++)
        {
            double now = i * screen + random.NextDouble() * Math.Min(0.004, screen * 0.6), at = steady.Read(now, now + 100);
            Assert.True(at >= before);
            Assert.InRange(Math.Abs(at - now), 0, 0.026);

            // On a display with more screens than the video has frames every frame has its turn, from the first on.
            if (screen < 0.01) Assert.InRange((int)(at * 60) - (int)(before * 60), 0, 1);
            if (i > 100 && Math.Abs(at - before - screen) > 0.0012) uneven++;
            before = at;
        }

        Assert.Equal(0, uneven);
    }

    [Fact]
    public void Decoders_go_from_one_user_to_the_next()
    {
        var source = Grid.Open(media.Hevc.Path);
        using var pool = new DecoderPool();
        var first = pool.Rent(source, DecodeMode.SoftwareOnly);
        first.DecodeOne(300)!.Dispose();
        pool.Return(first);
        Assert.Same(first, pool.Rent(source, DecodeMode.SoftwareOnly));
        Assert.NotSame(first, pool.Rent(source, DecodeMode.SoftwareOnly));
        pool.Return(first);

        // A server that rests lends its decoder on, and gets it back when it is asked for a picture again.
        using var server = new FrameServer(source, DecodeMode.SoftwareOnly, pool: pool);
        FrameServerTests.Exact(server).Dispose();
        Assert.Equal(0, pool.Count);
        server.Pause();
        Assert.True(SpinWait.SpinUntil(() => pool.Count == 1, 10_000));
        Assert.False(server.Has(0));
        server.Request(77);
        using (var frame = FrameServerTests.Exact(server)) Assert.Equal((4, 77), TestMedia.Read(frame));
        Assert.Equal(0, pool.Count);
        server.Dispose();
        Assert.True(SpinWait.SpinUntil(() => pool.Count == 1, 10_000));
        pool.Clear();
        Assert.Equal(0, pool.Count);
    }
}
