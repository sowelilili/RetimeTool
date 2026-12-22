using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core.Playback;

/// <summary>
/// Plays a plan on the screen. Every lane has a thread that keeps its pictures around the playhead
/// ready, cropped and scaled to its cell by the export's own scaler, and the window's thread puts
/// the frame that is due together with the export's own composer. A cell's picture is a ninth of a
/// 1080p frame, so there is room for seconds of them. When the machine cannot keep up, frames are
/// passed over and the time stays right.
/// </summary>
public sealed class ComparisonPlayer : IDisposable
{
    /// <summary>A second and more ahead, for the time it takes to get over a cut into the middle of a long group.</summary>
    private static readonly ServerSizes Sizes = new(72, 24, 4);

    /// <summary>How long Play waits for the first pictures before the time starts running without them.</summary>
    private const double Patience = 1.5;

    private readonly RenderPlan _plan;
    private readonly bool _sound;
    private readonly Canvas _canvas;
    private readonly LaneReel[] _reels;
    private readonly PictureServer<CellPicture>[] _servers;
    private readonly CellPicture?[] _pictures;
    private readonly Task<GridComposer> _composer;

    /// <summary>What is on the canvas: the frame, and which picture of each lane.</summary>
    private readonly int[] _places;
    private readonly int[] _composed;

    private PlaybackClock? _clock;
    private SteadyTime _steady = new();
    private long _pressed;
    private bool _starting;
    private long _startedAt;
    private bool _disposed;

    /// <param name="pool">Where the decoders come from and go to, or null to open its own.</param>
    /// <param name="changed">Called from other threads whenever there is something new to show.</param>
    public ComparisonPlayer(RenderPlan plan, DecodeMode mode, bool sound, DecoderPool? pool = null, Action? changed = null)
    {
        _plan = plan;
        _sound = sound;
        _canvas = new Canvas(plan.Layout.Width, plan.Layout.Height);
        _pictures = new CellPicture?[plan.Lanes.Count];
        _places = new int[plan.Lanes.Count];
        _composed = new int[plan.Lanes.Count];
        _reels = [.. plan.Lanes.Select(l => new LaneReel(l.Schedule, plan.Rate))];
        var together = new ServerGroup();
        _servers = [.. plan.Lanes.Select((l, i) => new CellServer(l, _reels[i], mode, Sizes, pool, changed, together))];

        // Finding a font for a name can take longer than a screen, so that is over before it is needed.
        _composer = Task.Run(() =>
        {
            var composer = new GridComposer(plan);
            composer.Compose(_canvas, 0, _ => null);
            composer.Compose(_canvas, plan.TotalFrames - 1, _ => null);
            changed?.Invoke();
            return composer;
        });
    }

    public RenderPlan Plan => _plan;

    public bool IsPlaying => _starting || _clock is not null;

    public string? Error => _servers.Select(s => s.Error).FirstOrDefault(e => e is not null);

    /// <summary>Frames put on the screen so far, and how often one was due while playing and its pictures were not there.</summary>
    public (long Shown, int Late) Statistics { get; private set; }

    /// <summary>The output frame that is due.</summary>
    public long Position { get; private set; }

    /// <summary>The output frame that is on the screen, or -1 before the first.</summary>
    public long ShownFrame { get; private set; } = -1;

    /// <summary>
    /// True when what is on the screen is, byte for byte, the frame the export draws; false while
    /// nearby pictures stand in for some that are still being decoded.
    /// </summary>
    public bool IsExact { get; private set; }

    /// <summary>How many frames of its video the farthest stand-in on the screen is off; 0 when it is exact.</summary>
    public int Off { get; private set; }

    /// <summary>True when the frame that is due is the one on the screen.</summary>
    public bool IsReady => IsExact && ShownFrame == Position;

    // ------------------------------------------------------------------ the playhead

    public void Play()
    {
        if (IsPlaying) return;
        if (Position >= _plan.TotalFrames - 1) Seek(0);
        _starting = true;
        _pressed = Environment.TickCount64;
    }

    public void Pause()
    {
        _starting = false;
        _clock?.Dispose();
        _clock = null;
    }

    public void Seek(long frame)
    {
        bool playing = IsPlaying;
        Pause();
        Position = Math.Clamp(frame, 0, _plan.TotalFrames - 1);
        if (playing) Play();
    }

    // ------------------------------------------------------------------ every screen

