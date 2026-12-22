using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Playback;
using RetimeTool.Core.Timing;

namespace RetimeTool.Tests;

/// <summary>A stretch of one lane becoming a lane of its own.</summary>
public sealed class MoveTests(SharedMedia shared) : IClassFixture<SharedMedia>, IDisposable
{
    private readonly TestMedia media = shared.Media;

    private readonly string _folder = Directory.CreateTempSubdirectory("retimetool-move-").FullName;

    private static LaneTimeline Timeline(Lane lane) => LaneTimeline.Of(lane, Grid.Open)!;

    private static Rational Time(Lane lane) => LaneTiming.Of(lane, Grid.Open)!.Duration;

    /// <summary>The kept ranges as places on the timeline.</summary>
    private static string Kept(Lane lane) => string.Join(" ", Timeline(lane).Kept().Select(k => $"{k.Part}:{k.From}-{k.Until}"));

    private static Lane Taken(Lane lane, int from, int until) => lane with { Parts = RangeEdits.Take(Timeline(lane), lane, from, until) };

    private static Lane? Rest(Lane lane, int from, int until) => RangeEdits.Cut(Timeline(lane), lane, from, until);

    [Fact]
    public void A_range_leaves_one_lane_and_is_the_other()
    {
        var lane = Grid.Lane("a", new Grid.Cut(media.H264At60, 100, 500), new Grid.Cut(media.H264At60, 600, 900));

        // Inside one piece, over the cut between two, and wider than what is shown.
        Assert.Equal(("0:200-300", "0:100-200 0:300-500 0:600-900"), (Kept(Taken(lane, 200, 300)), Kept(Rest(lane, 200, 300)!)));
        Assert.Equal(("0:400-500 0:600-700", "0:100-400 0:700-900"), (Kept(Taken(lane, 400, 700)), Kept(Rest(lane, 400, 700)!)));
        Assert.Equal(("0:100-150", "0:150-500 0:600-900"), (Kept(Taken(lane, 0, 150)), Kept(Rest(lane, 0, 150)!)));

        // Only cut-out material: as it was marked, and the lane it came from stays as it is.
        Assert.Equal(("0:520-560", lane), (Kept(Taken(lane, 520, 560)), Rest(lane, 520, 560)));

        // Everything that is shown: nothing would be left.
        Assert.Null(Rest(lane, 50, 1000));

        // The file is whole behind the new lane: its start and end can be moved outwards.
        var part = Taken(lane, 200, 300).Parts[0];
        Assert.Equal((lane.Parts[0].First, lane.Parts[0].End), (part.First, part.End));
        Assert.NotNull(LaneEdits.SetEnd(LaneEdits.SetStart(part, part.First)!, part.End));
    }

    [Fact]
    public void A_range_over_two_files_takes_a_piece_of_each()
    {
        var lane = Grid.Lane("a", new Grid.Cut(media.Hevc, 100, 700), new Grid.Cut(media.H264At30, 0, 400));
        var taken = Taken(lane, 650, 750);
        Assert.Equal([media.Hevc.Path, media.H264At30.Path], taken.Parts.Select(p => p.Path));
        Assert.Equal("0:650-700 1:700-750", Kept(taken));
        Assert.Equal("0:100-650 1:750-1100", Kept(Rest(lane, 650, 750)!));

        // A file whose whole share goes is not left behind empty.
        Assert.Equal("0:0-400", Kept(Rest(lane, 0, 700)!));
        Assert.Equal([media.H264At30.Path], Rest(lane, 0, 700)!.Parts.Select(p => p.Path));

        // Where one file shows nothing in the range, the other's shown part is all there is.
        var tail = Grid.Lane("a", new Grid.Cut(media.Hevc, 100, 600), new Grid.Cut(media.H264At30, 0, 400));
        Assert.Equal([media.H264At30.Path], Taken(tail, 650, 750).Parts.Select(p => p.Path));
    }

