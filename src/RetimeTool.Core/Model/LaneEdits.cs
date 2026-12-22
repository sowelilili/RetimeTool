namespace RetimeTool.Core.Model;

/// <summary>
/// The edits a lane panel offers, as functions from one lane to the next. Everything is in the
/// source's own timestamps, so nothing here can be a frame off. An edit that would leave nothing
/// returns null, and the caller says so.
/// </summary>
public static class LaneEdits
{
    /// <summary>
    /// Makes <paramref name="at"/> the first frame shown of the part. Ranges that end before it are
    /// dropped; if it lies outside every kept range, the next one is stretched back to it.
    /// </summary>
    public static Part? SetStart(Part part, long at)
    {
        if (at < part.First || at >= part.End) return null;

        var kept = part.Segments.Where(s => s.Out > at).ToList();
        if (kept.Count == 0) kept.Add(new Segment(at, part.End));
        else kept[0] = kept[0] with { In = at };
        return part with { Segments = new(kept) };
    }

    /// <summary>Makes <paramref name="at"/> the end instant of the part; <see cref="Part.End"/> is the end of the file.</summary>
    public static Part? SetEnd(Part part, long at)
    {
        if (at <= part.First || at > part.End) return null;

        var kept = part.Segments.Where(s => s.In < at).ToList();
        if (kept.Count == 0) kept.Add(new Segment(part.First, at));
        else kept[^1] = kept[^1] with { Out = at };
        return part with { Segments = new(kept) };
    }

    /// <summary>
    /// Takes out the frames from <paramref name="from"/> up to but not including
    /// <paramref name="to"/>, which is the next frame shown. A range in the middle leaves two
    /// segments. Null when nothing would be left.
    /// </summary>
    public static Part? Cut(Part part, long from, long to)
    {
        if (to <= from) return part;

        var kept = new List<Segment>();
        foreach (var segment in part.Segments)
        {
            if (segment.Out <= from || segment.In >= to)
            {
                kept.Add(segment);
                continue;
            }

            if (segment.In < from) kept.Add(segment with { Out = from });
            if (segment.Out > to) kept.Add(segment with { In = to });
        }

        return kept.Count == 0 ? null : part with { Segments = new(kept) };
    }

    /// <summary>Puts back the cut-out range <paramref name="at"/> lies in, between two kept ranges or at either end.</summary>
    public static Part Restore(Part part, long at)
    {
        var kept = part.Segments.ToList();
        if (at < part.Start) return part with { Segments = new(kept.Skip(1).Prepend(kept[0] with { In = part.First })) };
        if (at >= part.Finish) return part with { Segments = new(kept.SkipLast(1).Append(kept[^1] with { Out = part.End })) };

        for (int i = 0; i + 1 < kept.Count; i++)
        {
            if (at < kept[i].Out || at >= kept[i + 1].In) continue;
            kept[i] = kept[i] with { Out = kept[i + 1].Out };
            kept.RemoveAt(i + 1);
            break;
        }

        return part with { Segments = new(kept) };
    }

    /// <summary>The whole file again.</summary>
    public static Part Whole(Part part) => part with { Segments = [new Segment(part.First, part.End)] };

    public static Lane WithPart(Lane lane, int index, Part part)
    {
        var parts = lane.Parts.ToArray();
        parts[index] = part;
        return lane with { Parts = new(parts) };
    }

    public static Lane Append(Lane lane, Part part) => lane with { Parts = new(lane.Parts.Append(part)) };

    public static Lane RemovePart(Lane lane, int index) =>
        lane with { Parts = new(lane.Parts.Where((_, i) => i != index)) };

    /// <summary>Swaps a part with the one before it (-1) or after it (+1).</summary>
    public static Lane MovePart(Lane lane, int index, int by)
    {
        int other = index + by;
        if (other < 0 || other >= lane.Parts.Count) return lane;
        var parts = lane.Parts.ToArray();
        (parts[index], parts[other]) = (parts[other], parts[index]);
        return lane with { Parts = new(parts) };
    }
}
