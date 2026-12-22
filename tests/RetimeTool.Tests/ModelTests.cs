using RetimeTool.Core;
using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.Tests;

public sealed class ModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("retimetool-model-").FullName;

    /// <summary>A file of 1000 frames, ten ticks each, starting at 100.</summary>
    private static Part Whole(string path = "a.mp4") => new(path, 100, 10_100, 1, 600, [new Segment(100, 10_100)]);

    private static string Cuts(Part? part) => part is null ? "none" : string.Join(" ", part.Segments.Select(s => $"{s.In}-{s.Out}"));

    [Fact]
    public void Start_and_end_move_the_edges()
    {
        var part = LaneEdits.SetEnd(LaneEdits.SetStart(Whole(), 500)!, 900)!;
        Assert.Equal("500-900", Cuts(part));
        Assert.Equal("300-900", Cuts(LaneEdits.SetStart(part, 300)));
        Assert.Equal("500-10100", Cuts(LaneEdits.SetEnd(part, part.End)));

        // A start after the end, or an end before the start, begins a new range from there.
        Assert.Equal("2000-10100", Cuts(LaneEdits.SetStart(part, 2000)));
        Assert.Equal("100-400", Cuts(LaneEdits.SetEnd(part, 400)));
        Assert.Null(LaneEdits.SetStart(part, part.End));
        Assert.Null(LaneEdits.SetEnd(part, part.First));
    }

    [Fact]
    public void Cutting_a_load_leaves_two_segments_and_restoring_gives_it_back()
    {
        var part = LaneEdits.Cut(LaneEdits.SetEnd(LaneEdits.SetStart(Whole(), 500)!, 5000)!, 1000, 2000)!;
        Assert.Equal("500-1000 2000-5000", Cuts(part));
        part = LaneEdits.Cut(part, 3000, 3010)!;
        Assert.Equal("500-1000 2000-3000 3010-5000", Cuts(part));
        Assert.Equal("500-900 3500-5000", Cuts(LaneEdits.Cut(part, 900, 3500)));
        Assert.Equal("500-1000 2000-5000", Cuts(LaneEdits.Restore(part, 3005)));
        Assert.Equal("500-3000 3010-5000", Cuts(LaneEdits.Restore(part, 1000)));
        Assert.Equal("100-1000 2000-3000 3010-5000", Cuts(LaneEdits.Restore(part, 200)));
        Assert.Equal("500-1000 2000-3000 3010-10100", Cuts(LaneEdits.Restore(part, 9000)));
        Assert.Equal(Cuts(part), Cuts(LaneEdits.Restore(part, 700)));
        Assert.Equal("none", Cuts(LaneEdits.Cut(part, 0, 20_000)));

        // A new start in the middle of a gap opens the next segment up to it and drops the earlier ones.
        Assert.Equal("1500-3000 3010-5000", Cuts(LaneEdits.SetStart(part, 1500)));
        Assert.Equal("500-1000 2000-2500", Cuts(LaneEdits.SetEnd(part, 2500)));
    }

    [Fact]
    public void Undo_belongs_to_a_lane()
    {
        var session = new EditSession();
        Assert.False(session.IsDirty);
        session.Apply(0, session[0] with { Parts = [Whole()] });
        session.Apply(1, session[1] with { Label = "other" });
        session.Apply(0, session[0] with { Label = "a" });
        Assert.True(session.IsDirty);

        Assert.True(session.Undo(0));
        Assert.Equal("", session[0].Label);
        Assert.Equal("other", session[1].Label);
        Assert.True(session.Undo(0));
        Assert.True(session[0].IsEmpty);
        Assert.False(session.Undo(0));
        Assert.True(session.Redo(0));
        Assert.True(session.Redo(0));
        Assert.False(session.Redo(0));
        Assert.Equal("a", session[0].Label);

        // A new edit ends what could be redone; one that changes nothing does not.
        session.Undo(0);
        session.Apply(0, session[0]);
        Assert.True(session.CanRedo(0));
        session.Apply(0, session[0] with { Label = "b" });
        Assert.False(session.CanRedo(0));

        session.Swap(0, 1);
        Assert.Equal(("other", "b"), (session[0].Label, session[1].Label));
        session.Undo(1);
        Assert.Equal(("other", ""), (session[0].Label, session[1].Label));
    }

    [Fact]
    public void One_drag_undoes_as_one_edit()
    {
        var session = new EditSession();
        for (int i = 1; i <= 5; i++) session.Apply(0, session[0] with { Volume = 1 - i * 0.1 }, "volume");
        session.EndMerge(0);
        session.Apply(0, session[0] with { Volume = 0.2 }, "volume");
        session.Undo(0);
        Assert.Equal(0.5, session[0].Volume, 6);
        session.Undo(0);
        Assert.Equal(1, session[0].Volume);

        // A crop is an edit like any other.
        session.Apply(0, session[0] with { Crop = new CropBox(0.1, 0, 0.5, 1) }, "crop");
        Assert.True(session.Undo(0));
        Assert.True(session[0].Crop.IsWhole);
    }

    [Fact]
    public void A_project_comes_back_as_it_was_saved()
    {
        string video = Path.Combine(_folder, "vidéo's \"100%\"".Replace("\"", "") + ".mp4");
        File.WriteAllText(video, "");
        var project = new Project { Export = new ExportSettings { Height = 1440, TimerCorner = Corner.TopRight, Quality = QualityPreset.TargetSize, Rate = OutputRate.Fps5994 } }
            .WithLane(0, new Lane
            {
                Label = "O'Neil \\ \"100%\" 日本",
                Colour = 0x00AB12,
                Volume = 0.25,
                Muted = true,
                Crop = new CropBox(1 / 3.0, 0, 0.9, 1239 / 1240.0),
                Parts = [LaneEdits.Cut(Whole(video), 900, 1000)!, Whole(@"Z:\gone\other.mkv")],
            });
        string path = Path.Combine(_folder, "p.retime");
        ProjectFile.Save(project, path);
        Assert.Equal(project, ProjectFile.Load(path));
        Assert.Contains("日本", File.ReadAllText(path));

        // The folder moved as a whole: the video beside the project is the one that is meant.
        string moved = Directory.CreateDirectory(Path.Combine(_folder, "moved")).FullName;
        File.Move(path, Path.Combine(moved, "p.retime"));
        File.Move(video, Path.Combine(moved, Path.GetFileName(video)));
        Assert.Equal(Path.Combine(moved, Path.GetFileName(video)), ProjectFile.Load(Path.Combine(moved, "p.retime")).Lanes[0].Parts[0].Path);
        Assert.Equal(@"Z:\gone\other.mkv", ProjectFile.Load(Path.Combine(moved, "p.retime")).Lanes[0].Parts[1].Path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"version\":99,\"lanes\":[]}")]
    [InlineData("{\"version\":1,\"lanes\":[{\"parts\":[{\"path\":\"a\",\"first\":0,\"end\":10,\"timeBase\":\"1/60\",\"segments\":[{\"in\":5,\"out\":2}]}]}]}")]
    [InlineData("{\"version\":1,\"lanes\":[{\"parts\":[{\"path\":\"a\",\"first\":0,\"end\":10,\"timeBase\":\"0/60\",\"segments\":[{\"in\":0,\"out\":2}]}]}]}")]
    public void A_damaged_project_is_refused_with_a_reason(string text) => Assert.Throws<ProjectFileException>(() => ProjectFile.Read(text, null));

    [Fact]
    public void Crops_of_version_1_become_boxes()
    {
        static CropBox Read(string picture) => ProjectFile.Read(
            "{\"version\":1,\"lanes\":[{\"label\":\"a\",\"volume\":1," + picture + "\"parts\":[{\"path\":\"a\",\"first\":0,\"end\":10,\"timeBase\":\"1/60\",\"segments\":[{\"in\":0,\"out\":2}]}]}]}", null).Lanes[0].Crop;

        Assert.Equal(new CropBox(0.25, 0.375, 0.75, 0.875), Read("\"picture\":{\"zoom\":2,\"centerX\":0.5,\"centerY\":0.625},"));
        Assert.Equal(new CropBox(0, 0.75, 0.25, 1), Read("\"picture\":{\"zoom\":4,\"centerX\":0.05,\"centerY\":1},"));
        Assert.Equal(CropBox.Whole, Read("\"picture\":{\"zoom\":1,\"centerX\":0.2,\"centerY\":0.5},"));
        Assert.Equal(CropBox.Whole, Read(string.Empty));

        // What is written now is version 2, and a box that makes no sense is no crop.
        string text = ProjectFile.Write(new Project().WithLane(0, new Lane { Crop = new CropBox(0.5, 0, 1, 1) }), null);
        Assert.Contains("\"version\": 2", text);
        Assert.DoesNotContain("zoom", text);
        Assert.Equal(new CropBox(0.5, 0, 1, 1), ProjectFile.Read(text, null).Lanes[0].Crop);
        Assert.True(ProjectFile.Read(text.Replace("0.5", "7"), null).Lanes[0].Crop.IsWhole);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("2")]
    [InlineData("99")]
    public void Projects_from_when_they_had_the_decimals_still_open(string decimals)
    {
        var project = ProjectFile.Read("{\"version\":2,\"lanes\":[],\"export\":{\"height\":720,\"timerDecimals\":" + decimals + ",\"labels\":false}}", null);
        Assert.Equal((720, false), (project.Export.Height, project.Export.Labels));
        Assert.DoesNotContain("ecimals", ProjectFile.Write(project, null));
    }

    [Fact]
    public void Cuts_move_to_a_file_that_stands_in_for_a_missing_one()
    {
        var old = new SourceInfo("old.mp4", new Rational(1, 15360), Enumerable.Range(0, 600).Select(i => i * 256L).ToArray(), [0], 600 * 256, 60);
        var part = old.NewPart() with { Segments = [new(old.PtsOf(61), old.PtsOf(200)), new(old.PtsOf(300), old.End)] };
        var copy = new SourceInfo("copy.mp4", new Rational(1, 15360), Enumerable.Range(0, 600).Select(i => i * 256L).ToArray(), [0], 600 * 256, 60);
        Assert.Equal(part with { Path = "copy.mp4" }, copy.Adopt(part));

        var remuxed = new SourceInfo("r.mkv", new Rational(1, 1000), Enumerable.Range(0, 600).Select(i => new Rational(i * 1000 + 500, 60).Round()).ToArray(), [0], 10_008, 60);
        var moved = remuxed.Adopt(part)!;
        Assert.Equal([61, 200, 300, 600], moved.Segments.SelectMany(s => new[] { remuxed.FrameOf(s.In), remuxed.FrameOf(s.Out) }));

        var shorter = new SourceInfo("s.mp4", new Rational(1, 15360), Enumerable.Range(0, 100).Select(i => i * 256L).ToArray(), [0], 100 * 256, 60);
        Assert.Null(shorter.Adopt(part));
    }

    [Fact]
    public void Dropped_files_go_where_they_were_dropped()
    {
        bool[] none = [false, false, false, false], first = [true, false, false, false], all = [true, true, true, true];
        Assert.Equal([(2, "a.mp4")], DropPlan.For(["a.mp4"], 2, first, 0).Load);
        Assert.Equal([(1, "a.mp4")], DropPlan.For(["a.mp4"], null, first, 0).Load);
        Assert.Equal([(0, "a.mp4"), (1, "b.MKV")], DropPlan.For(["a.mp4", "b.MKV"], null, none, 0).Load);
        Assert.Equal([(1, "a.mp4"), (2, "b.mkv")], DropPlan.For(["a.mp4", "b.mkv"], 0, first, 0).Load);
        Assert.Equal([(2, "a.mp4"), (3, "b.mkv"), (0, "c.ts")], DropPlan.For(["a.mp4", "b.mkv", "c.ts"], 2, none, 0).Load);

        var ask = DropPlan.For(["a.mp4"], 0, first, 3).Ask;
        Assert.Equal(0, ask!.Value.Lane);
        Assert.Equal(3, DropPlan.For(["a.mp4", "b.mp4"], null, all, 3).Ask!.Value.Lane);
        Assert.Equal(2, DropPlan.For(["a.mp4", "b.mp4"], null, all, 3).Ask!.Value.Files.Count);

        Assert.Equal("p.retime", DropPlan.For(["a.mp4", "p.retime"], 0, none, 0).Project);
        Assert.Equal("old.rgrid", DropPlan.For(["a.mp4", "old.rgrid"], 0, none, 0).Project);
        Assert.Equal(["a.txt"], DropPlan.For(["a.txt"], 0, none, 0).Left);
        Assert.Equal(["e.mp4", "x.png"], DropPlan.For(["a.mp4", "b.mp4", "c.mp4", "d.mp4", "e.mp4", "x.png"], null, none, 0).Left);
    }

    [Fact]
    public void Settings_survive_a_damaged_file()
    {
        var settings = new AppSettings { DownloadFolder = @"D:\x", HardwareDecoding = false };
        Assert.Null(settings.Save(_folder));
        Assert.Equal((@"D:\x", false), (AppSettings.Load(_folder).Downloads, AppSettings.Load(_folder).HardwareDecoding));

        // Two decimals until another number is chosen, and only numbers there are.
        Assert.Equal(2, AppSettings.Load(_folder).Decimals);
        foreach (var (written, read) in new[] { (1, 1), (3, 3), (0, 1), (9, 3) })
        {
            File.WriteAllText(Path.Combine(_folder, "settings.json"), $"{{\"Decimals\": {written}}}");
            Assert.Equal(read, AppSettings.Load(_folder).Decimals);
        }

        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{ not json");
        Assert.Equal(AppSettings.DefaultDownloadFolder, AppSettings.Load(_folder).Downloads);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
