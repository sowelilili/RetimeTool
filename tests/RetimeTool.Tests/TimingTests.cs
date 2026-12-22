using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.Tests;

public sealed class TimingTests
{
    private static SourceInfo Source(string name, Rational timeBase, IEnumerable<long> pts, long end, Rational? rate) =>
        new(name, timeBase, pts.ToArray(), [0], end, rate);

    private static Rational R(long n, long d) => new(n, d);

    [Fact]
    public void Fractions_are_exact()
    {
        Assert.Equal(R(1, 2), R(1, 3) + R(1, 6));
        Assert.Equal(R(-1, 2), R(3, -6));
        Assert.Equal(-1, R(-1, 2).Floor());
        Assert.Equal(0, R(-1, 2).Ceiling());
        Assert.Equal(2, R(3, 2).Ceiling());
        Assert.Equal(2, R(3, 2).Round());
        Assert.True(R(1001, 60000) > R(1, 60));
        Assert.Equal("60000/1001", FrameRates.Fps5994.ToString());
        Assert.True(Rational.TryParse("60000/1001", out var rate) && rate == FrameRates.Fps5994);
        Assert.False(Rational.TryParse("1/0", out _));

        // The two values the ffmpeg prototype stumbled over: 1/60 added up, and multiplied out.
        var sum = Rational.Zero;
        for (int i = 0; i < 100_000; i++) sum += R(1, 60);
        Assert.Equal(R(100_000, 60), sum);
        Assert.Throws<OverflowException>(() => new Rational(Int128.MaxValue, 3) * 5);
    }

    [Theory]
    [InlineData(532, 10, 3, "53.200")]
    [InlineData(531999, 10000, 3, "53.199")]
    [InlineData(531999, 10000, 2, "53.19")]
    [InlineData(531999, 10000, 1, "53.1")]
    [InlineData(1192, 60, 1, "19.8")] // 19.8667
    [InlineData(1192, 60, 2, "19.86")]
    [InlineData(1192, 60, 3, "19.866")]
    [InlineData(5999, 1000, 1, "5.9")]
    [InlineData(59999999, 1000000, 3, "59.999")]
    [InlineData(60, 1, 3, "1:00.000")]
    [InlineData(37230045, 10000, 3, "1:02:03.004")]
    [InlineData(0, 1, 2, "0.00")]
    [InlineData(-15, 10, 3, "-1.500")]
    [InlineData(75, 1, 0, "1:15")]
    public void Times_are_cut_off_not_rounded(long n, long d, int decimals, string text) => Assert.Equal(text, TimeText.Format(R(n, d), decimals));

