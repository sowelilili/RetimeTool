using System.Diagnostics;
using RetimeGrid.Core.Media;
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
}
