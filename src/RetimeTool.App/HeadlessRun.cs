using RetimeTool.App.Panels;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.App;

/// <summary>What the command line asks of a run that nobody sits in front of.</summary>
public sealed class HeadlessRun
{
    private bool _placed;
    private bool _shown;

    public double ExitAfter { get; init; }

    public bool IsHeadless => ExitAfter > 0;

    public string? Screenshot { get; init; }

    public (int Width, int Height)? Size { get; init; }

    /// <summary>The display scaling to draw as if there were, whatever the display has.</summary>
    public float Scale { get; init; } = 1;

    /// <summary>Seconds into each file to put the playheads at, or into the comparison.</summary>
    public Rational? At { get; init; }

    /// <summary>What to open once the videos are: comparison, export, import, settings, shortcuts, crop or drop.</summary>
    public string? Show { get; init; }

    public InputScript? Script { get; init; }

    /// <summary>What the comparison had shown when it was last looked at.</summary>
    public string Comparison { get; private set; } = "none";

    public void Tick(AppState state, double elapsed)
    {
        if (state.Comparison is { } playing)
        {
            Comparison = $"at {playing.Position} of {playing.Plan.TotalFrames}, {playing.Statistics.Shown} shown, {playing.Statistics.Jumps} jumps, error {playing.Error ?? "none"}";
        }

        if (!IsHeadless || state.Library.IsBusy || state.Lanes.Any(l => l.Opening.Count > 0)) return;
        if (!_placed)
        {
            // A frame later than the files, when the lanes have worked out their timelines.
            if (state.Lanes.Any(l => !l.Lane.IsEmpty && l.Timeline is null && l.Lane.Parts.All(p => state.Library.Open(p.Path) is not null))) return;
            _placed = true;
            if (At is { } at)
            {
                foreach (var lane in state.Lanes.Where(l => l.Timeline is not null)) lane.Go(lane.Timeline!.PlaceAt(at.ToDouble() + 0.0005));
            }

            return;
        }

        if (_shown || elapsed < ExitAfter * 0.3) return;
        _shown = true;
        if (Script is not null) Script.Started = true;
        switch (Show)
        {
            case "comparison":
                state.OpenComparison();
                if (At is { } at && state.Comparison is { } player) player.Seek((at * player.Plan.Rate).Floor());
                break;
            case "play":
                state.OpenComparison();
                state.Comparison?.Play();
                break;
            case "export":
                ExportDialog.Open(state);
                break;
            case "import":
                ImportDialog.Open(state.FirstEmpty?.Index ?? 0, false, "https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=90");
                break;
            case "settings":
                SettingsDialog.Open(state);
                break;
            case "shortcuts":
                ShortcutsDialog.Open();
                break;
            case "crop":
                state.Lanes[0].Cropping = true;
                break;
            case "drop":
                state.Drop([state.Session[0].Parts[0].Path], 0);
                break;
        }
    }
}
