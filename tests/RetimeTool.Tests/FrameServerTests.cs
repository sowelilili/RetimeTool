using System.Diagnostics;
using RetimeTool.Core.Media;
using Xunit.Abstractions;

namespace RetimeTool.Tests;

[Collection(OnItsOwn.Name)]
public sealed class FrameServerTests(SharedMedia shared, ITestOutputHelper output) : IClassFixture<SharedMedia>
{
    private readonly TestMedia media = shared.Media;

    internal static VideoFrame Exact(FrameServer server)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(30))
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

    /// <summary>
    /// The playhead moved faster than anything can be decoded, both ways and all over: whatever is
    /// given is the picture it says it is, and the exact one only when it is that.
    /// </summary>
    [Fact]
    public void A_stand_in_never_passes_for_the_frame_that_was_asked_for()
    {
        var source = Grid.Open(media.Hevc.Path);
        using var server = new FrameServer(source, DecodeMode.SoftwareOnly, 40L * 320 * 180 * 3 / 2);
        var random = new Random(9);
        int given = 0;
        for (int i = 0; i < 1500; i++)
        {
            int at = i switch
            {
                < 300 => i * 2,
                < 600 => 600 - (i - 300) * 2,
                < 700 => (i - 600) * 6,
                < 800 => 600 - (i - 700) * 6,
                _ => i % 40 == 0 ? random.Next(700) : Math.Min(699, i % 40 * 3 + i / 8),
            };
            server.Request(at);
            using (var frame = server.Get(out bool exact))
            {
                if (frame is not null)
                {
                    given++;
                    Assert.Equal((4, frame.Index), TestMedia.Read(frame));
                    Assert.Equal(frame.Index == at, exact);
                }
            }

            Thread.Sleep(i % 4 == 0 ? 1 : 0);
            if (i % 250 != 249) continue;
            using var settled = Exact(server);
            Assert.Equal((4, at), TestMedia.Read(settled));
        }

        Assert.True(given > 1000);
    }

    [Fact]
    public void Holding_left_through_a_long_group_finds_the_frames_ready()
    {
        var source = Grid.Open(media.Hevc.Path);
        using var server = new FrameServer(source, DecodeMode.SoftwareOnly);

        // The pace is the machine's own: a step takes a fifteenth of what a whole group does.
        Exact(server).Dispose();
        var watch = Stopwatch.StartNew();
        server.Request(490);
        Exact(server).Dispose();
        var step = TimeSpan.FromMilliseconds(Math.Max(5, watch.Elapsed.TotalMilliseconds / 15));
        server.Request(489);
        Exact(server).Dispose();
        Thread.Sleep(60 * step);

        int ready = 0;
        for (int at = 488; at > 260; at--)
        {
            server.Request(at);
            if (server.Has(at)) ready++;
            Exact(server).Dispose();
            Thread.Sleep(step);
        }

        output.WriteLine($"{ready} of 228 steps found their frame ready");
        Assert.True(ready > 220);
    }
}
