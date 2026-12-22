using RetimeTool.App;
using RetimeTool.App.Panels;
using RetimeTool.Core.Playback;

namespace RetimeTool.Tests;

/// <summary>The arithmetic and the words of the window, without one.</summary>
public sealed class WindowTests
{
    [Theory]
    [InlineData(1, 1280, 800, 1)]
    [InlineData(1.25, 1600, 1000, 1.25)]
    [InlineData(1.5, 1920, 1200, 1.5)]
    [InlineData(2, 2560, 1600, 2)]
    [InlineData(1.1, 1280, 800, 1.1)]
    [InlineData(1.5, 1350, 900, 1.5)] // just the smallest window
    [InlineData(1.5, 1280, 800, 1.25)] // moved over from a display at 100%
    [InlineData(2, 1366, 728, 1)] // no room for more than this
    [InlineData(1.75, 1100, 760, 1)]
    [InlineData(0, 1280, 800, 1)]
    [InlineData(float.NaN, 1280, 800, 1)]
    public void The_scale_is_the_displays_unless_the_window_is_too_small(float display, int width, int height, float scale)
    {
        Assert.Equal(scale, UiScale.For(display, width, height), 3);
        if (scale > 1) Assert.True(UiScale.Points(width, scale) >= 899.9f && UiScale.Points(height, scale) >= 599.9f);
    }

    [Theory]
    [InlineData(1, 1920, 1032, 1280, 800, 900, 600)]
    [InlineData(1.25, 2560, 1400, 1600, 1000, 1125, 750)]
    [InlineData(1.5, 1920, 1008, 1920, 1008, 1350, 900)] // 1280x800 points would not fit
    [InlineData(2, 3840, 2080, 2560, 1600, 1800, 1200)]
    [InlineData(1, 1280, 560, 1280, 560, 900, 560)] // never larger than the screen
    public void A_new_window_has_its_size_in_points(float scale, int across, int down, int width, int height, int leastWidth, int leastHeight)
    {
        var monitor = new WindowGeometry.Area(0, 0, across, down, scale);
        Assert.Equal((width, height), WindowGeometry.Size(null, null, monitor));
        Assert.Equal((leastWidth, leastHeight), WindowGeometry.Minimum(monitor));
        Assert.Equal((leastWidth, leastHeight), WindowGeometry.Size(10, 10, monitor));
    }

    [Fact]
    public void A_saved_window_comes_back_in_pixels_on_the_monitor_it_was_on()
    {
        WindowGeometry.Area[] monitors = [new(0, 0, 1920, 1032), new(1920, 0, 2560, 1400, 1.5f)];
        Assert.Equal((1500, 950, 2000, 40), WindowGeometry.Restore(1500, 950, 2000, 40, monitors));
        Assert.Equal((1280, 800, (int?)null, (int?)null), WindowGeometry.Restore(null, null, -5000, 0, monitors));
    }

    [Fact]
    public void The_step_buttons_go_before_the_words_of_the_timing_buttons()
    {
        // As wide as the review measured them.
        static float Need(ButtonRow row) => row switch
        {
            { Seconds: true } => 604, { Tens: true } => 540, { SetWords: true } => 464, { Ends: true } => 420, _ => 356,
        };
        Assert.Equal(new ButtonRow(true, true, true, true), ButtonRow.For(612, Need));
        Assert.Equal(new ButtonRow(false, true, true, true), ButtonRow.For(549, Need));
        Assert.Equal(new ButtonRow(false, false, true, true), ButtonRow.For(472, Need));
        Assert.Equal(new ButtonRow(false, false, false, true), ButtonRow.For(422, Need));
        Assert.Equal(new ButtonRow(false, false, false, false), ButtonRow.For(359, Need));
        Assert.Equal(ButtonRow.Choices[^1], ButtonRow.For(10, Need));
    }

    [Fact]
    public void The_export_button_tells_a_failure_from_a_success()
    {
        Assert.Equal("Export...", Labels.Export(null, ended: false, null));
        Assert.Equal("Exporting 42%", Labels.Export(0.42, ended: false, null));
        Assert.Equal("Export done", Labels.Export(null, ended: true, null));
        Assert.Equal("Export failed", Labels.Export(null, ended: true, "disk full"));
    }

    [Fact]
    public void Frames_outside_the_run_are_not_called_cut()
    {
        Assert.Equal(["Before start", "Cut", "After end", null],
            new[] { FrameState.BeforeStart, FrameState.Cut, FrameState.AfterEnd, FrameState.Kept }.Select(Labels.Uncounted));
        Assert.Equal(["Reset start", "Restore this cut", "Reset end"],
            new[] { FrameState.BeforeStart, FrameState.Cut, FrameState.AfterEnd }.Select(Labels.Restore));
        Assert.Equal(["5 s", "1:05", "1:02:03"], new[] { 5L, 65, 3723 }.Select(Labels.Span));
    }
}
