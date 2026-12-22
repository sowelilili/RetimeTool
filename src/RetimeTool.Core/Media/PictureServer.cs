using System.Diagnostics;

namespace RetimeTool.Core.Media;

/// <summary>Something counted: whoever keeps one calls <see cref="Share"/>, and everyone calls Dispose once for what they were given.</summary>
public interface IShared<out T> : IDisposable
{
    T Share();
}

/// <summary>Frames of one file that follow each other, and the places they have among all that are served.</summary>
/// <param name="From">The place of <paramref name="First"/>.</param>
/// <param name="Until">The first place after them.</param>
public sealed record Stretch(SourceInfo Source, int First, int From, int Until)
{
    public int FrameAt(int place) => First + place - From;

    public int PlaceOf(int frame) => From + frame - First;
}

/// <summary>What a <see cref="PictureServer{T}"/> serves: places from 0 on, each a frame of some file.</summary>
public interface IReel
{
    int Count { get; }

    Stretch At(int place);

    /// <summary>False for a frame that nobody will ever ask for, so that it is not made for nothing.</summary>
    bool IsShown(int place);
}

/// <summary>Makes what is kept of a decoded frame. Used and disposed on the server's own thread.</summary>
public interface IPictureMaker<out T> : IDisposable
{
    /// <summary>Takes the frame over.</summary>
    T Make(VideoFrame frame);
}

/// <summary>
/// Servers whose pictures are only of use together. While one of them is without the picture that is
/// wanted now, the others leave the graphics card to it instead of working ahead.
/// </summary>
public sealed class ServerGroup
{
    private int _waiting;

    internal bool IsWaiting => Volatile.Read(ref _waiting) > 0;

    internal void Wait(bool waits) => Interlocked.Add(ref _waiting, waits ? 1 : -1);
}

/// <param name="Run">Pictures made ahead of the playhead in the direction it moves.</param>
/// <param name="Trail">Kept on the side the playhead comes from, so that turning round is free.</param>
/// <param name="Before">Those just before a wanted one that are made on the way to it.</param>
public sealed record ServerSizes(int Run, int Trail, int Before);

/// <summary>
/// Keeps the pictures around a playhead decoded, on a thread of its own, so that stepping, in
/// either direction, finds the next one already there.
/// <para>
/// The window says where the playhead is with <see cref="Request"/>, on every screen, and draws
/// whatever <see cref="Get"/> gives. A video can only be decoded forwards from a key frame, so going
/// back is served in runs: well before the playhead reaches the earliest kept picture, the run in
/// front of it is decoded in one go.
/// </para>
/// <para>
/// Under a playhead that moves faster than its pictures can be made, the newest wish counts: a run
/// that will not come by it any more is given up, but never before it has given one picture, or a
/// fast hand would see none at all. On the way to a far frame a picture is let through every now
/// and then, and going fast only every second, third or so is made. All of them are kept under
/// their own numbers, so a stand-in is never taken for the picture that was asked for.
/// </para>
/// </summary>
public class PictureServer<T> : IDisposable where T : class, IShared<T>
{
    /// <summary>How often a picture is let through on the way to the wanted one.</summary>
    private static readonly TimeSpan GlimpseEvery = TimeSpan.FromMilliseconds(25);

    /// <summary>A playhead that has not moved for this long has stopped.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(40);

    private const double Screens = 60;

    /// <summary>Faster than this, no run is worth making: it is one far frame after another.</summary>
    private const int WidestStride = 8;

    private sealed class Run(Stretch stretch, int first, int last, int stride, bool urgent, int version)
    {
        public Stretch Stretch { get; } = stretch;

        public int First { get; } = first;

        public int Last { get; } = last;

        public int Stride { get; } = stride;

        /// <summary>The wanted picture itself is in it, and nothing near enough is there meanwhile.</summary>
        public bool Urgent { get; } = urgent;

        public int Version { get; } = version;

