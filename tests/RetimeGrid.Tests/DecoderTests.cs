using RetimeGrid.Core.Media;
using RetimeGrid.Core.Timing;
using Xunit.Abstractions;

namespace RetimeGrid.Tests;

public sealed class DecoderTests(SharedMedia shared, ITestOutputHelper output) : IClassFixture<SharedMedia>
{
    private readonly TestMedia media = shared.Media;

    [Fact]
    public void Every_frame_is_listed_with_its_own_time()
    {
        foreach (var clip in media.All)
        {
            var source = MediaProbe.Open(clip.Path);
            output.WriteLine($"{clip.Name}: {source.FrameCount} frames, tb {source.TimeBase}, rate {source.Rate}, variable {source.IsVariable}, first {source.First}, keys {string.Join(",", source.KeyFrames)}");
            Assert.Equal(clip.Frames, source.FrameCount);
            Assert.Equal(clip.Rate, source.ConstantRate);
            Assert.Equal(clip.Rate is null, source.IsVariable);
            for (int n = 0; n < clip.Frames; n++) Assert.Equal(clip.Time(n), source.TimeOf(n));
        }

        Assert.True(MediaProbe.Open(media.Offset.Path).First > 0);
    }

    [Fact]
    public void The_end_of_the_video_is_the_end_of_its_last_frame()
    {
        Assert.Equal(new Rational(1300, 60), MediaProbe.Open(media.H264At60.Path).Duration);
        Assert.Equal(1300 / new Rational(60000, 1001), MediaProbe.Open(media.H264At5994.Path).Duration);
        Assert.Equal(new Rational(700, 60), MediaProbe.Open(media.Milliseconds.Path).Duration);
        var variable = MediaProbe.Open(media.Variable.Path);
        Assert.True(variable.Duration > variable.TimeOf(variable.FrameCount - 1));
    }

    [Theory]
    [InlineData(DecodeMode.HardwareFirst)]
    [InlineData(DecodeMode.SoftwareOnly)]
    public void Seeking_and_stepping_give_exactly_the_frame_asked_for(DecodeMode mode)
    {
        Parallel.ForEach(media.All, new ParallelOptions { MaxDegreeOfParallelism = mode == DecodeMode.HardwareFirst ? 2 : 7 }, clip =>
        {
            var source = MediaProbe.Open(clip.Path);
            using var decoder = new VideoDecoder(source, mode);
            lock (output) output.WriteLine($"{clip.Name}: hardware {decoder.IsHardware}");

            var random = new Random(clip.Id);
            int[] places = [0, clip.Frames - 1, 249, 250, 251, 248, 247, 1, 0,
                .. Enumerable.Range(0, mode == DecodeMode.SoftwareOnly ? 25 : 8).Select(_ => random.Next(clip.Frames))];
            foreach (int n in places) Check(decoder, clip, n);

            // Forwards and backwards over the join between two groups of pictures. Each step back is
            // a fresh seek here, which the card is slow to start on; the software run does more.
            for (int n = 235; n < 265; n++) Check(decoder, clip, n);
            for (int n = 254; n > (mode == DecodeMode.SoftwareOnly ? 230 : 247); n--) Check(decoder, clip, n);

            // A run in one go is each frame once, in order.
            var seen = new List<int>();
            decoder.Decode(240, 300, frame =>
            {
                Assert.Equal((clip.Id, frame.Index), TestMedia.Read(frame));
                seen.Add(frame.Index);
                frame.Dispose();
            });
            Assert.Equal(Enumerable.Range(240, 61), seen);
        });
    }

    private static void Check(VideoDecoder decoder, TestMedia.Clip clip, int n)
    {
        using var frame = decoder.DecodeOne(n);
        Assert.NotNull(frame);
        Assert.Equal((clip.Name, clip.Id, n, n), (clip.Name, TestMedia.Read(frame)!.Value.Id, TestMedia.Read(frame)!.Value.Number, frame.Index));
    }
}
