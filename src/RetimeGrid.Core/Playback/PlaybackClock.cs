using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using RetimeGrid.Core.Export;
using RetimeGrid.Core.Media;

namespace RetimeGrid.Core.Playback;

/// <summary>
/// Plays a mix through the default sound device and says how far it has been heard, which is the
/// time pictures are shown by. Without sound, or without a device, it is a plain clock.
/// </summary>
public sealed class PlaybackClock : IDisposable
{
    private readonly AudioMixer? _mixer;
    private readonly Stopwatch _watch = new();
    private readonly Task _opening;
    private readonly object _gate = new();
    private WasapiOut? _device;
    private Source? _source;
    private bool _disposed;
    private volatile bool _running;

    private double _heard;
    private double _heardAt;
    private double _last;

    /// <param name="mixer">Taken over, or null for silence.</param>
    /// <param name="start">Seconds into the mix to begin at.</param>
    public PlaybackClock(AudioMixer? mixer, double start = 0)
    {
        _mixer = mixer;
        if (mixer is null || mixer.IsSilent)
        {
            _opening = Task.CompletedTask;
            _watch.Start();
            _running = true;
            return;
        }

        // Opening a device can take a tenth of a second, which the window must not wait for.
        _opening = Task.Run(() => Open(mixer, start));
    }

    /// <summary>0 to 1, heard within a few hundredths of a second.</summary>
    public float Volume { get; set; } = 1;

    /// <summary>Seconds heard since the start; stands at zero until the device plays.</summary>
    public double Elapsed
    {
        get
        {
            if (!_running) return 0;
            double now = _watch.Elapsed.TotalSeconds;
            lock (_gate)
            {
                if (_device is null) return now;

                double heard;
                try
                {
                    heard = _device.GetPosition() / (double)_device.OutputWaveFormat.AverageBytesPerSecond;
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
                {
                    // Unplugged while playing: carry on by the clock from where it was.
                    heard = _heard + now - _heardAt;
                }

                if (heard != _heard)
                {
                    _heard = heard;
                    _heardAt = now;
                }

                // The device counts in steps of about 10 ms; the time since the last step smooths
                // them, and a time already given is never taken back.
                _last = Math.Max(_last, _heard + Math.Min(now - _heardAt, 0.03));
                return _last;
            }
        }
    }

    private void Open(AudioMixer mixer, double start)
    {
        WasapiOut? device = null;
        try
        {
            device = new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, latency: 60);
            _source = new Source(this, mixer, (long)(start * AudioReader.Rate));
            device.Init(_source);
            lock (_gate)
            {
                if (_disposed)
                {
                    device.Dispose();
                    return;
                }

                _device = device;
                device.Play();
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or NotSupportedException or MediaException)
        {
            // No device, or one that will not have us: silent pictures beat none.
            device?.Dispose();
            lock (_gate) _device = null;
        }

        _watch.Start();
        _running = true;
    }

    public void Dispose()
    {
        WasapiOut? device;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            device = _device;
            _device = null;
        }

        // Stopping waits for the device's thread, and the mixer is that thread's until it has stopped.
        _opening.ContinueWith(_ =>
        {
            device?.Dispose();
            _mixer?.Dispose();
        }, TaskScheduler.Default);
    }

    private sealed class Source(PlaybackClock owner, AudioMixer mixer, long position) : ISampleProvider
    {
        private long _position = position;
        private float _volume = owner.Volume;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioReader.Rate, AudioReader.Channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var into = buffer.AsSpan(offset, count);
            try
            {
                mixer.Read(_position, into);
            }
            catch (MediaException)
            {
                into.Clear();
            }

            _position += count / AudioReader.Channels;

            // Glide to a new volume over the block, or every step of the slider clicks.
            float target = owner.Volume, from = _volume;
            for (int i = 0; i < into.Length; i++) into[i] *= from + (target - from) * i / into.Length;
            _volume = target;
            return count;
        }
    }
}
