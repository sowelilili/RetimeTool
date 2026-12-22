using RetimeTool.App.Panels;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.App;

/// <summary>What the command line asks of a run that nobody sits in front of.</summary>
public sealed class HeadlessRun
{
    private bool _placed;
    private bool _shown;
    private bool _always = true;
    private int _calm;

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

    /// <summary>
    /// Milliseconds every frame of a headless run takes longer, from the environment: what a machine
    /// without a graphics card is like, for the tests of the window.
    /// </summary>
    public int FrameDelay { get; } = int.TryParse(Environment.GetEnvironmentVariable("RETIMETOOL_FRAME_DELAY"), out int delay) ? Math.Clamp(delay, 0, 1000) : 0;

    /// <summary>Called on the render thread before every frame is drawn, for measuring.</summary>
    public Action<AppState>? EachFrame { get; init; }

    /// <summary>Told how many milliseconds each frame took to make, without the wait for the display.</summary>
    public Action<double>? FrameMade { get; init; }

    /// <summary>Nobody touches a headless window, so it goes by the clock and not by what there is to see.</summary>
    public bool AlwaysDraws
    {
        get => IsHeadless && _always;
        set => _always = value;
    }

    /// <summary>What the comparison had shown when it was last looked at.</summary>
    public string Comparison { get; private set; } = "none";

    /// <summary>Whole frames that have to be drawn with nothing left to do: a layout takes two to come to rest.</summary>
    private const int CalmFrames = 3;

    /// <summary>How much longer than asked a run may last to finish what it is doing, before it is given up as stuck.</summary>
    private const double Grace = 120;

    /// <summary>
    /// True when the time is up and nothing is left half done: how fast the machine is must not
    /// decide what a run comes to.
    /// </summary>
    /// <exception cref="TimeoutException">When it never comes to that.</exception>
    public bool IsOver(double elapsed)
    {
        if (elapsed >= ExitAfter + Grace) throw new TimeoutException("The window never came to rest");
        return elapsed >= ExitAfter && _shown && Script is not { IsDone: false } && _calm >= CalmFrames;
    }

    public void Tick(AppState state, double elapsed)
    {
        if (state.Comparison is { } playing)
        {
            Comparison = $"at {playing.Position} of {playing.Plan.TotalFrames}, {playing.Statistics.Shown} shown, {playing.Statistics.Late} late, error {playing.Error ?? "none"}, "
                         + string.Create(System.Globalization.CultureInfo.InvariantCulture, $"exact {playing.IsReady}, picture {ComparisonPanel.Picture.At.X:0.#} {ComparisonPanel.Picture.At.Y:0.#} {ComparisonPanel.Picture.Size.X:0.#} {ComparisonPanel.Picture.Size.Y:0.#}");
        }

        // Counted in frames, never in seconds: those of a slow machine are few.
        _calm = state.IsSettled ? _calm + 1 : 0;
        if (Script is not null)
        {
            if (Script.IsActing) _calm = 0;
            Script.MayGoOn = _calm >= CalmFrames;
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

        if (_shown || elapsed < ExitAfter * 0.3 || _calm < CalmFrames) return;
        _shown = true;
        _calm = 0;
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
