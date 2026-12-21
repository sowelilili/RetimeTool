using System.Buffers.Binary;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.Core.Export;

/// <summary>
/// The sound of a grid, sample by sample: every segment starts on the sample nearest to its instant,
/// a finished lane is silent, and the total never drifts because every position is worked out from
/// the start rather than added up.
/// </summary>
public sealed class AudioMixer : IDisposable
{
    private readonly List<Voice> _voices = [];
    private float[] _scratch = [];

    public AudioMixer(RenderPlan plan)
    {
        foreach (var lane in plan.Lanes)
        {
            // Choosing one lane's sound for the export is a clearer wish than its mute button, which
            // is mostly pressed to work on another lane in peace.
            double volume = plan.Settings.Audio switch
            {
                AudioChoice.Mix => lane.Muted ? 0 : lane.Volume,
                AudioChoice.Lane => lane.LaneIndex == plan.Settings.AudioLane ? lane.Volume : 0,
                _ => 0,
            };
            if (volume > 0 && lane.Schedule.Timing.Segments.Any(s => s.Source.HasAudio))
            {
                _voices.Add(new Voice(lane.Schedule.Timing, (float)volume));
            }
        }
    }

    /// <summary>One lane by itself, at full volume: the lane panels turn it down as it plays.</summary>
    public AudioMixer(LaneTiming timing)
    {
        if (timing.Segments.Any(s => s.Source.HasAudio)) _voices.Add(new Voice(timing, 1));
    }

    /// <summary>True when nothing in the plan makes a sound.</summary>
    public bool IsSilent => _voices.Count == 0;

    /// <summary>Fills interleaved stereo from an output sample position on.</summary>
    public void Read(long position, Span<float> into)
    {
        into.Clear();
        if (_scratch.Length < into.Length) _scratch = new float[into.Length];
        var scratch = _scratch.AsSpan(0, into.Length);
        foreach (var voice in _voices)
        {
            voice.Read(position, scratch);
            for (int i = 0; i < into.Length; i++) into[i] += scratch[i] * voice.Volume;
        }

        for (int i = 0; i < into.Length; i++) into[i] = Limit(into[i]);
    }

    /// <summary>Four loud games at once go over full scale: bend the peaks instead of cutting them flat.</summary>
    private static float Limit(float sample)
    {
        const float knee = 0.8f;
        float size = Math.Abs(sample);
        if (size <= knee) return sample;
        return Math.Sign(sample) * (knee + (1 - knee) * MathF.Tanh((size - knee) / (1 - knee)));
    }

    /// <summary>Writes the sound of the whole plan as a 16-bit WAV file, exactly as long as its frames.</summary>
    public void WriteWav(RenderPlan plan, string path, Action<double>? progress, CancellationToken cancel)
    {
        long samples = (plan.Duration * AudioReader.Rate).Round();
        long bytes = samples * AudioReader.Channels * 2;
        if (bytes > uint.MaxValue - 64) throw new MediaException("The comparison is too long for its sound to be mixed (over 6 hours)");

        using var file = new BufferedStream(File.Create(path), 1 << 18);
        file.Write(Header((uint)bytes));

        const int block = AudioReader.Rate / 4;
        var mix = new float[block * AudioReader.Channels];
        var raw = new byte[mix.Length * 2];
        for (long at = 0; at < samples; at += block)
        {
            cancel.ThrowIfCancellationRequested();
            int count = (int)Math.Min(block, samples - at) * AudioReader.Channels;
            Read(at, mix.AsSpan(0, count));
            for (int i = 0; i < count; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(i * 2), (short)Math.Clamp(MathF.Round(mix[i] * 32767), -32768, 32767));
            }

            file.Write(raw, 0, count * 2);
            progress?.Invoke((double)at / samples);
        }
    }

    private static byte[] Header(uint bytes)
    {
        var header = new byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), bytes + 36);
        "WAVEfmt "u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(22), AudioReader.Channels);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(24), AudioReader.Rate);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), AudioReader.Rate * AudioReader.Channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(32), AudioReader.Channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(34), 16);
        "data"u8.CopyTo(header.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40), bytes);
        return header;
    }

    public void Dispose()
    {
        foreach (var voice in _voices) voice.Dispose();
    }

    /// <summary>One lane's sound on the lane's own time.</summary>
    private sealed class Voice(LaneTiming timing, float volume) : IDisposable
    {
        private readonly Dictionary<SourceInfo, AudioReader> _readers = [];

        public float Volume { get; } = volume;

        public void Read(long position, Span<float> into)
        {
            int frames = into.Length / AudioReader.Channels;
            int done = 0;
            foreach (var segment in timing.Segments)
            {
                long start = (segment.Start * AudioReader.Rate).Round();
                long end = (segment.End * AudioReader.Rate).Round();
                long want = position + done;
                if (want >= end || want < start) continue;

                int count = (int)Math.Min(end - want, frames - done);
                var room = into.Slice(done * AudioReader.Channels, count * AudioReader.Channels);
                if (segment.Source.HasAudio)
                {
                    long from = (segment.Source.ClockOf(segment.In) * AudioReader.Rate).Round();
                    Reader(segment.Source).Read(from + (want - start), room);
                }
                else
                {
                    room.Clear();
                }

                done += count;
                if (done == frames) return;
            }

            into[(done * AudioReader.Channels)..].Clear();
        }

        private AudioReader Reader(SourceInfo source)
        {
            if (!_readers.TryGetValue(source, out var reader)) _readers[source] = reader = new AudioReader(source);
            return reader;
        }

        public void Dispose()
        {
            foreach (var reader in _readers.Values) reader.Dispose();
        }
    }
}
