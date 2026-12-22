using RetimeTool.Core.Export;
using RetimeTool.Core.Model;

namespace RetimeTool.Tests;

/// <summary>The crop box's arithmetic, on a picture of 1920x1080.</summary>
public sealed class CropTests
{
    private static readonly CropEdit Edit = new(1920, 1080);

    private static CropBox Box(double left, double top, double right, double bottom) => new(left / 1920, top / 1080, right / 1920, bottom / 1080);

    private static readonly CropBox Start = Box(400, 200, 1000, 800);

    private static void Same(double left, double top, double right, double bottom, CropBox box) =>
        Assert.Equal((left, top, right, bottom), Edit.Pixels(box));

    [Theory]
    [InlineData(-1, -1, 300, 100, 300, 100, 1000, 800)]
    [InlineData(1, -1, 1100, 100, 400, 100, 1100, 800)]
    [InlineData(-1, 1, 300, 900, 300, 200, 1000, 900)]
    [InlineData(1, 1, 1100.4, 899.6, 400, 200, 1100, 900)]
    [InlineData(-1, 0, 300, 5, 300, 200, 1000, 800)]
    [InlineData(1, 0, 1100, 5, 400, 200, 1100, 800)]
    [InlineData(0, -1, 5, 100, 400, 100, 1000, 800)]
    [InlineData(0, 1, 5, 900, 400, 200, 1000, 900)]
    [InlineData(1, 1, 9999, 9999, 400, 200, 1920, 1080)] // held in the picture
    [InlineData(-1, -1, -50, -50, 0, 0, 1000, 800)]
    [InlineData(1, 1, 0, 0, 400, 200, 416, 216)] // past the other corner
    [InlineData(-1, 0, 1900, 0, 984, 200, 1000, 800)]
    [InlineData(1, 1, 1915, 1076, 400, 200, 1920, 1080)] // close to the border is on it
    [InlineData(-1, -1, 6, 4, 0, 0, 1000, 800)]
    public void Each_handle_moves_its_own_edges(int x, int y, double toX, double toY, double left, double top, double right, double bottom) =>
        Same(left, top, right, bottom, Edit.Resize(Start, x, y, toX, toY, null, snap: 8));

    [Fact]
    public void A_fixed_shape_is_kept_by_every_handle()
    {
        foreach (double ratio in new[] { 1, 16.0 / 9, 4.0 / 3, 0.4 })
        {
            var start = Edit.Reshape(Start, ratio);
            var random = new Random(3);
            for (int i = 0; i < 400; i++)
            {
                int x = random.Next(-1, 2), y = random.Next(-1, 2);
                if ((x, y) == (0, 0)) continue;
                var before = Edit.Pixels(start);
                var after = Edit.Pixels(Edit.Resize(start, x, y, random.Next(-200, 2100), random.Next(-200, 1300), ratio, 8));
                double w = after.Right - after.Left, h = after.Bottom - after.Top;
                Assert.True(Math.Abs(w - h * ratio) <= Math.Max(1, ratio), $"{w}x{h} for {ratio}");
                Assert.True(after.Left >= 0 && after.Top >= 0 && after.Right <= 1920 && after.Bottom <= 1080);
                Assert.True(w >= 15.9 && h >= 15.9);

                // The far side stands still.
                if (x > 0) Assert.Equal(before.Left, after.Left);
                if (x < 0) Assert.Equal(before.Right, after.Right);
                if (y > 0) Assert.Equal(before.Top, after.Top);
                if (y < 0) Assert.Equal(before.Bottom, after.Bottom);
            }
        }

        Same(400, 200, 700, 500, Edit.Resize(Start, 1, 1, 650, 500, 1));
        Same(0, 50, 1920, 1030, Edit.Resize(Box(0, 50, 1920, 1030), 1, 0, 1920, 0, 1920 / 980.0));
    }

    [Fact]
    public void Moving_keeps_the_size_and_stops_at_the_border()
    {
        Same(410, 170, 1010, 770, Edit.Move(Start, 10, -30));
        Same(0, 0, 600, 600, Edit.Move(Start, -5000, -5000));
        Same(1320, 480, 1920, 1080, Edit.Move(Start, 5000, 5000));
        Same(0, 480, 600, 1080, Edit.Move(Start, -395, 275, snap: 8));
        Same(1, 200, 601, 800, Edit.Move(Start, -399, 0));
    }

    [Fact]
    public void The_wheel_grows_and_shrinks_around_the_cursor()
    {
        Same(460, 260, 940, 740, Edit.Zoom(Start, 0.8, 700, 500, null));
        Same(400, 200, 880, 680, Edit.Zoom(Start, 0.8, 400, 200, null));
        Assert.True(Edit.Zoom(Start, 100, 700, 500, null).IsWhole);
        var (left, top, right, bottom) = Edit.Pixels(Edit.Zoom(Start, 0.0001, 700, 500, null));
        Assert.Equal((16, 16), (right - left, bottom - top));

        // A thin box stops when its short side is at the smallest, still in its shape.
        (left, top, right, bottom) = Edit.Pixels(Edit.Zoom(Box(0, 0, 640, 32), 0.1, 0, 0, null));
        Assert.Equal((320, 16), (right - left, bottom - top));
(left, top, right, bottom) = Edit.Pixels(Edit.Zoom(Start, 100, 700, 500, 1));
        Assert.Equal((1080, 1080), (right - left, bottom - top));
    }

    [Fact]
    public void A_box_changes_shape_in_place()
    {
        Same(420, 0, 1500, 1080, Edit.Reshape(CropBox.Whole, 1));
        Same(240, 0, 1680, 1080, Edit.Reshape(CropBox.Whole, 4.0 / 3));
        Assert.True(Edit.Reshape(CropBox.Whole, 16.0 / 9).IsWhole);
        Same(400, 200, 1000, 800, Edit.Reshape(Start, 1));
    }

    [Theory]
    [InlineData(600, 0, 1000, 1080, 1, 960, 540, 380, 0, 200, 540)] // tall in a wide cell
    [InlineData(0, 300, 1920, 780, 1, 960, 540, 0, 150, 960, 240)] // wide in a wide cell
    [InlineData(0, 300, 1920, 780, 1, 960, 1080, 0, 420, 960, 240)] // and in a tall one
    [InlineData(600, 0, 1000, 1080, 2, 960, 540, 280, 0, 400, 540)] // pixels twice as wide as high
    [InlineData(480, 270, 1440, 810, 1, 960, 540, 0, 0, 960, 540)] // the old kind fills its cell
    public void A_crop_is_fitted_whole_and_centred(double left, double top, double right, double bottom, double aspect, double cellWidth, double cellHeight, double x, double y, double w, double h)
    {
        var place = PicturePlacement.For(1920 * aspect, 1080, cellWidth, cellHeight, Box(left, top, right, bottom));
        Assert.Equal(x, place.X, 6);
        Assert.Equal(y, place.Y, 6);
        Assert.Equal(w, place.Width, 6);
        Assert.Equal(h, place.Height, 6);
        Assert.Equal(left / 1920, place.SourceX, 9);
        Assert.Equal((bottom - top) / 1080, place.SourceHeight, 9);
    }
}