    [Fact]
    public void The_two_times_are_exactly_the_one_there_was()
    {
        var random = new Random(11);
        var lanes = new[]
        {
            Grid.Lane("vfr", new Grid.Cut(media.Variable, 5, 300), new Grid.Cut(media.Variable, 401, 880)),
            Grid.Lane("59.94", new Grid.Cut(media.H264At5994, 1, 1299)),
            Grid.Lane("both", new Grid.Cut(media.H264At5994, 7, 1200), new Grid.Cut(media.Variable, 33, 777), new Grid.Cut(media.Milliseconds, 1, 650)),
        };
        foreach (var lane in lanes)
        {
            int end = Timeline(lane).End, moved = 0;
            for (int i = 0; i < 60; i++)
            {
                int from = random.Next(end), until = from + 1 + random.Next(end - from);
                if (Rest(lane, from, until) is not { } rest || rest == lane) continue;
                Assert.Equal(Time(lane), Time(rest) + Time(Taken(lane, from, until)));
                moved++;
            }

            Assert.True(moved > 20);
        }
    }

    [Fact]
    public void A_cut_out_section_is_found_by_any_frame_of_it()
    {
        var lane = Grid.Lane("a", new Grid.Cut(media.Hevc, 100, 200), new Grid.Cut(media.Hevc, 300, 600), new Grid.Cut(media.H264At30, 50, 400));
        var timeline = Timeline(lane);
        Assert.Equal((0, 100), RangeEdits.SectionAt(timeline, 0));
        Assert.Equal((200, 300), RangeEdits.SectionAt(timeline, 200));
        Assert.Equal((200, 300), RangeEdits.SectionAt(timeline, 299));

        // Two cuts that meet at the join of two files are two sections, as they are for putting back.
        Assert.Equal((600, 700), RangeEdits.SectionAt(timeline, 650));
        Assert.Equal((700, 750), RangeEdits.SectionAt(timeline, 700));
        Assert.Null(RangeEdits.SectionAt(timeline, 300));
        Assert.Null(RangeEdits.SectionAt(timeline, timeline.End));
        Assert.Equal("0:200-300", Kept(Taken(lane, 200, 300)));
    }

    [Fact]
    public void Names_tell_the_cuts_apart()
    {
        Assert.Equal("Bob 100% (cut)", RangeEdits.LabelFor("Bob 100%", ["Bob 100%"]));
        Assert.Equal("Bob (cut 2)", RangeEdits.LabelFor("Bob", ["Bob", "Bob (cut)"]));
        Assert.Equal("Bob (cut 3)", RangeEdits.LabelFor("Bob (cut 2)", ["Bob", "Bob (cut)", "Bob (cut 2)"]));
    }

    // ------------------------------------------------------------------ undo

    /// <summary>A session in which the end of lane 0 was moved to lane 2, after an edit of its own.</summary>
    private static EditSession Moved()
    {
        var session = new EditSession();
        session.Apply(0, session[0] with { Label = "whole" });
        session.ApplyBoth(0, session[0] with { Label = "rest" }, 2, session[2] with { Label = "moved" });
        return session;
    }

    private static string Labels(EditSession session) => string.Join(",", session.Project.Lanes.Select(l => l.Label));

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Undoing_either_half_undoes_both(int lane)
    {
        var session = Moved();
        Assert.Equal("rest,,moved,", Labels(session));
        Assert.True(session.Undo(lane));
        Assert.Equal("whole,,,", Labels(session));
        Assert.Equal(2 - lane, session.RedoPartner(lane));
        Assert.True(session.Redo(2 - lane));
        Assert.Equal("rest,,moved,", Labels(session));
        session.Undo(lane);
        session.Undo(0);
        Assert.Equal(",,,", Labels(session));
        session.Redo(0);
        session.Redo(0);
        Assert.Equal("rest,,moved,", Labels(session));
    }

