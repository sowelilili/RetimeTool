using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;
using Xunit.Abstractions;

namespace RetimeTool.Tests;

/// <summary>Exports through the real ffmpeg, opens the file again and reads every cell of every frame.</summary>
public sealed class ExportTests(SharedMedia shared, ITestOutputHelper output) : IClassFixture<SharedMedia>, IDisposable
{
    private readonly TestMedia media = shared.Media;

    private readonly string _folder = Directory.CreateTempSubdirectory("retimetool-export-").FullName;

    private Exporter Exporter => new(Encoders.FindFfmpeg(null)!, Path.Combine(_folder, "work")) { Decode = DecodeMode.SoftwareOnly };

    private string Target(string name = "out.mp4") => Path.Combine(_folder, name);

    [Fact]
    public void Mixed_rates_stay_exact_over_a_thousand_frames()
    {
        Grid.Cut[][] lanes =
        [
            [new(media.H264At60, 100, 1150)],
            [new(media.H264At5994, 37, 1087)],
            [new(media.H264At30, 10, 522)],
            [new(media.Variable, 5, 880)],
        ];
        var made = ExportAndCheck(Grid.Settings, FrameRates.Fps60, lanes);
        Assert.True(made.FrameCount > 1000);
    }

    [Fact]
    public void A_59_94_grid_is_exact_too()
    {
        ExportAndCheck(Grid.Settings with { Rate = OutputRate.Fps5994 }, FrameRates.Fps5994,
            [new(media.H264At5994, 200, 700)],
            [new(media.H264At60, 0, 500)],
            [new(media.Milliseconds, 251, 700)],
            [new(media.Hevc, 249, 700)]);
    }

    [Fact]
    public void A_30_fps_grid_shows_every_other_frame()
    {
        ExportAndCheck(Grid.Settings with { Rate = OutputRate.Fps30 }, 30,
            [new(media.H264At60, 11, 311)],
            [new(media.H264At30, 5, 150)],
            [new(media.Offset, 1, 400)]);
    }

    [Fact]
    public void Segments_join_without_a_lost_or_doubled_frame()
    {
        Grid.Cut[] joined =
        [
            new(media.H264At60, 100, 160), new(media.H264At60, 200, 201), new(media.H264At60, 245, 262),
            new(media.Hevc, 240, 270), new(media.Offset, 390, 400), new(media.H264At60, 0, 5),
        ];
        ExportAndCheck(Grid.Settings, 60, joined, [new(media.Hevc, 0, 30)]);

        // On a grid of the sources' own rate every kept frame is there exactly once.
        var schedule = new LaneSchedule(LaneTiming.Of(Grid.Lane("x", joined), Grid.Open)!, 60);
        var shown = Enumerable.Range(0, (int)schedule.EndFrame).Select(k => schedule.At(k)).Select(s => (s.Segment.Source.Path, s.Frame));
        Assert.Equal(joined.SelectMany(c => Enumerable.Range(c.In, c.Out - c.In).Select(f => (c.Clip.Path, f))), shown);
    }

    [Fact]
    public void Segments_of_different_rates_join_exactly()
    {
        ExportAndCheck(Grid.Settings, 60,
            [new(media.H264At5994, 10, 111), new(media.H264At30, 20, 61), new(media.Variable, 90, 130), new(media.Milliseconds, 5, 50)],
            [new(media.Variable, 0, 12), new(media.Variable, 95, 108), new(media.H264At60, 3, 40)]);
    }

