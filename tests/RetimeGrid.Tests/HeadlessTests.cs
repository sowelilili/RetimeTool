using System.Diagnostics;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Model;

namespace RetimeGrid.Tests;

/// <summary>The real program, started as from a terminal with a data folder of its own.</summary>
public sealed class HeadlessTests(SharedMedia shared) : IClassFixture<SharedMedia>, IDisposable
{
    private readonly TestMedia media = shared.Media;

    private readonly string _folder = Directory.CreateTempSubdirectory("retimegrid-headless-").FullName;

    private (int Code, string Output) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Built.Find("src/RetimeGrid.App", "RetimeGrid.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in (string[])["--data-dir", Path.Combine(_folder, "data"), .. arguments]) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            process.Kill();
            throw new TimeoutException("The program did not end");
        }

        return (process.ExitCode, output.Result + errors.Result);
    }

    [Fact]
    public void The_window_opens_loads_edits_and_closes()
    {
        string shot = Path.Combine(_folder, "shot.png");

        // On the picture the wheel steps: 60, back one, on ten, on one second. Then start here,
        // end two seconds later, and a crop that is entered, moved and left again.
        var (code, output) = Run("--exit-after", "2", "--size", "1280x800", "--at", "1", "--screenshot", shot,
            "--do", "wheel 500 300 1; wheel 500 300 -1 shift; wheel 500 300 -1 ctrl; key I; key ctrl+Right; key ctrl+Right; key O",
            "--open", media.H264At60.Path);
        Assert.True(code == 0, output);
        Assert.Contains("time=2.000 frames=120 place=249 exact=True", output);
        Assert.Contains("notices=[]", output);
        Assert.True(new FileInfo(shot).Length > 10_000);
    }

    [Fact]
    public void Seeking_and_cropping_are_separate_gestures()
    {
        var (code, output) = Run("--exit-after", "2", "--size", "1280x800", "--show", "crop",
            "--do", "drag 500 300 540 300; wheel 500 300 1; key Escape; drag 500 300 612 300", "--open", media.H264At60.Path);
        Assert.True(code == 0, output);

        // The crop moved and grew without the playhead moving; the last drag, a tenth of the width,
        // moved the playhead by a tenth of the 21.667 s and left the crop alone.
        Assert.Contains("cropping=False", output);
        Assert.Contains("crop=1.98/", output);
        Assert.Contains("place=130 ", output);
    }

    [Fact]
    public void The_last_session_comes_back_and_a_missing_file_is_only_missing()
    {
        var gone = Grid.Open(media.H264At30.Path).NewPart() with { Path = Path.Combine(_folder, "gone.mp4") };
        var project = Grid.Project(Grid.Settings, Grid.Lane("kept", new Grid.Cut(media.H264At60, 120, 180)), new Lane { Label = "gone", Parts = [gone] });
        string session = Path.Combine(_folder, "data", "session.rgrid");
        ProjectFile.Save(project, session);
        var written = File.GetLastWriteTimeUtc(session);

        var (code, output) = Run("--exit-after", "1.5");
        Assert.True(code == 0, output);
        Assert.Contains("\"kept\" time=1.000 frames=60 place=120 exact=True", output);
        Assert.Contains("\"gone\" time=?", output);
        Assert.Equal(written, File.GetLastWriteTimeUtc(session));
    }

    [Fact]
    public void A_project_is_exported_without_a_window()
    {
        var project = Grid.Project(Grid.Settings with { Height = 720 }, Grid.Lane("one", new Grid.Cut(media.H264At60, 10, 70)), Grid.Lane("two", new Grid.Cut(media.Variable, 0, 40)));
        string file = Path.Combine(_folder, "p.rgrid"), target = Path.Combine(_folder, "out.mp4");
        ProjectFile.Save(project, file);
        var (code, output) = Run("--open", file, "--export", target);
        Assert.True(code == 0, output);
        Assert.Contains("one: 1.000", output);
        Assert.Contains("frames=120 ", output);
        Assert.Equal(120, MediaProbe.Open(target).FrameCount);

        (code, output) = Run("--open", file, "--export", target);
        Assert.Equal(1, code);
        Assert.Contains("already exists", output);
        Assert.Equal(2, Run("--nonsense").Code);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