    [Fact]
    public void A_later_edit_in_the_other_lane_is_never_undone_with_it()
    {
        var session = Moved();
        session.Apply(2, session[2] with { Label = "edited" });
        Assert.Null(session.UndoPartner(0));
        session.Undo(0);
        Assert.Equal("whole,,edited,", Labels(session));

        // Nor redone over: the first lane's half comes back by itself.
        session.Redo(0);
        Assert.Equal("rest,,edited,", Labels(session));

        // With the edit itself undone, the two halves are together again.
        session.Undo(2);
        Assert.Equal("rest,,moved,", Labels(session));
        session.Undo(0);
        Assert.Equal("whole,,,", Labels(session));

        // Something new in one lane ends its redo; the other still has its own half.
        session.Apply(0, session[0] with { Label = "new" });
        session.Redo(2);
        Assert.Equal("new,,moved,", Labels(session));
        session.Undo(2);
        Assert.Equal("new,,,", Labels(session));
    }

    [Fact]
    public void Halves_find_each_other_after_the_lanes_change_places()
    {
        var session = Moved();
        session.Swap(2, 1);
        session.Swap(0, 3);
        Assert.Equal(",moved,,rest", Labels(session));
        session.Undo(3);
        Assert.Equal(",,,whole", Labels(session));
        session.Swap(3, 0);
        session.Redo(1);
        Assert.Equal("rest,moved,,", Labels(session));

        // Two moves out of one lane: each undo takes back its own.
        session.ApplyBoth(0, session[0] with { Label = "less" }, 2, session[2] with { Label = "second" });
        session.Undo(1);
        Assert.Equal("less,,second,", Labels(session));
        session.Undo(0);
        Assert.Equal("rest,,,", Labels(session));
    }

    // ------------------------------------------------------------------ out of the app

    [Fact]
    public unsafe void A_moved_range_is_saved_and_exported_frame_for_frame()
    {
        var lane = Grid.Lane("a", new Grid.Cut(media.H264At60, 100, 200), new Grid.Cut(media.H264At60, 240, 300));
        var project = Grid.Project(Grid.Settings, Rest(lane, 150, 260)!, Taken(lane, 150, 260));
        string file = Path.Combine(_folder, "p.retime"), target = Path.Combine(_folder, "out.mp4");
        ProjectFile.Save(project, file);
        var loaded = ProjectFile.Load(file);
        Assert.Equal(project.Lanes, loaded.Lanes);

        // The tests' small size is not one a file may hold.
        var plan = RenderPlan.Create(loaded with { Export = project.Export }, Grid.Open);
        new Exporter(Encoders.FindFfmpeg(null)!, Path.Combine(_folder, "work")) { Decode = DecodeMode.SoftwareOnly }.Run(plan, target, false);
        int[] rest = [.. Enumerable.Range(100, 50), .. Enumerable.Range(260, 40)], moved = [.. Enumerable.Range(150, 50), .. Enumerable.Range(240, 20)];
        var made = MediaProbe.Open(target);
        Assert.Equal(90 + 60, made.FrameCount);
        using var decoder = new VideoDecoder(made, DecodeMode.SoftwareOnly);
        decoder.Decode(0, made.FrameCount - 1, frame =>
        {
            foreach (var (numbers, cell) in new[] { (rest, plan.Layout.Cells[0]), (moved, plan.Layout.Cells[1]) })
            {
                // Two tall cells: the picture is 180 lines in the middle of 360.
                int top = cell.Y + (cell.Height - 180) / 2;
                var read = frame.Index < numbers.Length ? TestMedia.Read(frame, cell.X, top) : null;
                if (frame.Index < numbers.Length) Assert.Equal((1, numbers[frame.Index]), read);
                else Assert.True(TestMedia.Shade(frame, cell.X + 6, top + 40) < 28);
            }

            frame.Dispose();
        });
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