    /// <summary>
    /// Moves on with the clock and hands the frame that is due to <paramref name="show"/> when it
    /// was not shown before. The canvas is the player's and only good inside the call.
    /// </summary>
    public void Tick(Action<Canvas> show)
    {
        if (_disposed || !_composer.IsCompleted) return;
        if (_clock is { } clock) Follow(clock);
        for (int i = 0; i < _servers.Length; i++)
        {
            // A lane that is long over shows its time and needs no picture; near its end it is a step away from one.
            if (IsRunning(i, Position - Sizes.Trail)) _servers[i].Request(_reels[i].PlaceAt(Position), every: _clock is not null);
        }

        if (_clock is null)
        {
            if (!IsReady && Gather(Position, standIns: true)) Compose(Position, show);
            if (_starting && (IsReady || Environment.TickCount64 - _pressed > Patience * 1000)) StartClock();
            return;
        }

        // The frame itself, or the last one before it while its pictures are still on their way.
        if (ShownFrame == Position && IsExact) return;
        if (!HasAll(Position)) Statistics = Statistics with { Late = Statistics.Late + 1 };
        long oldest = IsExact ? Math.Max(ShownFrame + 1, Position - Sizes.Trail) : Math.Max(0, Position - Sizes.Trail);
        for (long frame = Position; frame >= oldest; frame--)
        {
            if (!HasAll(frame) || !Gather(frame, standIns: false)) continue;
            Compose(frame, show);
            break;
        }
    }

    private void StartClock()
    {
        _starting = false;
        _startedAt = Position;
        _steady = new SteadyTime();
        _clock = new PlaybackClock(_sound ? new AudioMixer(_plan) : null, _plan.Lanes[0].Schedule.TimeAt(Position).ToDouble());
    }

    private void Follow(PlaybackClock clock)
    {
        double frames = _startedAt + _steady.Read(clock.Elapsed) * _plan.Rate.ToDouble();
        long due = (long)frames;

        // When a screen lasts as long as a frame, the moment of reading may stay on the edge between
        // two for seconds: near enough to the next one is the next one.
        if (Math.Abs(frames - (Position + 1.5)) < 0.65) due = Position + 1;
        due = Math.Max(due, Position);
        Position = Math.Min(due, _plan.TotalFrames - 1);
        if (due >= _plan.TotalFrames - 1) Pause();
    }

    private bool IsRunning(int lane, long frame) => frame < _plan.Lanes[lane].Schedule.EndFrame;

    private bool HasAll(long frame)
    {
        for (int i = 0; i < _servers.Length; i++)
        {
            if (IsRunning(i, frame) && !_servers[i].Has(_reels[i].PlaceAt(frame))) return false;
        }

        return true;
    }

    /// <summary>Takes the lanes' pictures for a frame. False when one is not there, or when they are those already on the screen.</summary>
    private bool Gather(long frame, bool standIns)
    {
        bool exact = true, all = true;
        int off = 0;
        for (int i = 0; i < _servers.Length; i++)
        {
            _places[i] = -1;
            if (!IsRunning(i, frame)) continue;
            bool own = true;
            int wanted = _reels[i].PlaceAt(frame), place = wanted;
            _pictures[i] = standIns ? _servers[i].Get(out own, out place) : _servers[i].TryGet(place);
            if (_pictures[i] is null) all = false;
            if (!own) exact = false;
            _places[i] = place;
            if (!own) off = Math.Max(off, Math.Abs(place - wanted));
        }

        if (all && (frame != ShownFrame || exact != IsExact || !_places.AsSpan().SequenceEqual(_composed)))
        {
            IsExact = exact;
            Off = off;
            return true;
        }

        Release();
        return false;
    }

    private void Compose(long frame, Action<Canvas> show)
    {
        _composer.Result.Compose(_canvas, frame, lane => _pictures[lane]?.Canvas);
        Release();
        _places.CopyTo(_composed, 0);
        ShownFrame = frame;
        Statistics = Statistics with { Shown = Statistics.Shown + 1 };
        show(_canvas);
    }