    [Fact]
    public void Gaps_add_up_with_the_times_on_the_screen()
    {
        var fast = R(532006, 10000); // 53.2006, shown as 53.200
        var slow = R(541002, 10000); // 54.1002, shown as 54.100
        Assert.Equal("+0.900", TimeText.FormatGap(slow, fast));
        Assert.Equal("+0.000", TimeText.FormatGap(fast, fast));

        // 0.7 and 0.8667 are 0.1667 apart, but 0.86 and 0.70 are 0.16 and 0.8 and 0.7 are 0.1.
        Assert.Equal(["+0.1", "+0.16", "+0.166"], Enumerable.Range(1, 3).Select(d => TimeText.FormatGap(R(52, 60), R(42, 60), d)));
        Assert.Equal("+1:00.0", TimeText.FormatGap(R(1009, 10), R(409, 10), 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_time_less_its_gap_is_the_fastest_time_at_every_precision(int decimals)
    {
        for (int fast = 1; fast < 4000; fast += 37)
        {
            for (int more = 0; more < 300; more += 7)
            {
                var (a, b) = (new Rational(fast * 1001L, 60000), new Rational(fast + more, 50));
                if (b < a) continue;
                decimal Shown(string text) => decimal.Parse(text.Split(':')[^1], System.Globalization.CultureInfo.InvariantCulture) + (text.Contains(':') ? 60 * decimal.Parse(text.Split(':')[0]) : 0);
                Assert.Equal(Shown(TimeText.Format(b, decimals)), Shown(TimeText.Format(a, decimals)) + Shown(TimeText.FormatGap(b, a, decimals)[1..]));
            }
        }
    }

    [Theory]
    [InlineData("90", "90")]
    [InlineData("1:30.25", "361/4")]
    [InlineData("1:02:03", "3723")]
    [InlineData("1h2m3s", "3723")]
    [InlineData("90s", "90")]
    [InlineData("2m", "120")]
    [InlineData("", null)]
    [InlineData("1:2:3:4", null)]
    [InlineData("-5", null)]
    [InlineData("5m5m", null)]
    [InlineData("1.5:20", null)]
    [InlineData("abc", null)]
    public void Typed_times_are_read(string text, string? value)
    {
        Assert.Equal(value is not null, TimeText.TryParse(text, out var seconds));
        if (value is not null) Assert.Equal(value, seconds.ToString());
    }

    [Fact]
    public void Rounded_timestamps_do_not_hide_a_constant_rate_and_a_dropped_frame_does()
    {
        var millisecond = R(1, 1000);
        long[] Written(int count, Rational rate) => Enumerable.Range(0, count).Select(i => (i / rate / millisecond).Round()).ToArray();

        foreach (var rate in new[] { FrameRates.Fps60, FrameRates.Fps5994, FrameRates.Fps30, FrameRates.Fps2997, new Rational(24000, 1001) })
        {
            Assert.Equal(rate, FrameRates.Constant(Written(20_000, rate), millisecond));
        }

        var dropped = Written(2000, 60).ToList();
        dropped.RemoveAt(1000);
        Assert.Null(FrameRates.Constant(dropped, millisecond));
        Assert.Null(FrameRates.Constant([0, 256, 512, 768, 1280], R(1, 15360)));
        Assert.Equal(60, FrameRates.Constant([0, 256, 512, 768, 1024], R(1, 15360)));
        Assert.Equal(5987, FrameRates.Constant(Enumerable.Range(0, 500).Select(i => (long)i).ToArray(), R(1, 5987)));
    }

    [Fact]
    public void A_60_fps_file_in_milliseconds_is_timed_by_frames()
    {
        // 16.667 ms written as 17: by the timestamps, 100 frames from frame 1 would be 1.666.
        var source = Source("ms", R(1, 1000), Enumerable.Range(0, 600).Select(i => (R(i * 1000, 60)).Round()), 10_000, 60);
        var lane = new Lane { Parts = [source.NewPart() with { Segments = [new(source.PtsOf(1), source.PtsOf(61))] }] };
        Assert.Equal("1.000", TimeText.Format(LaneTiming.Of(lane, _ => source)!.Duration));
    }

    [Fact]
    public void Lanes_add_their_segments_up_exactly()
    {
        var a = Source("a", R(1, 15360), Enumerable.Range(0, 6000).Select(i => i * 256L), 6000 * 256, 60);
        var b = Source("b", R(1, 60000), Enumerable.Range(0, 6000).Select(i => i * 1001L), 6000 * 1001, FrameRates.Fps5994);
        var v = Source("v", R(1, 90000), [0, 1500, 3700, 4500, 9000], 10_500, null);
        Func<string, SourceInfo?> open = path => path switch { "a" => a, "b" => b, "v" => v, _ => null };

        var lane = new Lane
        {
            Parts =
            [
                a.NewPart() with { Segments = [new(a.PtsOf(60), a.PtsOf(120)), new(a.PtsOf(200), a.PtsOf(201))] },
                b.NewPart() with { Segments = [new(b.PtsOf(5990), b.End)] },
                v.NewPart() with { Segments = [new(1500, 4500), new(9000, v.End)] },
            ],
        };
        var timing = LaneTiming.Of(lane, open)!;
        Assert.Equal(R(61, 60) + R(10 * 1001, 60000) + R(3000, 90000) + R(1500, 90000), timing.Duration);
        Assert.Equal(60 + 1 + 10 + 2 + 1, timing.Frames);
        Assert.Equal(timing.Segments[2].Start, R(61, 60));

        // Each segment is on from its first due output frame, and the last one ends the lane.
        var schedule = new LaneSchedule(timing, 60);
        Assert.Equal(200, schedule.At(60).Frame);
        Assert.Equal(5990, schedule.At(61).Frame);

        // 74.01 output frames: the last file has a variable rate, whose timestamps may be a
        // millisecond late, so frame 74 is already past the end and not one more frame of it.
        Assert.Equal(74, schedule.EndFrame);

        Assert.Null(LaneTiming.Of(lane with { Parts = new(lane.Parts.Append(a.NewPart() with { Path = "gone" })) }, open));
    }

    [Fact]
    public void The_copied_retime_can_be_checked_by_hand()
    {
        var a = Source("run.mp4", R(1, 60), Enumerable.Range(0, 6000).Select(i => (long)i), 6000, 60);
        var v = Source("v.mkv", R(1, 1000), [0, 20, 33], 50, null);
        Assert.Equal("Bob 100%: 1.500\n  run.mp4: start 2.000 (frame 120), end 3.500 (frame 210), 90 frames, 60 fps",
            RetimeNote.Write("Bob 100%", LaneTiming.Of([(a, 120, 210)])));
        Assert.Equal("Bob: 1.030\n  run.mp4: start 2.000 (frame 120), end 3.000 (frame 180), 60 frames, 60 fps = 1.000\n"
                     + "  v.mkv: start 0.020 (frame 1), end 0.050 (end of video), 2 frames, variable frame rate, by timestamps = 0.030",
            RetimeNote.Write("Bob", LaneTiming.Of([(a, 120, 180), (v, 1, 3)])));
    }

    [Fact]
    public void Export_rates_follow_the_sources()
    {
        Assert.Equal(FrameRates.Fps60, FrameRates.ForExport([30, 60, FrameRates.Fps5994]));
        Assert.Equal(FrameRates.Fps5994, FrameRates.ForExport([30, FrameRates.Fps5994]));
        Assert.Equal(FrameRates.Fps60, FrameRates.ForExport([30]));
        Assert.Equal(FrameRates.Fps5994, FrameRates.ForExport([FrameRates.Fps2997]));
        Assert.Equal(50, FrameRates.ForExport([25, 50]));
        Assert.Equal(FrameRates.Fps60, FrameRates.ForExport([144]));
    }
}
