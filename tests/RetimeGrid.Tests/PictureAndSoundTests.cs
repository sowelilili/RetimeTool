using RetimeGrid.Core.Export;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Model;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.Tests;

/// <summary>What ends up where in a cell, in which colour, and what is heard when.</summary>
public sealed class PictureAndSoundTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("retimegrid-picture-").FullName;

    /// <summary>
    /// A 640x360 picture of 8x4 tiles, each a grey of its own: column c of row r is 24 + 6 * (8r + c).
    /// Reading a grey back says which tile it is.
    /// </summary>
    private string Tiles()
    {
        string path = Path.Combine(_folder, "tiles.mp4");
        if (File.Exists(path)) return path;
        TestMedia.Run($"-v error -y -f rawvideo -pix_fmt gray -s 640x360 -framerate 60 -i pipe:0 -c:v libx264 -qp 4 -pix_fmt yuv420p \"{path}\"", stream =>
        {
            var picture = new byte[640 * 360];
            for (int y = 0; y < 360; y++)
            {
                for (int x = 0; x < 640; x++) picture[y * 640 + x] = Tile(x / 80, y / 90);
            }

            for (int n = 0; n < 30; n++) stream.Write(picture);
        });
        return path;
    }

    private static byte Tile(int column, int row) => (byte)(24 + 6 * (8 * row + column));

    /// <summary>The same grey in the output: 0 to 255 becomes video's 16 to 235.</summary>
    private static int Grey(int column, int row) => 16 + Tile(column, row) * 219 / 255;

    private SourceInfo Export(Lane[] lanes, ExportSettings settings, out RenderPlan plan)
    {
        plan = RenderPlan.Create(Grid.Project(settings, lanes), Grid.Open);
        string path = Path.Combine(_folder, Guid.NewGuid() + ".mp4");
        new Exporter(Encoders.FindFfmpeg(null)!, Path.Combine(_folder, "work")) { Decode = DecodeMode.SoftwareOnly }.Run(plan, path, false);
        return MediaProbe.Open(path);
    }

    [Theory]
    [InlineData(2, 0.25, 0.5)] // the middle of the left half
    [InlineData(4, 0.5625, 0.375)] // one tile's middle
    [InlineData(3.2, 0.9, 0.95)] // held at the bottom right corner
    [InlineData(1, 0.1, 0.9)] // nothing to move when the whole picture fits
    public void A_crop_of_an_old_project_puts_the_same_region_in_the_cell(double zoom, double centerX, double centerY)
    {
        var settings = Grid.Settings with { Height = 720, Timer = false, Labels = false };
        var whole = new Lane { Label = "whole", Parts = [Grid.Open(Tiles()).NewPart()] };
        var cropped = whole with { Crop = CropBox.FromZoom(zoom, centerX, centerY) };
        var made = Export([whole, cropped, cropped, cropped], settings, out var plan);

        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        using var frame = decoder.DecodeOne(3)!;

        // The cells are 640x360, the picture's own size, so the visible part is 1/zoom of it.
        double left = Math.Clamp(centerX - 0.5 / zoom, 0, 1 - 1 / zoom), top = Math.Clamp(centerY - 0.5 / zoom, 0, 1 - 1 / zoom);
        for (int index = 0; index < 4; index++)
        {
            var cell = plan.Layout.Cells[index];
            var (l, t, size) = index == 0 ? (0, 0, 1.0) : (left, top, 1 / zoom);
            int compared = 0;
            for (int y = 10; y < cell.Height - 10; y += 14)
            {
                for (int x = 10; x < cell.Width - 10; x += 14)
                {
                    double sourceX = (l + size * (x + 0.5) / cell.Width) * 8, sourceY = (t + size * (y + 0.5) / cell.Height) * 4;

                    // Edges between tiles are blurred by the scaling and by the encoder.
                    double margin = 0.06;
                    if (sourceX % 1 < margin || sourceX % 1 > 1 - margin || sourceY % 1 < margin || sourceY % 1 > 1 - margin) continue;
                    Assert.InRange(TestMedia.Shade(frame, cell.X + x, cell.Y + y), Grey((int)sourceX, (int)sourceY) - 2, Grey((int)sourceX, (int)sourceY) + 2);
                    compared++;
                }
            }

            Assert.True(compared > 500);
        }
    }

    /// <summary>
    /// The wanted part of the tiles on 640x360 cells: every tile is where, and as large as, the one
    /// scale for both directions puts it, and all the rest of the cell is black.
    /// </summary>
    [Theory]
    [InlineData(160, 0, 320, 360, 1)] // tall: two tiles by four, at its own size
    [InlineData(80, 90, 560, 180, 1)] // wide: six by one, enlarged to the cell's width
    [InlineData(560, 270, 640, 360, 1)] // one tile in the corner
    [InlineData(160, 0, 320, 360, 2)] // pixels twice as wide as high
    public void A_crop_of_any_shape_is_fitted_whole_and_never_stretched(int left, int top, int right, int bottom, int aspect)
    {
        string path = Tiles();
        if (aspect != 1)
        {
            path = Path.Combine(_folder, "wide.mp4");
            TestMedia.Run($"-v error -y -i \"{Tiles()}\" -c copy -aspect {640 * aspect}:360 \"{path}\"");
            Assert.Equal(aspect, Grid.Open(path).PixelAspect, 6);
        }

        var settings = Grid.Settings with { Height = 720, Timer = false, Labels = false };
        var lane = new Lane { Label = "a", Parts = [Grid.Open(path).NewPart()], Crop = new CropBox(left / 640.0, top / 360.0, right / 640.0, bottom / 360.0) };
        var made = Export([lane, lane, lane], settings, out var plan);
        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        using var frame = decoder.DecodeOne(3)!;

        double w = (right - left) * aspect, h = bottom - top, scale = Math.Min(640 / w, 360 / h);
        double x0 = (640 - w * scale) / 2, y0 = (360 - h * scale) / 2;
        int inside = 0, outside = 0;
        foreach (var cell in plan.Layout.Cells)
        {
            for (int y = 5; y < 356; y += 6)
            {
                for (int x = 5; x < 636; x += 6)
                {
                    int shade = TestMedia.Shade(frame, cell.X + x, cell.Y + y);
                    if (x < x0 - 6 || x > 640 - x0 + 6 || y < y0 - 6 || y > 360 - y0 + 6)
                    {
                        Assert.InRange(shade, 14, 18);
                        outside++;
                        continue;
                    }

                    double sourceX = (left + (x + 0.5 - x0) / scale / aspect) / 80, sourceY = (top + (y + 0.5 - y0) / scale) / 90;
                    if (sourceX * 80 < left + 5 || sourceX * 80 > right - 5 || sourceY * 90 < top + 5 || sourceY * 90 > bottom - 5) continue;
                    if (sourceX % 1 is < 0.07 or > 0.93 || sourceY % 1 is < 0.07 or > 0.93) continue;
                    Assert.InRange(shade, Grey((int)sourceX, (int)sourceY) - 2, Grey((int)sourceX, (int)sourceY) + 2);
                    inside++;
                }
            }
        }

        Assert.True(inside > 1000, $"{inside} inside");
        Assert.True(outside > (w * scale > 600 && h * scale > 340 ? -1 : 1000), $"{outside} outside");
    }

    /// <summary>
    /// The renderer's own frame, before any encoder: beside a picture narrower than its cell every
    /// single pixel is black. The scaler writes in blocks, and used to run over by a few.
    /// </summary>
    [Theory]
    [InlineData(700, 1240, 0, 1080)]
    [InlineData(0, 1366, 0, 1080)]
    [InlineData(100, 1062, 0, 1080)]
    [InlineData(0, 1920, 300, 834)]
    public unsafe void Nothing_is_drawn_beside_the_picture(int left, int right, int top, int bottom)
    {
        string path = Path.Combine(_folder, "white.mp4");
        TestMedia.Run($"-v error -y -f lavfi -i color=white:s=1920x1080:r=60:d=0.2 -c:v libx264 -qp 10 -pix_fmt yuv420p \"{path}\"");
        var lane = new Lane { Label = "a", Parts = [Grid.Open(path).NewPart()], Crop = new CropBox(left / 1920.0, top / 1080.0, right / 1920.0, bottom / 1080.0) };
        foreach (int height in new[] { 720, 1080, 1440 })
        {
            var plan = RenderPlan.Create(Grid.Project(Grid.Settings with { Height = height, Timer = false, Labels = false }, lane, lane, lane), Grid.Open);
            using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly);
            using var canvas = new Canvas(plan.Layout.Width, plan.Layout.Height);
            renderer.Next(canvas);
            foreach (var cell in plan.Layout.Cells)
            {
                var place = PicturePlacement.For(1920, 1080, cell.Width, cell.Height, lane.Crop);
                for (int y = 0; y < cell.Height; y++)
                {
                    for (int x = 0; x < cell.Width; x++)
                    {
                        bool beside = x < place.X - 2 || x >= place.X + place.Width + 2 || y < place.Y - 2 || y >= place.Y + place.Height + 2;
                        bool within = x >= place.X + 2 && x < place.X + place.Width - 2 && y >= place.Y + 2 && y < place.Y + place.Height - 2;
                        int shade = canvas.Y[(cell.Y + y) * canvas.Width + cell.X + x];
                        if (beside ? shade != 16 : within && shade < 230) Assert.Fail($"{shade} at {x},{y} of a {cell.Width}x{cell.Height} cell, picture {place}");
                        if (beside) Assert.Equal((128, 128), (canvas.U[(cell.Y + y) / 2 * (canvas.Width / 2) + (cell.X + x) / 2], canvas.V[(cell.Y + y) / 2 * (canvas.Width / 2) + (cell.X + x) / 2]));
                    }
                }
            }
        }
    }

    [Fact]
    public void The_whole_picture_is_fitted_into_a_tall_cell_with_black_around_it()
    {
        var lane = new Lane { Label = "a", Parts = [Grid.Open(Tiles()).NewPart()] };
        var made = Export([lane, lane], Grid.Settings with { Height = 720, Timer = false, Labels = false }, out _);
        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        using var frame = decoder.DecodeOne(3)!;

        // Two cells of 640x720: 180 lines of black, 360 of picture, 180 of black.
        Assert.InRange(TestMedia.Shade(frame, 320, 170), 14, 18);
        Assert.InRange(TestMedia.Shade(frame, 40, 190), Grey(0, 0) - 2, Grey(0, 0) + 2);
        Assert.InRange(TestMedia.Shade(frame, 600, 530), Grey(7, 3) - 2, Grey(7, 3) + 2);
        Assert.InRange(TestMedia.Shade(frame, 320, 550), 14, 18);

        var trimmed = GridLayout.For(2, GridArrangement.Auto, 1080, trim: true);
        Assert.Equal((1920, 540), (trimmed.Width, trimmed.Height));
        Assert.Equal((960, 1080), GridLayout.For(2, GridArrangement.Stacked, 1080, trim: true) is var tall ? (tall.Width, tall.Height) : default);
        Assert.Equal([new Box(0, 0, 960, 540), new Box(960, 0, 960, 540), new Box(0, 540, 960, 540)], GridLayout.For(3, GridArrangement.Auto, 1080, false).Cells);
    }

    [Theory]
    [InlineData("bt709", "tv", "yuv420p")]
    [InlineData("smpte170m", "tv", "yuv420p")]
    [InlineData("bt709", "pc", "yuv420p")]
    [InlineData("bt709", "tv", "yuv420p10le")]
    [InlineData("smpte170m", "tv", "yuv444p")]
    public unsafe void Colours_come_out_the_same_whatever_the_source_wrote_them_in(string matrix, string range, string pixels)
    {
        // Orange, (230, 120, 40), which every one of these writes with other numbers.
        string path = Path.Combine(_folder, $"{matrix}{range}{pixels}.mp4");
        TestMedia.Run($"-v error -y -f lavfi -i color=0xE67828:s=640x360:r=60:d=0.5,format=gbrp,scale=out_color_matrix={matrix}:out_range={range},format={pixels} -c:v libx264 -qp 4 -colorspace {matrix} -color_range {range} \"{path}\"");
        var made = Export([new Lane { Label = "a", Parts = [Grid.Open(path).NewPart()] }], Grid.Settings with { Timer = false, Labels = false }, out _);
        Assert.Equal(ColourMatrix.Bt709, made.Matrix);

        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        using var frame = decoder.DecodeOne(2)!;
        Assert.Equal(PixelLayout.I420, frame.Layout);
        double y = frame.Plane(0)[90 * frame.StrideOf(0) + 160], u = frame.Plane(1)[45 * frame.StrideOf(1) + 80], v = frame.Plane(2)[45 * frame.StrideOf(2) + 80];
        double luma = 1.1644 * (y - 16);
        Assert.InRange(luma + 1.7927 * (v - 128), 226, 234);
        Assert.InRange(luma - 0.2132 * (u - 128) - 0.5329 * (v - 128), 116, 124);
        Assert.InRange(luma + 2.1124 * (u - 128), 34, 46);
    }

    [Fact]
    public void Sound_starts_and_stops_with_its_pictures()
    {
        // A tone from exactly 2 s on, in a file whose clock starts at 3 s and has its sound at 44.1 kHz.
        string path = Path.Combine(_folder, "tone.ts");
        TestMedia.Run($"-v error -y -f lavfi -i color=gray:s=320x180:r=60:d=5 -f lavfi -i aevalsrc='if(gte(t\\,2)\\,0.5*sin(2*PI*1000*t)\\,0)':s=44100:d=5 -c:v libx264 -preset ultrafast -c:a aac -b:a 192k -output_ts_offset 3 \"{path}\"");
        var source = Grid.Open(path);
        Assert.True(source.HasAudio);

        // 0.5 s from the quiet part, a jump, then 0.75 s with the tone starting 0.25 s in.
        Lane lane = new()
        {
            Label = "a",
            Parts = [source.NewPart() with { Segments = [new(source.PtsOf(30), source.PtsOf(60)), new(source.PtsOf(105), source.PtsOf(150))] }],
        };
        var plan = RenderPlan.Create(Grid.Project(Grid.Settings with { Audio = AudioChoice.Mix }, lane), Grid.Open);
        using var mixer = new AudioMixer(plan);
        var sound = new float[2 * AudioReader.Rate * 2];
        mixer.Read(0, sound);

        double Loudness(double from, double until) =>
            Enumerable.Range((int)(from * 48000), (int)((until - from) * 48000)).Max(i => Math.Abs(sound[2 * i]));

        Assert.True(Loudness(0, 0.745) < 0.05, "heard before the tone");
        Assert.True(Loudness(0.755, 0.8) > 0.3, "not heard when the tone starts");
        Assert.True(Loudness(1.2, 1.249) > 0.3, "not heard to the end");
        Assert.True(Loudness(1.2501, 2) == 0, "heard after the end");

        // Read from the middle, as a preview does, it is the same sound.
        var again = new float[4800 * 2];
        mixer.Read(40000, again);
        for (int i = 0; i < again.Length; i++) Assert.InRange(again[i], sound[40000 * 2 + i] - 0.02f, sound[40000 * 2 + i] + 0.02f);

        var made = Export([lane], Grid.Settings with { Audio = AudioChoice.Mix }, out _);
        Assert.True(made.HasAudio);
        Assert.Equal(75 + 60, made.FrameCount);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
