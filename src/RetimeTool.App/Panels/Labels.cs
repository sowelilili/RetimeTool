using System.Globalization;
using RetimeTool.Core.Playback;

namespace RetimeTool.App.Panels;

/// <summary>Words that depend on how things stand, apart from the drawing so that they can be tested.</summary>
public static class Labels
{
    /// <summary>The export button of the toolbar.</summary>
    /// <param name="running">How far a running export is, or null when none runs.</param>
    /// <param name="ended">True while an export that has ended was not looked at yet.</param>
    public static string Export(double? running, bool ended, string? error) =>
        running is { } done ? string.Create(CultureInfo.InvariantCulture, $"Exporting {(int)Math.Round(done * 100)}%")
        : !ended ? "Export..."
        : error is not null ? "Export failed"
        : "Export done";

    /// <summary>Over a frame that is not counted.</summary>
    public static string? Uncounted(FrameState state) => state switch
    {
        FrameState.BeforeStart => "Before start",
        FrameState.AfterEnd => "After end",
        FrameState.Cut => "Cut",
        _ => null,
    };

    /// <summary>The menu item that brings such a frame back.</summary>
    public static string Restore(FrameState state) => state switch
    {
        FrameState.BeforeStart => "Reset start",
        FrameState.AfterEnd => "Reset end",
        _ => "Restore this cut",
    };

    /// <summary>Whole seconds as they are said: "5 s", "1:05", "1:02:03".</summary>
    public static string Span(long seconds) => seconds < 60 ? $"{Math.Max(0, seconds)} s" : Core.Timing.TimeText.Format(seconds, 0);
}
