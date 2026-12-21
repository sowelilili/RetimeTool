namespace RetimeGrid.Core.Media;

/// <summary>
/// Keeps the frames around the playhead of one source decoded, on a thread of its own, so that
/// stepping, in either direction, finds the next picture already there.
/// <para>
/// The window says where the playhead is with <see cref="Request"/> and draws whatever
/// <see cref="Get"/> gives. A video can only be decoded forwards from a key frame, so holding Left
/// is served in runs: well before the playhead reaches the earliest kept frame, the run in front of
/// it is decoded in one go.
/// </para>
/// </summary>
public sealed class FrameServer : IDisposable
{
    /// <summary>Frames decoded ahead of the playhead in the direction it moves, and how many must be left before more are.</summary>
    private const int RunLength = 36;

    private const int RunMargin = 18;

    /// <summary>Kept on the side the playhead comes from, so that turning round is free.</summary>
    private const int Trail = 8;

    private readonly object _gate = new();
    private readonly SortedDictionary<int, VideoFrame> _frames = new();
    private readonly SourceInfo _source;
    private readonly DecodeMode _mode;

    /// <summary>How many pictures are kept, and how many of them a run may be.</summary>
    private readonly int _room;
    private readonly int _run;
    private readonly Thread _thread;

    /// <summary>Frames the file lists and the decoder could not give; asking again would only ask for ever.</summary>
    private readonly HashSet<int> _missing = [];

    private int _target;
    private int _direction = 1;
    private int _version;
    private VideoFrame? _glimpse;
    private bool _stop;

    /// <param name="budget">How many bytes of pictures to keep; a 1080p frame is about 3 MB.</param>
    public FrameServer(SourceInfo source, DecodeMode mode, long budget = 240L << 20)
    {
        _source = source;
        _mode = mode;

        // Never fewer than the shortest run and the trail together, or frames would push each other
        // out and be decoded again for ever; at 8K that is more than the budget, and has to be.
        long size = Math.Max(1, source.Width * source.Height * 3L / 2);
        _room = (int)Math.Clamp(budget / size, Trail + 8, 400);
        _run = Math.Min(RunLength, _room - Trail - 2);
        _thread = new Thread(Run) { IsBackground = true, Name = $"decode {source.Name}" };
        _thread.Start();
    }

    /// <summary>Why nothing is being decoded, or null.</summary>
    public string? Error { get; private set; }

    public bool IsHardware { get; private set; }

