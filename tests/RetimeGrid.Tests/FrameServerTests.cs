using System.Diagnostics;
using RetimeGrid.Core.Media;
using Xunit.Abstractions;

namespace RetimeGrid.Tests;

public sealed class FrameServerTests(SharedMedia shared, ITestOutputHelper output) : IClassFixture<SharedMedia>
{
    private readonly TestMedia media = shared.Media;

    private static VideoFrame Exact(FrameServer server)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            Assert.Null(server.Error);
            if (server.Get(out bool exact) is { } frame)
            {
                if (exact) return frame;
                frame.Dispose();
            }

            Thread.Sleep(1);
        }

        throw new TimeoutException("The frame never came");
    }

    [Theory]
    [InlineData(240L << 20)]
    [InlineData(20L * 320 * 180 * 3 / 2)] // room for twenty pictures only
    public void The_playhead_always_ends_on_its_own_frame(long budget)
    {
        var source = Grid.Open(media.Hevc.Path);
        using var server = new FrameServer(source, DecodeMode.SoftwareOnly, budget);
        var random = new Random(5);
        int at = 0;
        for (int i = 0; i < 400; i++)
        {
            at = i switch
            {
                < 60 => at + 1,
                60 => 520,
                < 200 => at - 1,
                < 260 => at + (i % 3 == 0 ? -1 : 1),
                < 300 => at - 10,
                _ => i % 10 == 0 ? random.Next(700) : at + 1,
            };
            at = Math.Clamp(at, 0, source.FrameCount - 1);
            server.Request(at);
            using var frame = Exact(server);
            Assert.Equal((4, at), TestMedia.Read(frame));
        }
    }

    [Fact]
    public void Holding_left_through_a_long_group_finds_the_frames_ready()
    {
        var source = Grid.Open(media.Hevc.Path);
        using var server = new FrameServer(source, DecodeMode.SoftwareOnly);
        server.Request(490);
        Exact(server).Dispose();
        server.Request(489);
        Exact(server).Dispose();
        Thread.Sleep(300);

        int ready = 0;
        for (int at = 488; at > 260; at--)
        {
            server.Request(at);
            if (server.Has(at)) ready++;
            Exact(server).Dispose();
            Thread.Sleep(5);
        }

        output.WriteLine($"{ready} of 228 steps found their frame ready");
        Assert.True(ready > 220);
    }
}