    /// <summary>Lanes in, file out, everything about the file checked against the plain working-out in <see cref="Grid"/>.</summary>
    private SourceInfo ExportAndCheck(ExportSettings settings, Rational rate, params Grid.Cut[][] lanes)
    {
        var project = Grid.Project(settings, lanes.Select((cuts, i) => Grid.Lane($"Runner {i + 1}", cuts)).ToArray());
        var plan = RenderPlan.Create(project, Grid.Open);
        Assert.Equal(rate, plan.Rate);

        long[] ends = lanes.Select(cuts => (long)Enumerable.Range(0, 100_000).First(k => Grid.Expected(cuts, k, rate) is null)).ToArray();
        long total = ends.Max() + (settings.TailSeconds * rate).Ceiling();
        for (int i = 0; i < lanes.Length; i++)
        {
            Assert.Equal(Grid.Length(lanes[i]), plan.Lanes[i].Time);
            Assert.Equal(ends[i], plan.Lanes[i].Schedule.EndFrame);
        }

        var result = Exporter.Run(plan, Target(), overwrite: false);
        output.WriteLine($"{result.Frames} frames in {result.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(0, result.Substituted);

        var made = MediaProbe.Open(Target());
        Assert.Equal(total, made.FrameCount);
        Assert.Equal(rate, made.ConstantRate);
        Assert.Equal((plan.Layout.Width, plan.Layout.Height), (made.Width, made.Height));

        int checkedFrames = 0;
        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        decoder.Decode(0, made.FrameCount - 1, frame =>
        {
            for (int i = 0; i < lanes.Length; i++)
            {
                var cell = plan.Layout.Cells[i];
                if (Grid.Expected(lanes[i], frame.Index, rate) is { } expected)
                {
                    Assert.Equal((frame.Index, i, expected), (frame.Index, i, TestMedia.Read(frame, cell.X, cell.Y, cell.Width, cell.Height)));
                }
                else
                {
                    Assert.True(Grid.IsBlack(frame, cell), $"Cell {i} is not black at frame {frame.Index}, {frame.Index - ends[i]} after its end");
                }
            }

            checkedFrames++;
            frame.Dispose();
        });
        Assert.Equal(total, checkedFrames);
        return made;
    }

    [Fact]
    public void Timers_read_the_output_frame_number_over_the_rate()
    {
        var lane = Grid.Lane("Timer", new Grid.Cut(media.H264At5994, 0, 1300));
        foreach (var (rate, num, den) in new[] { (OutputRate.Fps60, 60L, 1L), (OutputRate.Fps5994, 60000L, 1001L), (OutputRate.Fps30, 30L, 1L) })
        {
            foreach (int decimals in new[] { 1, 2, 3 })
            {
                var plan = RenderPlan.Create(Grid.Project(Grid.Settings with { Rate = rate }, lane), Grid.Open, decimals);
                long scale = decimals switch { 1 => 10, 2 => 100, _ => 1000 };
                for (long k = 0; k < plan.Lanes[0].Schedule.EndFrame; k++)
                {
                    long units = k * den * scale / num;
                    string text = $"{units / scale}.{(units % scale).ToString().PadLeft(decimals, '0')}";
                    Assert.Equal(text, plan.TimerText(0, k));
                }

                Assert.Null(plan.TimerText(0, plan.Lanes[0].Schedule.EndFrame));
            }
        }

        // The instants the ffmpeg prototype got wrong.
        var sixty = RenderPlan.Create(Grid.Project(Grid.Settings with { Rate = OutputRate.Fps60 }, lane), Grid.Open, 3);
        Assert.Equal("9.500", sixty.TimerText(0, 570));
        Assert.Equal("1.150", sixty.TimerText(0, 69));
        Assert.Equal(TimeText.Format(1300 / FrameRates.Fps5994), sixty.FinalText(0));
    }

    [Fact]
    public unsafe void The_timer_in_the_file_is_the_one_for_its_frame()
    {
        var settings = Grid.Settings with { TimerSize = TextSize.Large };
        var project = Grid.Project(settings, Grid.Lane("A", new Grid.Cut(media.H264At60, 0, 620)), Grid.Lane("B", new Grid.Cut(media.H264At5994, 0, 600)));
        var plan = RenderPlan.Create(project, Grid.Open, 3);
        Exporter.Run(plan, Target(), overwrite: false);

        var made = MediaProbe.Open(Target());
        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        foreach (int k in new[] { 1, 69, 300, 499, 570, 598 })
        {
            using var frame = decoder.DecodeOne(k)!;
            for (int lane = 0; lane < 2; lane++)
            {
                // The words drawn afresh for the frames around this one: the file must look most
                // like its own, although the pictures behind barely differ.
                var cell = plan.Layout.Cells[lane];
                var differences = Enumerable.Range(k - 1, 3).ToDictionary(n => n, n =>
                {
                    using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly, n);
                    using var canvas = new Canvas(plan.Layout.Width, plan.Layout.Height);
                    renderer.Next(canvas);
                    long sum = 0;
                    for (int y = cell.Bottom - 34; y < cell.Bottom - 6; y++)
                    {
                        for (int x = cell.X + 6; x < cell.X + 110; x++)
                        {
                            sum += Math.Abs(canvas.Y[y * canvas.Width + x] - frame.Plane(0)[y * frame.StrideOf(0) + x]);
                        }
                    }

                    return sum;
                });
                Assert.True(differences[k] * 2 < differences[k - 1] && differences[k] * 2 < differences[k + 1],
                    $"frame {k}: {string.Join(", ", differences)}");
            }
        }
    }

