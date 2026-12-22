namespace RetimeTool.Core.Media;

/// <summary>
/// Open decoders nobody is using just now. Opening one on the graphics card takes a tenth of a
/// second, moving an open one to another place in its file a few thousandths, so the lanes and the
/// comparison hand theirs to each other. For any thread.
/// </summary>
public sealed class DecoderPool : IDisposable
{
    /// <summary>A lane may have two files open, and there are four lanes.</summary>
    private const int Most = 8;

    /// <summary>How long to wait for a decoder that is about to be given back. Opening another takes about as long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(150);

    private readonly object _gate = new();
    private readonly List<VideoDecoder> _idle = [];
    private readonly List<SourceInfo> _promised = [];
    private bool _closed;

    public int Count
    {
        get
        {
            lock (_gate) return _idle.Count;
        }
    }

    /// <summary>A decoder for a file, wherever in it the last user left it.</summary>
    public VideoDecoder Rent(SourceInfo source, DecodeMode mode)
    {
        var until = DateTime.UtcNow + Patience;
        lock (_gate)
        {
            while (true)
            {
                int at = _idle.FindIndex(d => ReferenceEquals(d.Source, source) && d.Mode == mode);
                if (at >= 0)
                {
                    var found = _idle[at];
                    _idle.RemoveAt(at);
                    return found;
                }

                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || !_promised.Contains(source)) break;
                Monitor.Wait(_gate, left);
            }
        }

        return new VideoDecoder(source, mode);
    }

    /// <summary>Says that a decoder for this file is coming back in a moment, and is worth waiting for.</summary>
    internal void Promise(SourceInfo source)
    {
        lock (_gate) _promised.Add(source);
    }

    /// <summary>The promise is kept, or cannot be.</summary>
    internal void Settle(SourceInfo source)
    {
        lock (_gate)
        {
            _promised.Remove(source);
            Monitor.PulseAll(_gate);
        }
    }

    public void Return(VideoDecoder decoder)
    {
        VideoDecoder? tooMany = null;
        lock (_gate)
        {
            if (_closed)
            {
                tooMany = decoder;
            }
            else
            {
                _idle.Add(decoder);
                if (_idle.Count > Most)
                {
                    tooMany = _idle[0];
                    _idle.RemoveAt(0);
                }

                Monitor.PulseAll(_gate);
            }
        }

        tooMany?.Dispose();
    }

    /// <summary>Closes what is idle, and with it the files.</summary>
    public void Clear()
    {
        List<VideoDecoder> gone;
        lock (_gate)
        {
            gone = [.. _idle];
            _idle.Clear();
        }

        foreach (var decoder in gone) decoder.Dispose();
    }

    public void Dispose()
    {
        lock (_gate) _closed = true;
        Clear();
    }
}