        /// <summary>The place after the last one the decoder came by.</summary>
        public int Reached { get; set; } = first;

        /// <summary>The place after the decoder's last frame, which is in front of the run while it is on the way to it.</summary>
        public int Passed { get; set; } = int.MinValue;

        /// <summary>Something new came of it, so it may be given up.</summary>
        public bool Gave { get; set; }
    }

    private readonly object _gate = new();
    private readonly SortedList<int, T> _pictures = [];
    private readonly IReel _reel;
    private readonly DecodeMode _mode;
    private readonly DecoderPool? _pool;
    private readonly IPictureMaker<T> _maker;
    private readonly Action? _changed;
    private readonly ServerSizes _sizes;
    private readonly ServerGroup? _group;
    private readonly Thread _thread;

    /// <summary>The decoders in use, the last used one last. Only the thread's.</summary>
    private readonly List<VideoDecoder> _decoders = [];

    /// <summary>Places for which the file has no picture at all; asking again would only ask for ever.</summary>
    private readonly HashSet<int> _missing = [];

    /// <summary>The files a decoder is held for, and whether the pool has been told that they are coming back.</summary>
    private readonly HashSet<SourceInfo> _held = [];
    private bool _promised;

    private int _room;
    private int _target;
    private int _direction = 1;
    private int _version;
    private int _stride = 1;
    private int _misses;
    private bool _ample;
    private double _speed;
    private long _moved;
    private long _made;
    private bool _resting;
    private bool _disposed;

    /// <summary>The thread is to end, or has ended on an error.</summary>
    private bool _stop;

    /// <summary>The group has been told that the wanted picture is not there.</summary>
    private bool _waits;

    /// <param name="room">How many pictures are kept.</param>
    /// <param name="changed">Called from the server's thread whenever there is a new picture.</param>
    protected PictureServer(IReel reel, DecodeMode mode, IPictureMaker<T> maker, ServerSizes sizes, int room, int start, DecoderPool? pool, Action? changed, string name, ServerGroup? group = null)
    {
        _group = group;
        _reel = reel;
        _mode = mode;
        _maker = maker;
        _sizes = sizes;
        _pool = pool;
        _changed = changed;
        _target = Math.Clamp(start, 0, reel.Count - 1);
        Room = room;
        _thread = new Thread(Work) { IsBackground = true, Name = name };
        _thread.Start();
    }

    /// <summary>Why nothing is being decoded, or null.</summary>
    public string? Error { get; private set; }

    public bool IsHardware { get; private set; }

    /// <summary>How many pictures are kept; never fewer than the shortest run and what lies around it, or they would push each other out for ever.</summary>
    protected int Room
    {
        get => _room;
        set
        {
            List<T> gone = [];
            lock (_gate)
            {
                _room = Math.Max(value, _sizes.Trail + 8);
                MakeRoom(gone);
                Monitor.PulseAll(_gate);
            }

            foreach (var picture in gone) picture.Dispose();
        }
    }

    /// <summary>A run fits into the room beside the trail.</summary>
    private int RunLength => Math.Min(_sizes.Run, _room - _sizes.Trail - 2);

    // ------------------------------------------------------------------ the window's side

