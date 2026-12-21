using RetimeGrid.Core.Export;
using RetimeGrid.Core.Import;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Model;
using RetimeGrid.Core.Playback;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.App;

/// <summary>A download on its way into a lane.</summary>
public sealed class LaneDownload(DownloadRequest request, bool append)
{
    public DownloadRequest Request { get; } = request;

    public bool Append { get; } = append;

    public CancellationTokenSource Cancel { get; } = new();

    public DownloadProgress Progress { get; set; } = new("Starting", null, null, null);
}

/// <summary>A file being opened for a lane, and where it goes.</summary>
public sealed record LaneOpening(SourceLibrary.Entry Entry, bool Append, DownloadRequest? From);

/// <summary>
/// The part of a lane that is not in the project: where its playhead is, what is on its screen,
/// whether it plays. Render thread only.
/// </summary>
public sealed class LaneView(AppState state) : IDisposable
{
    /// <summary>The shortest stretch the timeline zooms in to, in seconds.</summary>
    private const double ClosestView = 0.25;

    private readonly Dictionary<SourceInfo, FrameServer> _servers = [];
    private (int, int, int) _madeFor = (-1, -1, -1);
    private PlayRun? _run;
    private PlaybackClock? _clock;
    private (SourceInfo Source, int Frame, bool Exact)? _shown;

    public int Index { get; set; }

    public Lane Lane => state.Session[Index];

    /// <summary>Null while the lane is empty or a file of it is not open.</summary>
    public LaneTimeline? Timeline { get; private set; }

    public LaneTiming? Timing { get; private set; }

    public int Place { get; private set; }

    public YuvTexture Texture { get; } = new();

    public bool HasPicture => _shown is not null;

    /// <summary>False while a nearby picture stands in for the one at the playhead.</summary>
    public bool IsExact => _shown is { Exact: true };

    /// <summary>What <see cref="IsExact"/> was when the lane was closed, for the summary of a headless run.</summary>
    public bool WasExact { get; private set; }

    public string? DecodeError => ActiveServer?.Error;

    public bool IsPlaying => _clock is not null;

    /// <summary>Picture gestures move the picture instead of the playhead.</summary>
    public bool Cropping { get; set; }

    /// <summary>The marked range, as places; the end is the first frame that would stay.</summary>
    public (int From, int Until)? Selection { get; private set; }

    public int? MarkFrom { get; private set; }

    public LaneDownload? Download { get; set; }

    /// <summary>True when the lane has a video or one is on its way.</summary>
    public bool IsUsed => !Lane.IsEmpty || Download is not null || Opening.Count > 0;

    /// <summary>What the timeline shows, in seconds.</summary>
    public double ViewStart { get; private set; }

    public double ViewSpan { get; private set; } = 1;

    /// <summary>Files on their way in, in order.</summary>
    public List<LaneOpening> Opening { get; } = [];

    private FrameServer? ActiveServer =>
        Timeline?.Locate(Place).Piece.Source is { } source && _servers.TryGetValue(source, out var server) ? server : null;

    // ------------------------------------------------------------------ keeping up

    public void Tick()
    {
        Refresh();
        if (Timeline is null)
        {
            Stop();
            return;
        }

        if (_clock is { } clock && _run is { } run)
        {
            clock.Volume = Lane.Muted ? 0 : (float)Lane.Volume;
            var (place, ended) = run.At(clock.Elapsed);
            Place = Timeline.Clamp(place);
            if (ended) Stop();
            Follow();
        }

        ShowPicture(Timeline);
    }

    private void Refresh()
    {
        var made = (state.Session.Version, state.Library.Version, Index);
        if (made == _madeFor) return;
        _madeFor = made;

        bool opened = Timeline is null;
        double before = Timeline?.Seconds ?? 0;
        Timeline = LaneTimeline.Of(Lane, state.Library.Open);
        Timing = LaneTiming.Of(Lane, state.Library.Open);
        if (Timeline is null)
        {
            _shown = null;
            Selection = null;
            MarkFrom = null;
            if (Lane.IsEmpty) Cropping = false;
            Release(null);
            return;
        }

        if (Math.Abs(Timeline.Seconds - before) > 1e-6)
        {
            // Another set of files: show all of it.
            ShowAll();
            Selection = null;
            MarkFrom = null;
        }

        // A project opens on the first frame of each run rather than of each file.
        Place = opened ? Timeline.Kept().Select(k => k.From).FirstOrDefault() : Timeline.Clamp(Place);
    }