    /// <summary>Moves the playhead. The direction is worked out from where it was.</summary>
    public void Request(int frame)
    {
        frame = Math.Clamp(frame, 0, _source.FrameCount - 1);
        lock (_gate)
        {
            if (frame == _target) return;
            _direction = frame > _target ? 1 : -1;
            _target = frame;
            _version++;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// The picture for the playhead: the exact one when it is there, otherwise the closest thing to
    /// it that was decoded on the way. The caller disposes it.
    /// </summary>
    public VideoFrame? Get(out bool exact)
    {
        lock (_gate)
        {
            if (_frames.TryGetValue(_target, out var frame))
            {
                exact = true;
                return frame.Share();
            }

            exact = _missing.Contains(_target);
            if (exact) return Nearest()?.Share();
            return _glimpse?.Share();
        }
    }

    /// <summary>This frame if it is decoded; for measuring and for tests.</summary>
    public bool Has(int frame)
    {
        lock (_gate) return _frames.ContainsKey(frame);
    }

    private VideoFrame? Nearest() => _frames.Values.MinBy(f => Math.Abs(f.Index - _target));

    private void Run()
    {
        VideoDecoder? decoder = null;
        try
        {
            decoder = new VideoDecoder(_source, _mode);
            IsHardware = decoder.IsHardware;
            while (true)
            {
                int first, last, version;
                bool urgent;
                lock (_gate)
                {
                    while (!_stop && !NextRun(out _, out _, out _)) Monitor.Wait(_gate);
                    if (_stop) return;
                    NextRun(out first, out last, out urgent);
                    version = _version;
                }

                var given = new HashSet<int>();
                bool finished = decoder.Decode(first, last, frame =>
                {
                    given.Add(frame.Index);
                    Keep(frame);
                }, urgent ? Glimpse : null, () => Outdated(first, last, version));
                IsHardware = decoder.IsHardware;
                if (!finished) continue;

                lock (_gate)
                {
                    for (int i = first; i <= last; i++)
                    {
                        if (!given.Contains(i)) _missing.Add(i);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is MediaException or InvalidOperationException or OutOfMemoryException)
        {
            Error = ex.Message;
        }
        finally
        {
            decoder?.Dispose();
        }
    }

    /// <summary>What to decode next: the wanted frame first, then the run the playhead is moving into.</summary>
    private bool NextRun(out int first, out int last, out bool urgent)
    {
        int end = _source.FrameCount - 1;
        urgent = !Settled(_target);
        if (urgent)
        {
            // The frames just before it come with it for next to nothing, and the ones behind them
            // follow as a run of their own once this one is on the screen.
            first = Math.Max(0, _target - Trail);
            while (first < _target && Settled(first)) first++;
            last = _target;
            return true;
        }

        int run = _run;
        int margin = run / 2;
        if (_direction >= 0)
        {
            int reach = _target;
            while (reach < end && reach < _target + run && Settled(reach + 1)) reach++;
            first = reach + 1;
            last = Math.Min(end, _target + run);
            if (reach < end && reach < _target + margin) return true;
        }

        // Going back, and also when standing still at the end of a forward run: a cut is found by
        // going back and forth over it.
        int back = _target;
        int wanted = _direction < 0 ? run : Trail;
        while (back > 0 && back > _target - wanted && Settled(back - 1)) back--;
        first = Math.Max(0, _target - wanted);
        last = back - 1;
        return back > 0 && back > _target - (_direction < 0 ? margin : Trail) && last >= first;
    }

    private bool Settled(int frame) => _frames.ContainsKey(frame) || _missing.Contains(frame);

    /// <summary>True when the playhead has moved to a frame this run will not reach.</summary>
    private bool Outdated(int first, int last, int version)
    {
        lock (_gate)
        {
            if (_stop) return true;
            if (version == _version) return false;
            if (Settled(_target)) return Math.Abs(_target - first) > 4 * RunLength;
            return _target < first || _target > last + RunMargin;
        }
    }

    private void Keep(VideoFrame frame)
    {
        lock (_gate)
        {
            if (_stop || !_frames.TryAdd(frame.Index, frame))
            {
                frame.Dispose();
                return;
            }

            if (frame.Index == _target) SetGlimpse(null);

            while (_frames.Count > _room)
            {
                // The far end goes, and the side the playhead is moving away from is always farther.
                var low = _frames.First();
                var high = _frames.Last();
                int below = _target - low.Key, above = high.Key - _target;
                if (_direction > 0) below += Math.Min(below, RunLength);
                else above += Math.Min(above, RunLength);

                var gone = below >= above ? low : high;
                _frames.Remove(gone.Key);
                gone.Value.Dispose();
            }
        }
    }

    private void Glimpse(VideoFrame frame)
    {
        lock (_gate)
        {
            if (_stop) frame.Dispose();
            else SetGlimpse(frame);
        }
    }

    private void SetGlimpse(VideoFrame? frame)
    {
        _glimpse?.Dispose();
        _glimpse = frame;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_stop) return;
            _stop = true;
            Monitor.PulseAll(_gate);
        }

        // Never wait on the render thread for a decoder that is in the middle of something: the
        // thread frees its own decoder, and the pictures are freed here or by whoever still holds one.
        lock (_gate)
        {
            foreach (var frame in _frames.Values) frame.Dispose();
            _frames.Clear();
            SetGlimpse(null);
        }
    }
}
