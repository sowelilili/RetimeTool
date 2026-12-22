using RetimeTool.Core.Export;
using RetimeTool.Core.Media;

namespace RetimeTool.Core.Playback;

/// <summary>
/// Plays a plan on the screen with the renderer the export uses. A thread draws frames a little
/// ahead; the window takes the one that is due. When the machine cannot keep up, frames are passed
/// over and the time stays right.
/// </summary>
public sealed class ComparisonPlayer : IDisposable
{
    private const int Ahead = 10;

    private readonly RenderPlan _plan;
    private readonly DecodeMode _mode;
    private readonly bool _sound;
    private readonly object _gate = new();
    private readonly SortedDictionary<long, Canvas> _drawn = [];
    private readonly Stack<Canvas> _spare = new();
    private readonly Thread _thread;

    private PlaybackClock? _clock;
    private long _startedAt;
    private long _position;
    private long? _restart = 0;
    private bool _stop;

    public ComparisonPlayer(RenderPlan plan, DecodeMode mode, bool sound)
    {
        _plan = plan;
        _mode = mode;
        _sound = sound;
        for (int i = 0; i < Ahead + 1; i++) _spare.Push(new Canvas(plan.Layout.Width, plan.Layout.Height));
        _thread = new Thread(Run) { IsBackground = true, Name = "comparison" };
        _thread.Start();
    }

    public RenderPlan Plan => _plan;

    public bool IsPlaying => _clock is not null;

    public string? Error { get; private set; }

    /// <summary>Frames handed over so far, and how often the drawing fell so far behind that it had to jump.</summary>
    public (long Shown, int Jumps) Statistics { get; private set; }

    /// <summary>The output frame that is due.</summary>
    public long Position => _position;

    public void Play()
    {
        if (IsPlaying) return;
        if (_position >= _plan.TotalFrames - 1) Seek(0);
        _startedAt = _position;
        _clock = new PlaybackClock(_sound ? new AudioMixer(_plan) : null, _plan.Lanes[0].Schedule.TimeAt(_position).ToDouble());
    }

    public void Pause()
    {
        _clock?.Dispose();
        _clock = null;
    }

    public void Seek(long frame)
    {
        bool playing = IsPlaying;
        Pause();
        Move(Math.Clamp(frame, 0, _plan.TotalFrames - 1));
        if (playing) Play();
    }

    private void Move(long frame)
    {
        lock (_gate)
        {
            _position = frame;

            // What is already drawn, or about to be, needs no new start.
            if (_restart is null && _drawn.Count > 0 && frame >= _drawn.First().Key && frame <= _drawn.Last().Key + 60)
            {
                Trim();
                return;
            }

            _restart = frame;
            foreach (var canvas in _drawn.Values) _spare.Push(canvas);
            _drawn.Clear();
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Moves on with the clock and hands the frame that is due to <paramref name="show"/>, if one is
    /// drawn that was not shown before. The canvas is the player's and only good inside the call.
    /// </summary>
    public void Tick(ref long shown, Action<Canvas> show)
    {
        if (_clock is { } clock)
        {
            long due = _startedAt + (long)(clock.Elapsed * _plan.Rate.ToDouble());
            if (due >= _plan.TotalFrames - 1)
            {
                due = _plan.TotalFrames - 1;
                Pause();
            }

            lock (_gate)
            {
                _position = due;
                Trim();

                // Too slow a machine falls behind for good if every frame is drawn: jump ahead
                // instead, far enough that the new start is ready when its time comes.
                if (_restart is null && _drawn.Count > 0 && _drawn.Last().Key < due - _plan.Rate.ToDouble())
                {
                    Statistics = Statistics with { Jumps = Statistics.Jumps + 1 };
                    _restart = Math.Min(due + (long)(_plan.Rate.ToDouble() / 2), _plan.TotalFrames - 1);
                    Monitor.PulseAll(_gate);
                }
            }
        }

        lock (_gate)
        {
            // The frame itself, or the last one before it while it is still being drawn.
            long best = -1;
            foreach (long key in _drawn.Keys)
            {
                if (key <= _position) best = key;
            }

            if (best < 0 || best == shown) return;
            show(_drawn[best]);
            Statistics = Statistics with { Shown = Statistics.Shown + 1 };
            shown = best;
        }
    }

    /// <summary>True when the frame that is due is the one on the screen.</summary>
    public bool IsReady
    {
        get
        {
            lock (_gate) return _drawn.ContainsKey(_position);
        }
    }

    /// <summary>Gives back the canvases of frames that have gone by, all but the newest of them.</summary>
    private void Trim()
    {
        while (_drawn.Count > 1 && _drawn.Keys.Skip(1).First() <= _position)
        {
            var (key, canvas) = _drawn.First();
            _drawn.Remove(key);
            _spare.Push(canvas);
        }

        Monitor.PulseAll(_gate);
    }

    private void Run()
    {
        GridRenderer? renderer = null;
        try
        {
            while (true)
            {
                Canvas canvas;
                long? restart;
                lock (_gate)
                {
                    while (!_stop && _restart is null && (_spare.Count == 0 || renderer!.Position >= _plan.TotalFrames)) Monitor.Wait(_gate);
                    if (_stop) return;
                    restart = _restart;
                    _restart = null;
                    canvas = _spare.Pop();
                }

                if (restart is { } from)
                {
                    renderer?.Dispose();
                    renderer = null;
                    renderer = new GridRenderer(_plan, _mode, from);
                }

                long number = renderer!.Position;
                renderer.Next(canvas);
                lock (_gate)
                {
                    // Frames drawn before a jump that came meanwhile are of no use after it.
                    if (_stop || _restart is not null) _spare.Push(canvas);
                    else
                    {
                        _drawn[number] = canvas;
                        Trim();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is MediaException or InvalidOperationException)
        {
            Error = ex.Message;
        }
        finally
        {
            renderer?.Dispose();
            lock (_gate)
            {
                // Nobody draws from here on: the last of them is freed by whoever comes second.
                _threadEnded = true;
                if (_stop) FreeCanvases();
            }
        }
    }

    private bool _threadEnded;

    private void FreeCanvases()
    {
        foreach (var canvas in _drawn.Values) canvas.Dispose();
        _drawn.Clear();
        while (_spare.TryPop(out var canvas)) canvas.Dispose();
    }

    public void Dispose()
    {
        Pause();
        lock (_gate)
        {
            if (_stop) return;
            _stop = true;
            if (_threadEnded) FreeCanvases();
            Monitor.PulseAll(_gate);
        }
    }
}