    private void Release()
    {
        for (int i = 0; i < _pictures.Length; i++)
        {
            _pictures[i]?.Dispose();
            _pictures[i] = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Pause();
        foreach (var server in _servers) server.Dispose();
        _composer.ContinueWith(made =>
        {
            if (made.IsCompletedSuccessfully) made.Result.Dispose();
            _canvas.Dispose();
        }, TaskScheduler.Default);
    }

    /// <summary>One lane's pictures, scaled to its cell.</summary>
    private sealed class CellServer(RenderLane lane, LaneReel reel, DecodeMode mode, ServerSizes sizes, DecoderPool? pool, Action? changed, ServerGroup group)
        : PictureServer<CellPicture>(reel, mode, new CellMaker(lane), sizes, sizes.Run + sizes.Trail + 12, 0, pool, changed, $"compare lane {lane.LaneIndex + 1}", group);
}

/// <summary>
/// The kept frames of a lane, end to end: what the comparison shows of it. An output frame's picture
/// is looked up in the export's own schedule, never worked out a second way.
/// </summary>
internal sealed class LaneReel : IReel
{
    private readonly LaneSchedule _schedule;
    private readonly Rational _rate;
    private readonly List<(TimedSegment Segment, Stretch Stretch, bool Skips)> _stretches = [];

    public LaneReel(LaneSchedule schedule, Rational rate)
    {
        _schedule = schedule;
        _rate = rate;
        foreach (var segment in schedule.Timing.Segments)
        {
            // Only a video with more frames a second than the output has some that are never shown.
            bool skips = segment.Source.ConstantRate is { } own && own > rate;
            _stretches.Add((segment, new Stretch(segment.Source, segment.In, Count, Count + segment.Frames), skips));
            Count += segment.Frames;
        }
    }

    public int Count { get; }

    /// <summary>The place of the picture on screen at an output frame; after the lane's end, its last one.</summary>
    public int PlaceAt(long outputFrame)
    {
        var (segment, frame) = _schedule.At(Math.Clamp(outputFrame, 0, _schedule.EndFrame - 1));
        foreach (var (own, stretch, _) in _stretches)
        {
            if (ReferenceEquals(own, segment)) return stretch.PlaceOf(frame);
        }

        throw new InvalidOperationException("A schedule with a segment that is not its own");
    }

    public Stretch At(int place) => Find(place).Stretch;

    public bool IsShown(int place)
    {
        var (segment, stretch, skips) = Find(place);
        if (!skips) return true;
        int frame = stretch.FrameAt(place);
        long near = ((segment.Start + segment.Source.TimeOf(frame) - segment.Source.TimeOf(segment.In)) * _rate).Floor();
        for (long k = Math.Max(0, near - 1); k <= near + 1 && k < _schedule.EndFrame; k++)
        {
            if (_schedule.At(k) is var at && ReferenceEquals(at.Segment, segment) && at.Frame == frame) return true;
        }

        return false;
    }

    private (TimedSegment Segment, Stretch Stretch, bool Skips) Find(int place)
    {
        foreach (var found in _stretches)
        {
            if (place < found.Stretch.Until) return found;
        }

        return _stretches[^1];
    }
}

/// <summary>A frame as it stands in its cell. Its canvas goes back to be drawn on again when nobody needs it any more.</summary>
internal sealed class CellPicture(CanvasStock stock, Canvas canvas) : IShared<CellPicture>
{
    private int _references = 1;

    public Canvas Canvas { get; } = canvas;

    public CellPicture Share()
    {
        // Only ever called by someone who holds a reference, so the count cannot have reached zero.
        Interlocked.Increment(ref _references);
        return this;
    }

    public void Dispose()
    {
        if (Interlocked.Decrement(ref _references) == 0) stock.Return(Canvas);
    }
}

internal sealed class CellMaker(RenderLane lane) : IPictureMaker<CellPicture>
{
    private readonly PictureScaler _scaler = new();
    private readonly CanvasStock _stock = new(lane.Cell.Width, lane.Cell.Height);

    public CellPicture Make(VideoFrame frame)
    {
        using (frame)
        {
            var canvas = _stock.Take();
            _scaler.Draw(frame, lane.Crop, canvas);
            return new CellPicture(_stock, canvas);
        }
    }

    public void Dispose()
    {
        _scaler.Dispose();
        _stock.Close();
    }
}

/// <summary>Canvases of one size that are not in use. For any thread.</summary>
internal sealed class CanvasStock(int width, int height)
{
    private readonly Stack<Canvas> _free = new();
    private bool _closed;

    public Canvas Take()
    {
        lock (_free)
        {
            if (_free.TryPop(out var canvas)) return canvas;
        }

        return new Canvas(width, height);
    }

    public void Return(Canvas canvas)
    {
        lock (_free)
        {
            if (!_closed)
            {
                _free.Push(canvas);
                return;
            }
        }

        canvas.Dispose();
    }

    public void Close()
    {
        lock (_free)
        {
            _closed = true;
            while (_free.TryPop(out var canvas)) canvas.Dispose();
        }
    }
}