    /// <summary>
    /// Moves the playhead; to be called on every screen, moved or not. The direction and the speed
    /// are worked out from where it was.
    /// </summary>
    /// <param name="every">Every single picture is wanted, however fast they go by: for playing.</param>
    public void Request(int place, bool every = false)
    {
        place = Math.Clamp(place, 0, _reel.Count - 1);
        long now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            var since = Stopwatch.GetElapsedTime(_moved, now);
            bool woken = _resting;
            _resting = false;
            Promise(false);
            if (place == _target)
            {
                if (ComeToRest() || woken) Monitor.PulseAll(_gate);
                return;
            }

            int by = Math.Abs(place - _target);
            _speed = since > 4 * Rest ? 0 : _speed + (by / Math.Max(0.004, since.TotalSeconds) - _speed) * 0.4;
            _misses = _pictures.ContainsKey(_target) ? Math.Max(0, _misses - 1) : _misses + 1;
            _direction = place > _target ? 1 : -1;
            _target = place;
            _moved = now;
            _version++;

            // Only for a hand that is too fast: whoever can be given every picture is. Going forwards
            // not too fast, the decoder is only late from getting there, and catches up.
            double skips = _speed / Screens;
            int patience = _direction > 0 && skips < 4 ? 20 : 3;
            if (every || skips < 1.6) _stride = 1;
            else if (_stride > 1 && _ample) _stride--;
            else if (_misses >= patience) _stride = (int)Math.Clamp(Math.Round(skips), Math.Max(2, _stride), WidestStride);
            if (_stride == 1 && _ample) _misses = 0;
            _ample = false;
            TellGroup();
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Every picture counts again once the playhead has stopped. The thread looks for itself as well,
    /// so that the exact picture comes even if nobody asks a second time.
    /// </summary>
    private bool ComeToRest()
    {
        if (Stopwatch.GetElapsedTime(_moved) <= Rest) return false;
        _speed = _misses = 0;
        if (_stride == 1) return false;
        _stride = 1;
        _version++;
        return true;
    }

    /// <summary>
    /// The picture for the playhead: the exact one when it is there, otherwise the closest to it
    /// that there is. The caller disposes it.
    /// </summary>
    public T? Get(out bool exact) => Get(out exact, out _);

    /// <param name="place">Whose picture it is.</param>
    public T? Get(out bool exact, out int place)
    {
        lock (_gate)
        {
            int at = Nearest(_target);
            place = at < 0 ? -1 : _pictures.Keys[at];
            exact = place == _target || _missing.Contains(_target);
            return at < 0 ? null : _pictures.Values[at].Share();
        }
    }

    /// <summary>The picture of this very place, or null when it is not there.</summary>
    public T? TryGet(int place)
    {
        lock (_gate)
        {
            int at = _missing.Contains(place) ? Nearest(place) : _pictures.IndexOfKey(place);
            return at < 0 ? null : _pictures.Values[at].Share();
        }
    }

    public bool Has(int place)
    {
        lock (_gate) return _pictures.ContainsKey(place) || _missing.Contains(place);
    }

    /// <summary>
    /// Lets go of the pictures and gives the decoder to whoever needs one, until the next
    /// <see cref="Request"/>.
    /// </summary>
    public void Pause()
    {
        lock (_gate)
        {
            if (_resting || _stop) return;
            _resting = true;
            Promise(true);
            TellGroup();
            Monitor.PulseAll(_gate);
        }
    }

    // ------------------------------------------------------------------ the thread

    private void Work()
    {
        bool returns = true;
        try
        {
            while (true)
            {
                Run? run = null;
                lock (_gate)
                {
                    while (!_stop && !_resting)
                    {
                        ComeToRest();
                        run = Next();
                        bool later = run is { Urgent: false } && OthersWait;
                        if (later) run = null;
                        if (run is not null) break;

                        // All there is to do at this pace is done, so it may be done more finely.
                        if (!later && !Leaps) _ample = true;

                        // The others do not say when they have got theirs, so that is looked up.
                        if (later) Monitor.Wait(_gate, 5);
                        else if (_stride > 1) Monitor.Wait(_gate, Rest);
                        else Monitor.Wait(_gate);
                    }

                    if (_stop) return;
                }

                if (run is null) GiveBack();
                else Decode(run);
            }
        }
        catch (Exception ex) when (ex is MediaException or InvalidOperationException or OutOfMemoryException)
        {
            Error = ex.Message;
            returns = false;
            lock (_gate)
            {
                _stop = true;
                TellGroup();
            }

            _changed?.Invoke();
        }
        finally
        {
            LetGo(returns);
            _maker.Dispose();
        }
    }

    private void GiveBack()
    {
        List<T> gone;
        lock (_gate)
        {
            gone = [.. _pictures.Values];
            _pictures.Clear();
        }

        foreach (var picture in gone) picture.Dispose();
        LetGo(returns: true);
        lock (_gate)
        {
            while (_resting && !_stop) Monitor.Wait(_gate);
        }
    }

    private void LetGo(bool returns)
    {
        foreach (var decoder in _decoders)
        {
            if (returns && _pool is not null) _pool.Return(decoder);
            else decoder.Dispose();
        }

        _decoders.Clear();
        lock (_gate)
        {
            Promise(false);
            _held.Clear();
        }
    }

    private bool OthersWait => !_waits && _group is { IsWaiting: true };

    private void TellGroup()
    {
        bool waits = !_stop && !_resting && !Settled(_target);
        if (waits == _waits) return;
        _waits = waits;
        _group?.Wait(waits);
    }

    private void Promise(bool given)
    {
        if (_promised == given) return;
        _promised = given;
        foreach (var source in _held)
        {
            if (given) _pool?.Promise(source);
            else _pool?.Settle(source);
        }
    }

    private VideoDecoder DecoderFor(SourceInfo source)
    {
        int at = _decoders.FindIndex(d => ReferenceEquals(d.Source, source));
        VideoDecoder decoder;
        if (at >= 0)
        {
            decoder = _decoders[at];
            _decoders.RemoveAt(at);
        }
        else
        {
            // One for the file being shown and one other, for going back and forth over a join.
            if (_decoders.Count > 1)
            {
                var oldest = _decoders[0];
                _decoders.RemoveAt(0);
                lock (_gate) Hold(oldest.Source, false);
                if (_pool is not null) _pool.Return(oldest);
                else oldest.Dispose();
            }

            decoder = _pool?.Rent(source, _mode) ?? new VideoDecoder(source, _mode);
            lock (_gate) Hold(source, true);
        }

        _decoders.Add(decoder);
        return decoder;
    }

    private void Hold(SourceInfo source, bool held)
    {
        bool promised = _promised;
        Promise(false);
        if (held) _held.Add(source);
        else _held.Remove(source);
        Promise(promised);
    }

    private void Decode(Run run)
    {
        var stretch = run.Stretch;
        var decoder = DecoderFor(stretch.Source);
        T? last = null;
        int lastPlace = -1;
        try
        {
            int gap = run.First;
            bool finished = decoder.Decode(stretch.FrameAt(run.First), stretch.FrameAt(run.Last), frame =>
            {
                int place = stretch.PlaceOf(frame.Index);
                var picture = _maker.Make(frame);
                last?.Dispose();
                last = picture.Share();
                lastPlace = place;

                // Places the decoder passed over without giving them, which is damage in the file:
                // the next picture there is stands in for them, as it does in the export.
                for (int i = gap; i < Math.Min(place, run.Last + 1); i++)
                {
                    if (IsWanted(run, i)) Keep(run, i, picture.Share());
                }

                if (place < stretch.Until) Keep(run, place, picture);
                else picture.Dispose();
            }, frame =>
            {
                int place = stretch.PlaceOf(frame.Index);
                Keep(run, place, _maker.Make(frame));
            }, () => IsOutdated(run), index =>
            {
                int place = stretch.PlaceOf(index);
                gap = run.Reached;
                run.Reached = run.Passed = place + 1;
                for (int i = gap; i <= Math.Min(place, run.Last); i++)
                {
                    if (IsWanted(run, i)) return true;
                }

                return false;
            }, index => IsWorthAGlimpse(run, stretch.PlaceOf(index)));
            IsHardware = decoder.IsHardware;
            if (finished) FillTheEnd(run, decoder, lastPlace == run.Reached - 1 ? last : null);
        }
        finally
        {
            last?.Dispose();
        }
    }

    /// <summary>The file ended before the run did: its last picture is held for what is left, as in the export.</summary>
    private void FillTheEnd(Run run, VideoDecoder decoder, T? last)
    {
        var stretch = run.Stretch;
        T? held = last?.Share();
        try
        {
            for (int i = run.Reached; i <= run.Last; i++)
            {
                if (!IsWanted(run, i) || Has(i)) continue;
                for (int back = 60; held is null; back *= 10)
                {
                    int from = Math.Max(stretch.First, stretch.FrameAt(run.First) - back);
                    decoder.Decode(from, stretch.FrameAt(run.Last), frame =>
                    {
                        held?.Dispose();
                        held = _maker.Make(frame);
                    });
                    if (from == stretch.First) break;
                }

                if (held is not null)
                {
                    Keep(run, i, held.Share());
                }
                else
                {
                    lock (_gate)
                    {
                        _missing.Add(i);
                        TellGroup();
                    }

                    _changed?.Invoke();
                }
            }
        }
        finally
        {
            held?.Dispose();
        }
    }

    private bool IsWanted(Run run, int place)
    {
        lock (_gate) return !Settled(place) && (place % run.Stride == 0 || place == _target || (run.Urgent && place == run.Last)) && (place == _target || _reel.IsShown(place));
    }

    /// <summary>
    /// A picture from before the run, on the way to it: the first after a jump, and then one every
    /// now and then, as long as they are closer to the playhead than what is there.
    /// </summary>
    private bool IsWorthAGlimpse(Run run, int place)
    {
        lock (_gate)
        {
            run.Passed = place + 1;
            if (place < run.Stretch.From || Settled(place)) return false;
            if (place == _target) return true;
            if (Nearest(_target) is >= 0 and var at && Math.Abs(_pictures.Keys[at] - _target) <= Math.Abs(place - _target))
            {
                // The playhead has turned to where this run only leads away from.
                if (place > _target) run.Gave = true;
                return false;
            }

            return !run.Gave || (run.Urgent && Stopwatch.GetElapsedTime(_made) > GlimpseEvery);
        }
    }

    private void Keep(Run run, int place, T picture)
    {
        List<T> gone = [];
        lock (_gate)
        {
            _made = Stopwatch.GetTimestamp();
            run.Gave = true;
            if (_stop || _resting || !_pictures.TryAdd(place, picture)) gone.Add(picture);
            TellGroup();
            MakeRoom(gone);
        }

        // Freeing some megabytes takes its time, which the window does not wait for.
        foreach (var old in gone) old.Dispose();
        _changed?.Invoke();
    }

    private void MakeRoom(List<T> gone)
    {
        while (_pictures.Count > _room)
        {
            // Going fast, those in between are of no use, and would push out the ones that are.
            if (_stride > 1 && Between() is >= 0 and var between)
            {
                gone.Add(_pictures.Values[between]);
                _pictures.RemoveAt(between);
                continue;
            }

            // The far end goes, and the side the playhead is moving away from is always farther.
            int below = _target - _pictures.Keys[0], above = _pictures.Keys[^1] - _target;
            if (_direction > 0) below += Math.Min(below, _sizes.Run);
            else above += Math.Min(above, _sizes.Run);
            int at = below >= above ? 0 : _pictures.Count - 1;
            gone.Add(_pictures.Values[at]);
            _pictures.RemoveAt(at);
        }
    }

    private int Between()
    {
        for (int i = 0; i < _pictures.Count; i++)
        {
            if (_pictures.Keys[i] % _stride != 0 && _pictures.Keys[i] != _target) return i;
        }

        return -1;
    }

    // ------------------------------------------------------------------ what to do next

    /// <summary>Too fast for runs of any stride.</summary>
    private bool Leaps => _speed > Screens * WidestStride * 1.25;

    /// <summary>The wanted picture first, then the run the playhead is moving into; null when all is there.</summary>
    private Run? Next()
    {
        int end = _reel.Count - 1, stride = _stride, length = RunLength;
        if (!(stride == 1 ? Settled(_target) : IsNear(_target, stride)))
        {
            // The ones just before it come with it for little, and the ones behind them follow as a
            // run of their own once this one is on the screen. A hand on its way back is not there
            // any more by then: it is met by a whole run, thin as it may be.
            var stretch = _reel.At(_target);
            int before = stride == 1 ? _sizes.Before : _direction < 0 ? length * stride : 0;
            int first = Math.Max(stretch.From, _target - before);

            first = Math.Max(first, KeyOf(stretch, _target));
            while (first < _target && Settled(first)) first++;
            return new Run(stretch, first, _target, stride, true, _version);
        }

        // Where a leap ends nobody knows, so nothing is made ahead of it.
        if (stride > 1 && Leaps) return null;

        if (_direction >= 0)
        {
            int until = (int)Math.Min(end, _target + (long)length * stride), reach = _target;
            while (reach < until && Fine(reach + 1)) reach++;
            if (reach < until && reach < Math.Min(end, until - Math.Min(6, length / 2) * stride))
            {
                var stretch = _reel.At(reach + 1);
                return new Run(stretch, reach + 1, Math.Min(until, stretch.Until - 1), stride, false, _version);
            }
        }

        // Going back, and also when standing still at the end of a forward run: a cut is found by
        // going back and forth over it.
        int wanted = _direction < 0 ? length * stride : _sizes.Trail, back = _target, low = Math.Max(0, _target - wanted);
        while (back > low && Fine(back - 1)) back--;
        if (back <= low || (_direction < 0 && back <= _target - wanted / 2)) return null;
        var behind = _reel.At(back - 1);
        return new Run(behind, Math.Max(low, KeyOf(behind, back - 1)), back - 1, stride, false, _version);

        bool Fine(int place) => place % stride != 0 || Settled(place) || !_reel.IsShown(place);
    }

    /// <summary>
    /// The first place of the group a place is in. A run back stops there: the group before it has to
    /// be decoded from its own key frame in any case, and the pictures nearest to the playhead come first.
    /// </summary>
    private static int KeyOf(Stretch stretch, int place) => Math.Max(stretch.From, stretch.PlaceOf(stretch.Source.KeyFrameFor(stretch.FrameAt(place))));

    private bool Settled(int place) => _pictures.ContainsKey(place) || _missing.Contains(place);

    private bool IsNear(int place, int stride) => Settled(place) || (Nearest(place) is >= 0 and var at && Math.Abs(_pictures.Keys[at] - place) < stride);

    /// <summary>Where in the list the closest picture is, or -1.</summary>
    private int Nearest(int place)
    {
        var keys = _pictures.Keys;
        if (keys.Count == 0) return -1;
        int low = 0, high = keys.Count - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (keys[middle] < place) low = middle + 1;
            else high = middle;
        }

        return low > 0 && place - keys[low - 1] <= Math.Abs(keys[low] - place) ? low - 1 : low;
    }

    /// <summary>True when the run is of no use for where the playhead is now.</summary>
    private bool IsOutdated(Run run)
    {
        lock (_gate)
        {
            if (_stop || _resting) return true;
            if (!run.Urgent && OthersWait) return true;
            if (run.Version == _version || (run.Urgent && !run.Gave)) return false;
            if (IsNear(_target, _stride)) return Math.Abs((long)_target - run.First) > 4L * _sizes.Run * run.Stride;

            // Behind the decoder or after the run there is no loss in starting again: the decoder
            // carries on from where it is when that is the shortest way.
            return _target < run.Passed || _target > run.Last;
        }
    }

    public void Dispose()
    {
        List<T> gone;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (!_stop) Promise(true);
            _stop = true;
            TellGroup();
            gone = [.. _pictures.Values];
            _pictures.Clear();
            Monitor.PulseAll(_gate);
        }

        // Never wait on the render thread for a decoder that is in the middle of something: the
        // thread gives back its own, and the pictures are freed here or by whoever still holds one.
        foreach (var picture in gone) picture.Dispose();
    }
}
