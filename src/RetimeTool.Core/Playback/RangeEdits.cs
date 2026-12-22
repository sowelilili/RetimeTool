using System.Text.RegularExpressions;
using RetimeTool.Core.Model;

namespace RetimeTool.Core.Playback;

/// <summary>
/// Edits of a stretch of a lane's timeline, which may lie across several files. A stretch is a pair
/// of places: its first frame, and the first frame after it.
/// </summary>
public static partial class RangeEdits
{
    /// <summary>The lane without the stretch, or null when nothing would be left of it.</summary>
    public static Lane? Cut(LaneTimeline timeline, Lane lane, int from, int until)
    {
        var parts = new List<Part>();
        foreach (var piece in timeline.Pieces)
        {
            var part = Within(piece, from, until) is { } range ? LaneEdits.Cut(lane.Parts[piece.Part], range.In, range.Out) : lane.Parts[piece.Part];
            if (part is not null) parts.Add(part);
        }

        return parts.Count == 0 ? null : lane with { Parts = new(parts) };
    }

    /// <summary>
    /// The same files with only what the stretch shows of them, in order. What was cut out inside it
    /// stays cut out; but a stretch in which nothing at all is shown is meant as it was marked. The
    /// files are still whole behind it, so the start and end can be moved outwards again.
    /// </summary>
    public static EquatableList<Part> Take(LaneTimeline timeline, Lane lane, int from, int until)
    {
        var shown = new List<Part>();
        var marked = new List<Part>();
        foreach (var piece in timeline.Pieces)
        {
            if (Within(piece, from, until) is not { } range) continue;
            var part = lane.Parts[piece.Part];
            marked.Add(part with { Segments = [range] });

            var segments = part.Segments.Select(s => new Segment(Math.Max(s.In, range.In), Math.Min(s.Out, range.Out))).Where(s => s.Out > s.In).ToList();
            if (segments.Count > 0) shown.Add(part with { Segments = new(segments) });
        }

        return new(shown.Count > 0 ? shown : marked);
    }

    /// <summary>The cut-out section a place lies in, within its file, or null when the place is shown.</summary>
    public static (int From, int Until)? SectionAt(LaneTimeline timeline, int place)
    {
        if (place >= timeline.End || timeline.IsKept(place)) return null;
        var piece = timeline.Locate(place).Piece;
        int from = piece.FirstFrame, until = piece.EndFrame;
        foreach (var kept in timeline.Kept().Where(k => k.Part == piece.Part))
        {
            if (kept.Until <= place) from = kept.Until;
            else if (kept.From > place) until = Math.Min(until, kept.From);
        }

        return (from, until);
    }

    /// <summary>"Bob (cut)", then "Bob (cut 2)" and so on; a cut of a cut is another one of Bob's.</summary>
    public static string LabelFor(string label, IEnumerable<string> taken)
    {
        label = Suffix().Replace(label, string.Empty);
        var names = taken.ToHashSet();
        string name = $"{label} (cut)";
        for (int i = 2; names.Contains(name); i++) name = $"{label} (cut {i})";
        return name;
    }

    /// <summary>The part of a stretch that lies in one file, in its timestamps.</summary>
    private static Segment? Within(LaneTimeline.Piece piece, int from, int until)
    {
        int first = Math.Max(0, from - piece.FirstFrame), last = Math.Min(piece.Source.FrameCount, until - piece.FirstFrame);
        return last <= first ? null : new Segment(piece.Source.PtsOf(first), piece.Source.PtsOf(last));
    }

    [GeneratedRegex(@" \(cut( \d+)?\)$")]
    private static partial Regex Suffix();
}