    [Fact]
    public void The_finished_cells_say_the_retime_and_the_gap()
    {
        var project = Grid.Project(Grid.Settings,
            Grid.Lane("Slow", new Grid.Cut(media.H264At60, 0, 654)), Grid.Lane("Fast", new Grid.Cut(media.H264At60, 100, 700)), Grid.Lane("", new Grid.Cut(media.H264At60, 100, 700)));
        var plan = RenderPlan.Create(project, Grid.Open, 3);
        Assert.Equal(["10.900", "10.000", "10.000"], Enumerable.Range(0, 3).Select(plan.FinalText));
        Assert.Equal(["+0.900", null, null], Enumerable.Range(0, 3).Select(plan.GapText));
        var usual = RenderPlan.Create(project, Grid.Open);
        Assert.Equal(["10.90", "10.00", "10.00"], Enumerable.Range(0, 3).Select(usual.FinalText));
        Assert.Equal(["+0.90", null, null], Enumerable.Range(0, 3).Select(usual.GapText));
        Assert.Equal([false, true, true], Enumerable.Range(0, 3).Select(plan.IsFastest));
        Assert.Equal("Video 3", plan.Lanes[2].Label);
        Assert.Equal(654 + 60, plan.TotalFrames);
        Assert.Equal((654 + 1), RenderPlan.Create(project with { Export = Grid.Settings with { TailSeconds = 0 } }, Grid.Open).TotalFrames);
    }