    private void ShowPicture(LaneTimeline timeline)
    {
        var (piece, frame) = timeline.Locate(Place);
        frame = Math.Min(frame, piece.Source.FrameCount - 1);
        if (!_servers.TryGetValue(piece.Source, out var server))
        {
            Release(piece.Source);
            server = _servers[piece.Source] = new FrameServer(piece.Source, state.DecodeMode);
        }

        server.Request(frame);
        if (_shown is { Exact: true } done && done.Source == piece.Source && done.Frame == frame) return;

        using var picture = server.Get(out bool exact);
        if (picture is null) return;
        if (_shown is not { } shown || shown.Source != piece.Source || shown.Frame != picture.Index) Texture.Upload(picture);

        // The frame asked for, even if a damaged file gave its neighbour: it is as good as it gets.
        _shown = (piece.Source, exact ? frame : picture.Index, exact);
    }

    /// <summary>Keeps decoders only for the file being shown and one other, for going back and forth over a join.</summary>
    private void Release(SourceInfo? next)
    {
        var used = Timeline?.Pieces.Select(p => p.Source).ToHashSet() ?? [];
        foreach (var source in _servers.Keys.Where(s => !used.Contains(s)).ToList()) Remove(source);
        while (next is not null && _servers.Count > 1) Remove(_servers.Keys.First());

        void Remove(SourceInfo source)
        {
            _servers.Remove(source, out var server);
            server?.Dispose();
        }
    }

    /// <summary>Starts the decoders again, for a changed setting.</summary>
    public void ResetDecoders()
    {
        foreach (var server in _servers.Values) server.Dispose();
        _servers.Clear();
    }

    // ------------------------------------------------------------------ the playhead

    /// <summary>Moves the playhead and stops playing; the view follows it.</summary>
    public void Go(int place, bool follow = true)
    {
        if (Timeline is null) return;
        Stop();
        Place = Timeline.Clamp(place);
        if (follow) Follow();
    }

    public void Step(int frames) => Go(Place + frames);

    public void StepSeconds(int seconds)
    {
        if (Timeline is { } timeline) Go(timeline.StepSeconds(Place, seconds));
    }

    public void GoToStart()
    {
        if (Timeline is { } timeline && timeline.Kept().ToList() is { Count: > 0 } kept) Go(kept[0].From);
    }

    public void GoToEnd()
    {
        if (Timeline is { } timeline && timeline.Kept().ToList() is { Count: > 0 } kept) Go(kept[^1].Until);
    }

    public void TogglePlay()
    {
        if (IsPlaying)
        {
            Stop();
            return;
        }

        if (Timeline is not { } timeline) return;
        if (Place >= timeline.End) GoToStart();
        else if (timeline.Kept().ToList() is { Count: > 0 } kept && Place == kept[^1].Until) GoToStart();

        _run = timeline.PlayFrom(Place);
        _clock = new PlaybackClock(state.Silent ? null : new AudioMixer(_run.Timing)) { Volume = Lane.Muted ? 0 : (float)Lane.Volume };
    }

    public void Stop()
    {
        _clock?.Dispose();
        _clock = null;
        _run = null;
    }

    // ------------------------------------------------------------------ the timeline's window

    public void ShowAll()
    {
        ViewStart = 0;
        ViewSpan = Math.Max(ClosestView, Timeline?.Seconds ?? 1);
    }

    /// <summary>Zooms so that the instant under the cursor stays under it.</summary>
    public void Zoom(double factor, double around)
    {
        if (Timeline is not { } timeline) return;
        double span = Math.Clamp(ViewSpan * factor, Math.Min(ClosestView, timeline.Seconds), Math.Max(ClosestView, timeline.Seconds));
        ViewStart = around - (around - ViewStart) * span / ViewSpan;
        ViewSpan = span;
        Pan(0);
    }

    public void Pan(double seconds)
    {
        if (Timeline is { } timeline) ViewStart = Math.Clamp(ViewStart + seconds, 0, Math.Max(0, timeline.Seconds - ViewSpan));
    }

    /// <summary>Brings the playhead back into view when it has left it: a page on while playing, just enough otherwise.</summary>
    private void Follow()
    {
        if (Timeline is not { } timeline) return;
        double at = timeline.SecondsAt(Place), margin = ViewSpan * 0.06;
        if (at < ViewStart + margin) ViewStart = at - margin;
        else if (at > ViewStart + ViewSpan - margin) ViewStart = IsPlaying ? at - margin : at - ViewSpan + margin;
        else return;
        Pan(0);
    }

    // ------------------------------------------------------------------ edits

