using FFmpeg.AutoGen;

namespace RetimeGrid.Core.Media;

/// <summary>
/// The sound of one source as 48 kHz stereo, read from any sample position. Positions are on the
/// file's own clock, the one its video timestamps are on, so sound asked for by a frame's time is
/// the sound of that frame. Where the file has none, there is silence of the right length.
/// </summary>
public sealed unsafe class AudioReader : IDisposable
{
    public const int Rate = 48000;
    public const int Channels = 2;

    /// <summary>
    /// Decoding starts this much earlier than asked: a block of AAC needs the one before it to come
    /// out right, and the first after a seek does not have it.
    /// </summary>
    private const double RunUp = 0.15;

    /// <summary>Timestamps wander by a sample or two; a real hole is longer than this.</summary>
    private const int Slack = Rate / 25;

    private readonly SourceInfo _source;
    private readonly double _tick;

    private AVFormatContext* _format;
    private AVCodecContext* _codec;
    private SwrContext* _resampler;
    private AVPacket* _packet;
    private AVFrame* _frame;

    // Decoded and not yet read: _ready[_from.._ready.Length] starts at sample _at.
    private float[] _ready = [];
    private int _from;
    private int _to;
    private long _at;
    private long _next = long.MinValue;
    private bool _ended;
    private bool _started;

    public AudioReader(SourceInfo source)
    {
        FFmpegLibrary.EnsureLoaded();
        if (!source.HasAudio) throw new MediaException($"{source.Name} has no sound");
        _source = source;
        try
        {
            _format = MediaProbe.OpenFormat(source.Path);
            if (source.AudioStream >= _format->nb_streams || _format->streams[source.AudioStream]->codecpar->sample_rate == 0)
            {
                FFmpegLibrary.Check(ffmpeg.avformat_find_stream_info(_format, null), $"Reading {source.Name}");
            }

            for (int i = 0; i < _format->nb_streams; i++)
            {
                if (i != source.AudioStream) _format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
            }

            AVStream* stream = _format->streams[source.AudioStream];
            _tick = FFmpegLibrary.ToRational(stream->time_base).ToDouble();
            AVCodec* decoder = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
            if (decoder is null) throw new MediaException($"{source.Name}: no decoder for its sound");
            _codec = ffmpeg.avcodec_alloc_context3(decoder);
            FFmpegLibrary.Check(ffmpeg.avcodec_parameters_to_context(_codec, stream->codecpar), $"Opening the sound of {source.Name}");
            _codec->pkt_timebase = stream->time_base;
            FFmpegLibrary.Check(ffmpeg.avcodec_open2(_codec, decoder, null), $"Opening the sound of {source.Name}");
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Fills <paramref name="into"/> (interleaved) with the samples from <paramref name="position"/>
    /// on. Reading on from where the last call stopped costs no seek.
    /// </summary>
    public void Read(long position, Span<float> into)
    {
        if (position != _next) Seek(position);

        int frames = into.Length / Channels;
        int done = 0;
        while (done < frames)
        {
            long want = position + done;
            if (_from >= _to && !Fill())
            {
                into[(done * Channels)..].Clear();
                break;
            }

            if (_from >= _to) continue;
            if (_at < want)
            {
                int skip = (int)Math.Min(want - _at, _to - _from);
                _from += skip;
                _at += skip;
                continue;
            }

            if (_at > want)
            {
                int silent = (int)Math.Min(_at - want, frames - done);
                into.Slice(done * Channels, silent * Channels).Clear();
                done += silent;
                continue;
            }

            int count = Math.Min(_to - _from, frames - done);
            _ready.AsSpan(_from * Channels, count * Channels).CopyTo(into[(done * Channels)..]);
            _from += count;
            _at += count;
            done += count;
        }

        _next = position + frames;
    }

    private void Seek(long position)
    {
        double seconds = Math.Max(0, (double)position / Rate - RunUp);
        long target = (long)(seconds / _tick);
        int result = ffmpeg.av_seek_frame(_format, _source.AudioStream, target, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0) ffmpeg.av_seek_frame(_format, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD);
        ffmpeg.avcodec_flush_buffers(_codec);
        CloseResampler();
        _from = _to = 0;
        _ended = false;
        _started = false;
    }

    /// <summary>Decodes one more block into the buffer. False when there are no more.</summary>
    private bool Fill()
    {
        while (!_ended)
        {
            ffmpeg.av_frame_unref(_frame);
            int result = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (result >= 0)
            {
                Resample();
                return true;
            }

            if (result != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                _ended = true;
                break;
            }

            ffmpeg.av_packet_unref(_packet);
            if (ffmpeg.av_read_frame(_format, _packet) < 0)
            {
                ffmpeg.avcodec_send_packet(_codec, null);
                continue;
            }

            if (_packet->stream_index == _source.AudioStream) ffmpeg.avcodec_send_packet(_codec, _packet);
        }

        return false;
    }

    private void Resample()
    {
        if (_resampler is null)
        {
            AVChannelLayout stereo;
            ffmpeg.av_channel_layout_default(&stereo, Channels);
            fixed (SwrContext** resampler = &_resampler)
            {
                FFmpegLibrary.Check(ffmpeg.swr_alloc_set_opts2(resampler, &stereo, AVSampleFormat.AV_SAMPLE_FMT_FLT, Rate,
                    &_frame->ch_layout, (AVSampleFormat)_frame->format, _frame->sample_rate, 0, null), "Preparing the sound");
            }

            FFmpegLibrary.Check(ffmpeg.swr_init(_resampler), "Preparing the sound");
        }

        int room = ffmpeg.swr_get_out_samples(_resampler, _frame->nb_samples);
        if (_ready.Length < room * Channels) _ready = new float[room * Channels];

        long pts = _frame->best_effort_timestamp;
        int count;
        fixed (float* into = _ready)
        {
            byte* plane = (byte*)into;
            count = ffmpeg.swr_convert(_resampler, &plane, room, _frame->extended_data, _frame->nb_samples);
        }

        // The timestamp places the first block; the ones after it follow on by counting samples,
        // until one says it belongs somewhere clearly else.
        long follows = _started ? _at + (_to - _from) : long.MinValue;
        if (pts != ffmpeg.AV_NOPTS_VALUE)
        {
            long stamped = (long)Math.Round(pts * _tick * Rate);
            if (!_started || Math.Abs(stamped - follows) > Slack) follows = stamped;
        }
        else if (!_started)
        {
            follows = 0;
        }

        _started = true;
        _from = 0;
        _to = Math.Max(0, count);
        _at = follows;
    }

    private void CloseResampler()
    {
        fixed (SwrContext** resampler = &_resampler) ffmpeg.swr_free(resampler);
    }

    public void Dispose()
    {
        CloseResampler();
        fixed (AVFrame** frame = &_frame) ffmpeg.av_frame_free(frame);
        fixed (AVPacket** packet = &_packet) ffmpeg.av_packet_free(packet);
        fixed (AVCodecContext** codec = &_codec) ffmpeg.avcodec_free_context(codec);
        fixed (AVFormatContext** format = &_format) ffmpeg.avformat_close_input(format);
    }
}
