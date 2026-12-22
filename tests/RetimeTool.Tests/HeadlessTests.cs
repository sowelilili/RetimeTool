using System.Diagnostics;
using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;

namespace RetimeTool.Tests;

/// <summary>The real program, started as from a terminal with a data folder of its own.</summary>
[Collection(OnItsOwn.Name)]
public sealed class HeadlessTests(SharedMedia shared) : IClassFixture<SharedMedia>, IDisposable
{
    private readonly TestMedia media = shared.Media;

    private readonly string _folder = Directory.CreateTempSubdirectory("retimetool-headless-").FullName;

    /// <summary>Milliseconds every frame of the window takes longer; null leaves it to the environment.</summary>
    private int? _frameDelay;

    private (int Code, string Output) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Built.Find("src/RetimeTool.App", "RetimeTool.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in (string[])["--data-dir", Path.Combine(_folder, "data"), .. arguments]) start.ArgumentList.Add(argument);
        if (_frameDelay is { } delay) start.Environment["RETIMETOOL_FRAME_DELAY"] = $"{delay}";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(150_000))
        {
            process.Kill();
            throw new TimeoutException("The program did not end");
        }

        return (process.ExitCode, output.Result + errors.Result);
    }

    [WindowFact]
    public void The_window_opens_loads_edits_and_closes()
    {
        string shot = Path.Combine(_folder, "shot.png");

        // On the picture the wheel steps: 60, back one, on ten, on one second. Then start here,
        // end two seconds later, and a crop that is entered, moved and left again.
        var (code, output) = Run("--exit-after", "2", "--size", "1280x800", "--at", "1", "--screenshot", shot,
            "--do", "wheel 500 300 1; wheel 500 300 -1 shift; wheel 500 300 -1 ctrl; key I; key ctrl+Right; key ctrl+Right; key O",
            "--open", media.H264At60.Path);
        Assert.True(code == 0, output);
        Assert.True(output.Contains("time=2.000 frames=120 place=249 exact=True"), output);
        Assert.True(output.Contains("notices=[]"), output);
        Assert.True(new FileInfo(shot).Length > 10_000);
    }

    /// <summary>
    /// In a window of 1280x806 with one video the crop view shows the 320x180 picture at 3.0x, from
    /// (97, 88) on: a corner is at (97 + 3x, 88 + 3y).
    /// </summary>
    [WindowTheory]
    [InlineData("drag 1057 628 757 388", "0,0,220,100")] // a corner, both edges
    [InlineData("drag 1057 358 577 358", "0,0,160,180")] // a side, one edge
    [InlineData("drag 97 358 1101 358", "304,0,320,180")] // past the other side: the smallest box, not a flipped one
    [InlineData("drag 1057 628 757 388; drag 301 200 361 230", "20,10,240,110")] // the inside
    [InlineData("drag 1057 628 757 388; key Right; key shift+Down; key Left; key Left", "0,10,220,110")] // nudged, held at the border
    [InlineData("drag 1057 628 757 388; key Down; key Down; wait 200; key shift+Down; key ctrl+Z; key ctrl+Z", "0,0,220,100")]
    [InlineData("drag 1057 628 757 388; key ctrl+Z", "0,0,320,180")]
    [InlineData("drag 1057 628 577 628; drag 577 628 457 600 shift", "0,0,152,171")] // Shift keeps 160:180
    [InlineData("wheel 577 358 -1", "14,8,305,172")] // around the cursor
    public void The_crop_box_follows_its_handles(string actions, string box)
    {
        var (code, output) = Run("--exit-after", "1", "--size", "1280x806", "--show", "crop", "--do", actions, "--open", media.H264At60.Path);
        Assert.True(code == 0, output);
        Assert.True(output.Contains($"crop={box} "), output);
        Assert.True(output.Contains("cropping=True"), output);
        Assert.True(output.Contains("place=0 "), output);
    }

    [WindowFact]
    public void Seeking_and_cropping_are_separate_gestures()
    {
        var (code, output) = Run("--exit-after", "2", "--size", "1280x806", "--show", "crop",
            "--do", "drag 1057 358 577 358; key Escape; drag 500 300 612 300", "--open", media.H264At60.Path);
        Assert.True(code == 0, output);

        // The box changed without the playhead moving; the last drag, a tenth of the width, moved
        // the playhead by a tenth of the 21.667 s and left the box alone.
        Assert.True(output.Contains("cropping=False"), output);
        Assert.True(output.Contains("crop=0,0,160,180"), output);
        Assert.True(output.Contains("place=130 "), output);
    }

    /// <summary>One lane of frames 100 to 700 without 300 to 400; the timeline runs from x = 17 to 1137 over 1300 frames.</summary>
    private string Project(int lanes = 1)
    {
        string file = Path.Combine(_folder, $"move{lanes}.retime");
        var lane = Grid.Lane("Bob", new Grid.Cut(media.H264At60, 100, 300), new Grid.Cut(media.H264At60, 400, 700)) with { Crop = new CropBox(0, 0, 0.5, 1), Volume = 0.5, Muted = true };
        ProjectFile.Save(Grid.Project(Grid.Settings, [.. Enumerable.Repeat(lane, lanes)]), file);
        return file;
    }

    /// <summary>The first whole pixel of a frame; there are a few more frames than pixels.</summary>
    private static string X(int frame) => ((int)Math.Ceiling(17 + frame * 1120 / 1300.0)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="delay">Also at eight frames a second, as on a machine without a graphics card.</param>
    [WindowTheory]
    [InlineData(null)]
    [InlineData(120)]
    public void A_marked_range_moves_to_a_new_panel_and_back(int? delay)
    {
        _frameDelay = delay;
        string mark = $"drag {X(200)} 700 {X(500)} 700 shift; key shift+X";
        var (code, output) = Run("--exit-after", "1", "--size", "1280x800", "--do", mark, "--open", Project());
        Assert.True(code == 0, output);
        Assert.True(output.Contains("[1 \"Bob\" time=5.000 frames=300 "), output);
        Assert.True(output.Contains("[2 \"Bob (cut)\" time=3.333 frames=200 place=200 exact=True pieces=2 crop=0,0,160,180 "), output);
        Assert.True(output.Contains("muted=True] focus=2"), output);

        // Undone in the new panel, where the keyboard is, both are as they were.
        (code, output) = Run("--exit-after", "1", "--size", "1280x800", "--do", mark + "; key ctrl+Z", "--open", Project());
        Assert.True(code == 0, output);
        Assert.True(output.Contains("lanes=1 [1 \"Bob\" time=8.333 frames=500 "), output);
        Assert.True(output.Contains("focus=1"), output);
    }

    /// <summary>
    /// What is really on the screen, after the graphics card has turned it into colours and fitted it
    /// into the window: patch by patch as bright as the frame the export draws. Its neighbours, with
    /// another number in their blocks and another time, are not.
    /// </summary>
    [WindowFact]
    public void The_screen_shows_the_exports_frame()
    {
        var project = Grid.Project(Grid.Settings with { TimerSize = TextSize.Large },
            Grid.Lane("left", new Grid.Cut(media.H264At60, 100, 300)) with { Crop = new CropBox(0, 0.1, 0.8, 1) }, Grid.Lane("right", new Grid.Cut(media.Hevc, 240, 280)));
        string file = Path.Combine(_folder, "screen.retime"), shot = Path.Combine(_folder, "screen.png"), raw = Path.Combine(_folder, "screen.gray");
        ProjectFile.Save(project, file);
        var (code, output) = Run("--exit-after", "1", "--size", "1400x860", "--show", "comparison", "--at", "0.5", "--screenshot", shot, "--open", file);
        Assert.True(code == 0, output);
        Assert.True(output.Contains("comparison=[at 30 of 260, "), output);
        Assert.True(output.Contains("exact True"), output);
        float[] place = output.Split("picture ")[1].Split(']')[0].Split(' ').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        TestMedia.Run($"-v error -y -i \"{shot}\" -vf format=gbrp,scale=out_color_matrix=bt709:out_range=tv,format=yuv444p,extractplanes=y -f rawvideo \"{raw}\"");
        byte[] screen = File.ReadAllBytes(raw);
        Assert.Equal(1400 * 860, screen.Length);

        var plan = RenderPlan.Create(project with { Export = project.Export with { Height = 720 } }, Grid.Open);
        double Difference(long frame)
        {
            using var renderer = new GridRenderer(plan, DecodeMode.SoftwareOnly, frame);
            using var canvas = new Canvas(plan.Layout.Width, plan.Layout.Height);
            renderer.Next(canvas);
            double worst = 0;
            const int patch = 16;
            for (int y = 0; y + patch <= canvas.Height; y += patch)
            {
                for (int x = 0; x + patch <= canvas.Width; x += patch)
                {
                    double drawn = Mean(canvas.Data, canvas.Width, x, y, x + patch, y + patch);
                    double scaleX = place[2] / canvas.Width, scaleY = place[3] / canvas.Height;
                    double seen = Mean(screen, 1400, (int)Math.Round(place[0] + x * scaleX), (int)Math.Round(place[1] + y * scaleY),
                        (int)Math.Round(place[0] + (x + patch) * scaleX), (int)Math.Round(place[1] + (y + patch) * scaleY));
                    worst = Math.Max(worst, Math.Abs(drawn - seen));
                }
            }

            return worst;
        }

        double own = Difference(30);
        Assert.True(own < 20, $"off by {own}");
        Assert.True(Difference(29) > 2 * own && Difference(31) > 2 * own, $"{Difference(29)}, {own}, {Difference(31)}");
    }

    private static double Mean(ReadOnlySpan<byte> picture, int stride, int left, int top, int right, int bottom)
    {
        long sum = 0;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++) sum += picture[y * stride + x];
        }

        return (double)sum / ((right - left) * (bottom - top));
    }

    [WindowFact]
    public void What_cannot_be_moved_is_refused_with_a_reason()
    {
        var (code, output) = Run("--exit-after", "1", "--size", "1280x800", "--do", $"drag {X(50)} 700 {X(800)} 700 shift; key shift+X", "--open", Project());
        Assert.True(code == 0, output);
        Assert.True(output.Contains("lanes=1 [1 \"Bob\" time=8.333 "), output);
        Assert.True(output.Contains("nothing would be left"), output);

        (code, output) = Run("--exit-after", "1", "--size", "1280x800", "--do", "drag 200 320 300 320 shift; key shift+X", "--open", Project(4));
        Assert.True(code == 0, output);
        Assert.True(output.Contains("[1 \"Bob\" time=8.333 "), output);
        Assert.True(output.Contains("All four panels are in use"), output);
    }

    [WindowFact]
    public void The_last_session_comes_back_and_a_missing_file_is_only_missing()
    {
        var gone = Grid.Open(media.H264At30.Path).NewPart() with { Path = Path.Combine(_folder, "gone.mp4") };
        var project = Grid.Project(Grid.Settings, Grid.Lane("kept", new Grid.Cut(media.H264At60, 120, 180)), new Lane { Label = "gone", Parts = [gone] });
        string session = Path.Combine(_folder, "data", "session.retime");
        ProjectFile.Save(project, session);
        var written = File.GetLastWriteTimeUtc(session);

        var (code, output) = Run("--exit-after", "1.5");
        Assert.True(code == 0, output);
        Assert.True(output.Contains("\"kept\" time=1.000 frames=60 place=120 exact=True"), output);
        Assert.True(output.Contains("\"gone\" time=?"), output);
        Assert.Equal(written, File.GetLastWriteTimeUtc(session));
    }

    [Fact]
    public void A_project_is_exported_without_a_window()
    {
        var project = Grid.Project(Grid.Settings with { Height = 720 }, Grid.Lane("one", new Grid.Cut(media.H264At60, 10, 70)), Grid.Lane("two", new Grid.Cut(media.Variable, 0, 40)));
        string file = Path.Combine(_folder, "p.retime"), target = Path.Combine(_folder, "out.mp4");
        ProjectFile.Save(project, file);
        var (code, output) = Run("--open", file, "--export", target);
        Assert.True(code == 0, output);
        Assert.True(output.Contains("one: 1.00 "), output);
        Assert.True(output.Contains("frames=120 "), output);
        Assert.Equal(120, MediaProbe.Open(target).FrameCount);

        (code, output) = Run("--open", file, "--export", target);
        Assert.Equal(1, code);
        Assert.True(output.Contains("already exists"), output);
        Assert.Equal(2, Run("--nonsense").Code);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