    private void Edit(int part, Part? next, string refusal)
    {
        if (next is null) state.Toast(NoticeKind.Warning, refusal);
        else state.Session.Apply(Index, LaneEdits.WithPart(Lane, part, next));
    }

    /// <summary>The frame at the playhead becomes the first one of its file that is shown.</summary>
    public void SetStart() => SetStart(Place);

    public void SetStart(int place)
    {
        if (Timeline?.Locate(place) is not { } at) return;
        Edit(at.Piece.Part, LaneEdits.SetStart(Lane.Parts[at.Piece.Part], at.Piece.Source.PtsOf(at.Frame)), "The end of the video cannot be the start");
    }

    /// <summary>The frame at the playhead becomes the end instant of its file.</summary>
    public void SetEnd() => SetEnd(Place);

    public void SetEnd(int place)
    {
        if (Timeline?.Locate(place) is not { } at) return;
        Edit(at.Piece.Part, LaneEdits.SetEnd(Lane.Parts[at.Piece.Part], at.Piece.Source.PtsOf(at.Frame)), "The first frame cannot be the end");
    }

    public void Mark(bool end)
    {
        if (Timeline is null) return;
        if (!end)
        {
            MarkFrom = Place;
            Selection = Selection is { } old && old.Until > Place ? (Place, old.Until) : null;
            return;
        }

        int from = MarkFrom ?? Selection?.From ?? -1;
        if (from < 0) state.Toast(NoticeKind.Info, "Mark where the cut begins first (A)");
        else if (Place <= from) state.Toast(NoticeKind.Warning, "The end of the cut has to be after its beginning");
        else Selection = (from, Place);
    }

    public void Select(int a, int b)
    {
        Selection = a == b ? null : (Math.Min(a, b), Math.Max(a, b));
        MarkFrom = null;
    }

    public void ClearSelection()
    {
        Selection = null;
        MarkFrom = null;
    }

    /// <summary>Takes the marked range out, through as many files as it covers.</summary>
    public void CutSelection()
    {
        if (Timeline is not { } timeline || Selection is not { } range)
        {
            state.Toast(NoticeKind.Info, "Mark a range first: Shift+drag on the timeline, or A and B at the playhead");
            return;
        }

        var parts = new List<Part>();
        foreach (var piece in timeline.Pieces)
        {
            var part = Lane.Parts[piece.Part];
            if (range.From < piece.EndFrame && range.Until > piece.FirstFrame)
            {
                var source = piece.Source;
                part = LaneEdits.Cut(part, source.PtsOf(Math.Max(0, range.From - piece.FirstFrame)), source.PtsOf(Math.Min(source.FrameCount, range.Until - piece.FirstFrame)));
            }

            if (part is not null) parts.Add(part);
        }

        if (parts.Count == 0)
        {
            state.Toast(NoticeKind.Warning, "That would cut away everything");
            return;
        }

        state.Session.Apply(Index, Lane with { Parts = new(parts) });
        ClearSelection();
        Go(range.From);
    }

    public void Restore(int place)
    {
        if (Timeline?.Locate(place) is not { } at) return;
        Edit(at.Piece.Part, LaneEdits.Restore(Lane.Parts[at.Piece.Part], at.Piece.Source.PtsOf(at.Frame)), string.Empty);
    }

    /// <summary>
    /// What a moderator needs to check a retime: which frames, when they are in the video, at what
    /// rate, and what it comes to.
    /// </summary>
    public string RetimeText()
    {
        if (Timing is not { } timing) return string.Empty;
        var text = new System.Text.StringBuilder();
        text.AppendLine($"{RenderPlan.Name(Lane, Index)}: {TimeText.Format(timing.Duration)}");
        foreach (var segment in timing.Segments)
        {
            var source = segment.Source;
            string rate = source.IsVariable ? $"variable rate, about {TimeText.Rate(source.Rate)} fps, timed by timestamps" : $"{TimeText.Rate(source.Rate)} fps";
            string end = segment.Out >= source.FrameCount ? "end of video" : $"frame {segment.Out}";
            text.AppendLine($"  {source.Name}: start {TimeText.Format(source.TimeOf(segment.In))} (frame {segment.In}), "
                            + $"end {TimeText.Format(source.TimeOf(segment.Out))} ({end}), {segment.Frames} frames, {rate}"
                            + (timing.Segments.Count > 1 ? $" = {TimeText.Format(segment.Length)}" : string.Empty));
        }

        return text.ToString().TrimEnd();
    }

    public void Dispose()
    {
        WasExact = IsExact;
        Stop();
        Download?.Cancel.Cancel();
        ResetDecoders();
        Texture.Dispose();
    }
}