    /// <summary>19.8667 s and 19.8833 s against 19.9 s: what is cut off is cut off everywhere alike.</summary>
    [Fact]
    public void Final_times_and_gaps_have_the_chosen_decimals()
    {
        var project = Grid.Project(Grid.Settings,
            Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 1192)), Grid.Lane("b", new Grid.Cut(media.H264At60, 0, 1193)), Grid.Lane("c", new Grid.Cut(media.H264At60, 0, 1200)));
        string?[] Texts(int decimals)
        {
            var plan = RenderPlan.Create(project, Grid.Open, decimals);
            return [.. Enumerable.Range(0, 3).SelectMany(i => new[] { plan.FinalText(i), plan.GapText(i) })];
        }

        Assert.Equal(["19.866", null, "19.883", "+0.017", "20.000", "+0.134"], Texts(3));
        Assert.Equal(["19.86", null, "19.88", "+0.02", "20.00", "+0.14"], Texts(2));

        // The first two read the same with one decimal, so both are the fastest.
        Assert.Equal(["19.8", null, "19.8", null, "20.0", "+0.2"], Texts(1));
    }

    [Fact]
    public unsafe void The_gap_has_the_colour_LiveSplit_gives_to_time_lost()
    {
        var project = Grid.Project(Grid.Settings with { Height = 720, TimerSize = TextSize.Small, Labels = false },
            Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 20)), Grid.Lane("b", new Grid.Cut(media.H264At60, 0, 50)));
        var plan = RenderPlan.Create(project, Grid.Open);
        using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly, plan.SlowestEnd);
        using var canvas = new Canvas(plan.Layout.Width, plan.Layout.Height);
        Assert.True(renderer.Next(canvas));

        // CC1200 in BT.709 is Y 64, Cb 101, Cr 210; the middle of a stroke must be that and not a blend.
        int most = 0, luma = 0;
        var cell = plan.Layout.Cells[1];
        for (int y = cell.Y / 2; y < cell.Bottom / 2; y++)
        {
            for (int x = cell.X / 2; x < cell.Right / 2; x++)
            {
                int red = canvas.Plane(2)[y * canvas.StrideOf(2) + x];
                if (red <= most) continue;
                most = red;
                luma = canvas.Y[2 * y * canvas.Width + 2 * x];
            }
        }

        Assert.InRange(most, 208, 212);
        Assert.InRange(luma, 60, 68);
    }

    [Fact]
    public unsafe void The_fastest_time_has_the_colour_LiveSplit_gives_to_time_gained()
    {
        var project = Grid.Project(Grid.Settings with { Height = 720, Labels = false },
            Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 20)), Grid.Lane("b", new Grid.Cut(media.H264At60, 0, 50)));
        var plan = RenderPlan.Create(project, Grid.Open);
        using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly, plan.SlowestEnd);
        using var canvas = new Canvas(plan.Layout.Width, plan.Layout.Height);
        Assert.True(renderer.Next(canvas));

        // 00CC36 in BT.709 is Y 145, Cb 83, Cr 44.
        int least = 255, luma = 0, blue = 0;
        var cell = plan.Layout.Cells[0];
        for (int y = cell.Y / 2; y < cell.Bottom / 2; y++)
        {
            for (int x = cell.X / 2; x < cell.Right / 2; x++)
            {
                int red = canvas.Plane(2)[y * canvas.StrideOf(2) + x];
                if (red >= least) continue;
                least = red;
                luma = canvas.Y[2 * y * canvas.Width + 2 * x];
                blue = canvas.Plane(1)[y * canvas.StrideOf(1) + x];
            }
        }

        Assert.InRange(least, 42, 46);
        Assert.InRange(blue, 81, 85);
        Assert.InRange(luma, 141, 149);
    }

    [Theory]
    [InlineData("O'Neil: 100% \"best\" \\ run, [a];b=c")]
    [InlineData("日本語 Ünïcødé Ратчет 🏁 %{pts} \\N")]
    [InlineData("a very long runner name that cannot possibly fit into a cell of this size without being cut somewhere")]
    public unsafe void Any_name_can_be_drawn(string name)
    {
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings, Grid.Lane(name, new Grid.Cut(media.H264At60, 0, 20)), Grid.Lane("b", new Grid.Cut(media.H264At60, 0, 40))), Grid.Open);
        var result = Exporter.Run(plan, Target("it's 100% [odd], ünïcode 日本.mp4"), overwrite: false);
        var made = MediaProbe.Open(result.Path);
        Assert.Equal(plan.TotalFrames, made.FrameCount);

        // White letters on the plate, and more of them than the plate of the lane called "b".
        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        using var frame = decoder.DecodeOne(5)!;
        int Bright(Box cell)
        {
            int count = 0;
            for (int y = cell.Y; y < cell.Y + 28; y++)
            {
                for (int x = cell.X; x < cell.Right; x++) count += frame.Plane(0)[y * frame.StrideOf(0) + x] > 180 ? 1 : 0;
            }

            return count;
        }

        Assert.True(Bright(plan.Layout.Cells[0]) > 3 * Bright(plan.Layout.Cells[1]));
    }

    [Fact]
    public void A_cancelled_export_leaves_nothing_behind()
    {
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings, Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 1300))), Grid.Open);
        File.WriteAllText(Target("other.txt"), "mine");
        using var cancel = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => Exporter.Run(plan, Target(), overwrite: false, p =>
        {
            if (p.Frame > 60) cancel.Cancel();
        }, cancel.Token));
        Assert.Equal([Target("other.txt")], Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void An_existing_file_is_only_replaced_when_told_to_and_only_by_a_whole_one()
    {
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings, Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 30))), Grid.Open);
        File.WriteAllText(Target(), "old");
        Assert.Throws<MediaException>(() => Exporter.Run(plan, Target(), overwrite: false));
        Assert.Equal("old", File.ReadAllText(Target()));

        var broken = RenderPlan.Create(Grid.Project(Grid.Settings with { Encoder = "no_such_encoder" }, Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 30))), Grid.Open);
        var error = Assert.Throws<MediaException>(() => Exporter.Run(broken, Target(), overwrite: true));
        Assert.Contains("no_such_encoder", error.Message);
        Assert.Equal("old", File.ReadAllText(Target()));

        Exporter.Run(plan, Target(), overwrite: true);
        Assert.Equal(90, MediaProbe.Open(Target()).FrameCount);

        Assert.Throws<MediaException>(() => Exporter.Run(plan, media.H264At60.Path, overwrite: true));
    }

    [Fact]
    public void A_target_size_is_kept_with_every_frame_there()
    {
        var settings = Grid.Settings with { Quality = QualityPreset.TargetSize, TargetMegabytes = 1, Audio = AudioChoice.Mix, Height = 720 };
        var plan = RenderPlan.Create(Grid.Project(settings, Grid.Lane("a", new Grid.Cut(media.H264At60, 0, 300)), Grid.Lane("b", new Grid.Cut(media.H264At5994, 0, 200))), Grid.Open);
        var result = Exporter.Run(plan, Target(), overwrite: false);
        output.WriteLine($"{result.Bytes} bytes");
        Assert.InRange(result.Bytes, 1, 1_000_000);
        Assert.Equal(360, MediaProbe.Open(Target()).FrameCount);
        Assert.True(MediaProbe.Open(Target()).HasAudio);
    }

    [Fact]
    public void Every_working_encoder_keeps_every_frame()
    {
        string ffmpeg = Encoders.FindFfmpeg(null)!;
        foreach (string encoder in Encoders.Available(ffmpeg))
        {
            var plan = RenderPlan.Create(Grid.Project(Grid.Settings with { Encoder = encoder, Height = 720, Audio = AudioChoice.Mix, Quality = QualityPreset.Good }, Grid.Lane("a", new Grid.Cut(media.H264At60, 5, 133))), Grid.Open);
            var result = Exporter.Run(plan, Target(encoder + ".mp4"), overwrite: false);
            output.WriteLine($"{encoder}: {result.Frames} frames, {result.Bytes} bytes");

            var made = MediaProbe.Open(result.Path);
            using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
            foreach (int k in new[] { 0, 1, 64, 127 })
            {
                using var frame = decoder.DecodeOne(k)!;
                Assert.Equal((1, 5 + k), TestMedia.Read(frame, 0, 0, frame.Width, frame.Height));
            }

            using var last = decoder.DecodeOne(128)!;
            Assert.True(Grid.IsBlack(last, new Box(0, 0, last.Width, last.Height)));
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
