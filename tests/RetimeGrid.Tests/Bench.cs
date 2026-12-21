using System.Diagnostics;
using RetimeGrid.Core.Export;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Model;
using RetimeGrid.Core.Playback;
using Xunit.Abstractions;

namespace RetimeGrid.Tests;

/// <summary>Measurements on a real recording; runs only when RETIMEGRID_BENCH names one.</summary>
public sealed class Bench(ITestOutputHelper output)
{
    [Fact]
    public void Decoder_speed()
    {
        if (Environment.GetEnvironmentVariable("RETIMEGRID_BENCH") is not { Length: > 0 } path) return;

        var watch = Stopwatch.StartNew();
        var source = MediaProbe.Open(path);
        output.WriteLine($"probe {watch.ElapsedMilliseconds} ms: {source.Width}x{source.Height} {source.Codec} {source.FrameCount} frames at {source.Rate}, variable {source.IsVariable}, {source.KeyFrames.Count} keys, first gaps {string.Join(",", source.KeyFrames.Take(5))}");

        foreach (var (mode, threads) in new[] { (DecodeMode.HardwareFirst, 0), (DecodeMode.SoftwareOnly, 3), (DecodeMode.SoftwareOnly, 4), (DecodeMode.SoftwareOnly, 6), (DecodeMode.SoftwareOnly, 8), (DecodeMode.SoftwareOnly, 12) })
        {
            watch.Restart();
            using var decoder = new VideoDecoder(source, mode, threads);
            output.WriteLine($"-- {mode} {threads}: hardware {decoder.IsHardware}, open {watch.ElapsedMilliseconds} ms");

            int start = source.FrameCount / 2;
            watch.Restart();
            decoder.DecodeOne(start)!.Dispose();
            output.WriteLine($"   first seek {watch.Elapsed.TotalMilliseconds:0.0} ms");

            watch.Restart();
            int count = 600;
            decoder.Decode(start + 1, start + count, f => f.Dispose());
            output.WriteLine($"   sequential {count / watch.Elapsed.TotalSeconds:0} fps with readback");

            int key = source.KeyFrameFor(start + 2000);
            var times = new List<double>();
            for (int i = 0; i < 8; i++)
            {
                watch.Restart();
                decoder.DecodeOne(source.KeyFrameFor(start - i * 700))!.Dispose();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            output.WriteLine($"   seek to a key frame: {string.Join(" ", times.Select(t => t.ToString("0.0")))} ms");
            decoder.DecodeOne(100)!.Dispose();
            watch.Restart();
            decoder.DecodeOne(key + 59)!.Dispose();
            output.WriteLine($"   seek to key + 59: {watch.Elapsed.TotalMilliseconds:0.0} ms");
        }
    }

    [Theory]
    [InlineData(DecodeMode.HardwareFirst)]
    [InlineData(DecodeMode.SoftwareOnly)]
    public void Preview_latency(DecodeMode mode)
    {
        if (Environment.GetEnvironmentVariable("RETIMEGRID_BENCH") is not { Length: > 0 } path) return;
        var source = MediaProbe.Open(path);
        using var server = new FrameServer(source, mode);

        (double Any, double Exact) Wait(int frame)
        {
            var watch = Stopwatch.StartNew();
            server.Request(frame);
            double any = -1;
            while (true)
            {
                using var picture = server.Get(out bool exact);
                if (picture is not null && any < 0 && Math.Abs(picture.Index - frame) < 120) any = watch.Elapsed.TotalMilliseconds;
                if (exact) return (any, watch.Elapsed.TotalMilliseconds);
                Thread.SpinWait(200);
            }
        }

        Wait(100);
        var random = new Random(1);
        var jumps = Enumerable.Range(0, 30).Select(_ =>
        {
            Thread.Sleep(120);
            return Wait(random.Next(source.FrameCount));
        }).ToList();
        output.WriteLine($"{mode}: random jump: first picture median {jumps.Select(j => j.Any).Order().ElementAt(15):0} ms, exact median {jumps.Select(j => j.Exact).Order().ElementAt(15):0} ms, worst {jumps.Max(j => j.Exact):0} ms");

        foreach (int direction in new[] { 1, -1 })
        {
            int at = source.FrameCount / 2;
            Wait(at);
            Wait(at += direction);
            Thread.Sleep(400);
            var steps = new List<double>();
            for (int i = 0; i < 300; i++)
            {
                at += direction;
                steps.Add(Wait(at).Exact);
                Thread.Sleep(33);
            }

            steps.Sort();
            output.WriteLine($"{mode}: holding {(direction > 0 ? "Right" : "Left")} at 30 steps a second: median {steps[150]:0.00} ms, 99% {steps[296]:0.0} ms, worst {steps[299]:0.0} ms");
        }
    }

    /// <summary>Opens the real sound device, at volume zero, and compares its clock with the computer's.</summary>
    [Fact]
    public void Sound_clock()
    {
        if (Environment.GetEnvironmentVariable("RETIMEGRID_BENCH") is not { Length: > 0 } path) return;
        var source = MediaProbe.Open(path);
        var project = new Project().WithLane(0, new Lane { Parts = [source.NewPart()] });
        var mixer = new AudioMixer(RenderPlan.Create(project, _ => source));
        using var clock = new PlaybackClock(mixer) { Volume = 0 };
        var watch = Stopwatch.StartNew();
        while (clock.Elapsed == 0 && watch.Elapsed.TotalSeconds < 3) Thread.Sleep(1);
        output.WriteLine($"heard after {watch.ElapsedMilliseconds} ms");
        double begin = clock.Elapsed;
        watch.Restart();
        double last = begin;
        for (int i = 0; i < 8; i++)
        {
            Thread.Sleep(250);
            double now = clock.Elapsed;
            Assert.True(now >= last);
            last = now;
            output.WriteLine($"{watch.Elapsed.TotalSeconds:0.000} s by the watch, {now - begin:0.000} s heard");
        }
    }
}
