using System.Text;

namespace RetimeTool.Core.Timing;

/// <summary>
/// A retime as text for a moderator: which frames, when they are in the video, at what rate, and
/// what it comes to, so that it can be checked against the video by hand.
/// </summary>
public static class RetimeNote
{
    public static string Write(string label, LaneTiming timing)
    {
        var text = new StringBuilder($"{label}: {TimeText.Format(timing.Duration)}");
        foreach (var segment in timing.Segments)
        {
            var source = segment.Source;
            string end = segment.Out >= source.FrameCount ? "end of video" : $"frame {segment.Out}";
            string rate = source.IsVariable ? "variable frame rate, by timestamps" : $"{TimeText.Rate(source.Rate)} fps";
            text.Append($"\n  {source.Name}: start {TimeText.Format(source.TimeOf(segment.In))} (frame {segment.In}), "
                        + $"end {TimeText.Format(source.TimeOf(segment.Out))} ({end}), {segment.Frames} frames, {rate}");
            if (timing.Segments.Count > 1) text.Append($" = {TimeText.Format(segment.Length)}");
        }

        return text.ToString();
    }
}
