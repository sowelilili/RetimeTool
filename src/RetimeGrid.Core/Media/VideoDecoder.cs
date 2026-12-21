using FFmpeg.AutoGen;

namespace RetimeGrid.Core.Media;

public enum DecodeMode { HardwareFirst, SoftwareOnly }

/// <summary>
/// Decodes frames of one source by number. Every frame that comes out is matched to the source's
/// list by its timestamp, never by counting, so a seek that lands somewhere else than hoped costs
/// time and never a wrong picture. For one thread at a time.
/// </summary>
public sealed unsafe class VideoDecoder : IDisposable
{
    /// <summary>A key frame this close ahead is reached sooner by carrying on than by seeking to it.</summary>
    private const int WorthSeeking = 12;

    /// <summary>How far before the key frame's timestamp the later tries start, in seconds.</summary>
    private static readonly double[] SeekMargins = [0, 0.5, 2, 6, 20];

    private readonly SourceInfo _source;
    private readonly AVPacket* _packet;
    private readonly int _threads;

    // The library calls this from its own threads for as long as the decoder is open.
    private readonly AVCodecContext_get_format _pickFormat;

    private AVFormatContext* _format;
    private AVCodecContext* _codec;
    private AVFrame* _decoded;
    private SwsContext* _convert;

    /// <summary>The number of the last frame that came out, or -1 straight after a seek.</summary>
    private int _last = -1;

    /// <summary>True once the decoder has been positioned: frames it gives from here on follow each other.</summary>
    private bool _positioned;

    /// <summary>Frames before the key frame a seek went to may be built on pictures that were never decoded.</summary>
    private int _cleanFrom;

    private bool _draining;

    /// <summary>Errors since the last good picture.</summary>
    private int _damage;

    public VideoDecoder(SourceInfo source, DecodeMode mode = DecodeMode.HardwareFirst, int threads = 0)
    {
        FFmpegLibrary.EnsureLoaded();
        _source = source;
        _threads = threads;
        _pickFormat = PickFormat;
        _packet = ffmpeg.av_packet_alloc();
        _decoded = ffmpeg.av_frame_alloc();
        try
        {
            _format = MediaProbe.OpenFormat(source.Path);
            if (source.VideoStream >= _format->nb_streams)
            {
                // The headers of a transport stream do not name its streams; its packets do.
                FFmpegLibrary.Check(ffmpeg.avformat_find_stream_info(_format, null), $"Reading {source.Name}");
            }

            for (int i = 0; i < _format->nb_streams; i++)
            {
                if (i != source.VideoStream) _format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
            }

            if (mode == DecodeMode.HardwareFirst && !TryOpenHardware()) OpenSoftware();
            else if (mode == DecodeMode.SoftwareOnly) OpenSoftware();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public SourceInfo Source => _source;

    /// <summary>True while the graphics card is doing the decoding.</summary>
    public bool IsHardware { get; private set; }

    /// <summary>
    /// Decodes from <paramref name="first"/> to <paramref name="last"/> inclusive and hands each
    /// frame over, in order, to keep or to dispose. Frames decoded on the way there are not handed
    /// over, except that <paramref name="glimpse"/> gets the first one after a jump: something to
    /// show while the wanted one is still coming.
    /// </summary>
    /// <param name="wanted">Says which frames of the range are worth handing over; the others are decoded and dropped, which saves copying them.</param>
    /// <returns>False when <paramref name="abandon"/> said to stop before the last frame.</returns>
    public bool Decode(int first, int last, Action<VideoFrame> sink, Action<VideoFrame>? glimpse = null, Func<bool>? abandon = null, Func<int, bool>? wanted = null)
    {
        first = Math.Clamp(first, 0, _source.FrameCount - 1);
        last = Math.Clamp(last, first, _source.FrameCount - 1);

        try
        {
            return DecodeRange(first, last, sink, glimpse, abandon, wanted);
        }
        catch (MediaException) when (IsHardware)
        {
            // A stream the card gives up on half way is decoded in software from here on.
            CloseCodec();
            OpenSoftware();
            int from = _last >= first ? _last + 1 : first;
            return from > last || DecodeRange(from, last, sink, glimpse, abandon, wanted);
        }
    }

    /// <summary>One frame, exactly this one unless the file cannot give it, or null when it can give nothing.</summary>
    public VideoFrame? DecodeOne(int index)
    {
        VideoFrame? result = null;
        Decode(index, index, frame =>
        {
            result?.Dispose();
            result = frame;
        });
        return result;
    }

    private bool DecodeRange(int first, int last, Action<VideoFrame> sink, Action<VideoFrame>? glimpse, Func<bool>? abandon, Func<int, bool>? wanted)
    {
        int key = _source.KeyFrameFor(first);
        bool carryOn = _positioned && _last >= 0 && _last < first && key <= _last + WorthSeeking;
        for (int attempt = 0; attempt < SeekMargins.Length; attempt++)
        {
            if (!carryOn)
            {
                Seek(key, SeekMargins[attempt], fromStart: attempt > 0 && (key == 0 || attempt == SeekMargins.Length - 1));
            }

            bool jumped = !carryOn;
            carryOn = false;
            bool late = false;
            while (true)
            {
                if (abandon?.Invoke() == true) return false;
                if (!Next())
                {
                    // Drained: the next request has to start with a seek. Nothing at all after a
                    // jump is a seek that went past the end.
                    _positioned = false;
                    late = jumped && _last < 0;
                    break;
                }

                int index = IndexOfDecoded();
                bool firstOut = _last < 0;
                if (firstOut && jumped && index > first && attempt + 1 < SeekMargins.Length)
                {
                    // The seek overshot: the demuxer looks for places by decoding time, which runs
                    // ahead of the timestamps. Start further back.
                    late = true;
                    break;
                }

                if (firstOut && jumped) _cleanFrom = attempt == 0 ? Math.Min(key, first) : Math.Min(index, first);
                _last = index;
                if (index < first)
                {
                    if (firstOut && glimpse is not null && index >= _cleanFrom) glimpse(Take(index));
                    continue;
                }

                // A frame the file lists but the decoder never gives, which is damage, is stood in
                // for by the next one, so that a caller waiting for it is not left waiting.
                if (wanted is null || wanted(index)) sink(Take(index));
                if (index >= last) return true;
            }

            if (!late) break;
        }

        return true;
    }

    private int IndexOfDecoded()
    {
        long pts = _decoded->best_effort_timestamp;
        if (pts == ffmpeg.AV_NOPTS_VALUE) return Math.Min(_last + 1, _source.FrameCount - 1);
        return Math.Min(_source.FrameOf(pts), _source.FrameCount - 1);
    }

    /// <summary>Decodes the next frame, in display order, into <see cref="_decoded"/>. False at the end of the file.</summary>
    private bool Next()
    {
        while (true)
        {
            ffmpeg.av_frame_unref(_decoded);
            int result = ffmpeg.avcodec_receive_frame(_codec, _decoded);
            if (result >= 0)
            {
                _damage = 0;
                return true;
            }

            if (result == ffmpeg.AVERROR_EOF) return false;

            // Data that makes no sense is normal just after landing in the middle of a transport
            // stream, and one bad spot in a recording. Nothing but that for seconds on end is not.
            if (result == ffmpeg.AVERROR_INVALIDDATA && ++_damage < 300) continue;
            if (result != ffmpeg.AVERROR(ffmpeg.EAGAIN)) throw new MediaException($"Decoding {_source.Name}: {FFmpegLibrary.Describe(result)}");

            if (_draining) return false;
            while (true)
            {
                ffmpeg.av_packet_unref(_packet);
                if (ffmpeg.av_read_frame(_format, _packet) < 0)
                {
                    _draining = true;
                    ffmpeg.avcodec_send_packet(_codec, null);
                    break;
                }

                if (_packet->stream_index != _source.VideoStream) continue;
                int sent = ffmpeg.avcodec_send_packet(_codec, _packet);
                ffmpeg.av_packet_unref(_packet);

                // One damaged packet is not the end of the file, but hardware refusing every one is.
                if (sent < 0 && sent != ffmpeg.AVERROR(ffmpeg.EAGAIN) && sent != ffmpeg.AVERROR_INVALIDDATA)
                {
                    throw new MediaException($"Decoding {_source.Name}: {FFmpegLibrary.Describe(sent)}");
                }

                break;
            }
        }
    }

    /// <param name="fromStart">The last resort: the beginning of the file, which is there to be found in every format.</param>
    private void Seek(int key, double margin, bool fromStart = false)
    {
        long target = _source.PtsOf(key);
        if (margin > 0) target -= (long)(margin / _source.TimeBase.ToDouble());

        // Before the first frame there is nothing to find, and some demuxers call that an error.
        int result = -1;
        if (fromStart) result = ffmpeg.av_seek_frame(_format, _source.VideoStream, 0, ffmpeg.AVSEEK_FLAG_BYTE);
        if (result < 0) result = ffmpeg.av_seek_frame(_format, _source.VideoStream, target, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0) result = ffmpeg.av_seek_frame(_format, _source.VideoStream, _source.First, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0) result = ffmpeg.av_seek_frame(_format, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0) FFmpegLibrary.Check(ffmpeg.av_seek_frame(_format, _source.VideoStream, 0, ffmpeg.AVSEEK_FLAG_BYTE), $"Seeking in {_source.Name}");

        ffmpeg.avcodec_flush_buffers(_codec);
        _draining = false;
        _positioned = true;
        _last = -1;
        _cleanFrom = key;
    }

    // ------------------------------------------------------------------ pictures out

    /// <summary>The decoded picture as 8-bit 4:2:0 in main memory, without copying it when it already is that.</summary>
    private VideoFrame Take(int index)
    {
        AVFrame* frame = ffmpeg.av_frame_alloc();
        try
        {
            if ((AVPixelFormat)_decoded->format == AVPixelFormat.AV_PIX_FMT_D3D11)
            {
                FFmpegLibrary.Check(ffmpeg.av_hwframe_transfer_data(frame, _decoded, 0), "Reading a frame back from the graphics card");
                frame->color_range = _decoded->color_range;
            }
            else
            {
                FFmpegLibrary.Check(ffmpeg.av_frame_ref(frame, _decoded), "Keeping a frame");
            }

            if ((AVPixelFormat)frame->format is not (AVPixelFormat.AV_PIX_FMT_NV12 or AVPixelFormat.AV_PIX_FMT_YUV420P or AVPixelFormat.AV_PIX_FMT_YUVJ420P))
            {
                AVFrame* converted = Convert(frame);
                ffmpeg.av_frame_free(&frame);
                frame = converted;
            }

            return new VideoFrame(frame, index, _source);
        }
        catch
        {
            ffmpeg.av_frame_free(&frame);
            throw;
        }
    }

    /// <summary>10-bit, 4:2:2, 4:4:4 and the rest, to the one kind everything after this understands.</summary>
    private AVFrame* Convert(AVFrame* from)
    {
        const AVPixelFormat wanted = AVPixelFormat.AV_PIX_FMT_YUV420P;
        _convert = ffmpeg.sws_getCachedContext(_convert, from->width, from->height, (AVPixelFormat)from->format,
            from->width, from->height, wanted, ffmpeg.SWS_BILINEAR, null, null, null);
        if (_convert is null) throw new MediaException($"{_source.Name}: a kind of picture this app cannot convert");

        AVFrame* to = ffmpeg.av_frame_alloc();
        to->width = from->width;
        to->height = from->height;
        to->format = (int)wanted;
        to->color_range = from->color_range;
        FFmpegLibrary.Check(ffmpeg.av_frame_get_buffer(to, 0), "Making room for a frame");
        ffmpeg.sws_scale(_convert, from->data, from->linesize, 0, from->height, to->data, to->linesize);
        return to;
    }

    // ------------------------------------------------------------------ opening

    private bool TryOpenHardware()
    {
        try
        {
            AVBufferRef* device = null;
            if (ffmpeg.av_hwdevice_ctx_create(&device, AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA, null, null, 0) < 0) return false;

            OpenCodec(device);

            // Opening says nothing about whether the card knows this codec: decode one frame and see
            // what kind of picture comes out.
            Seek(0, 0, fromStart: false);
            bool works = Next() && (AVPixelFormat)_decoded->format == AVPixelFormat.AV_PIX_FMT_D3D11;
            if (works)
            {
                AVFrame* test = ffmpeg.av_frame_alloc();
                works = ffmpeg.av_hwframe_transfer_data(test, _decoded, 0) >= 0;
                ffmpeg.av_frame_free(&test);
            }

            _positioned = false;
            if (!works)
            {
                CloseCodec();
                return false;
            }

            IsHardware = true;
            return true;
        }
        catch (MediaException)
        {
            CloseCodec();
            return false;
        }
    }

    private void OpenSoftware()
    {
        OpenCodec(null);
        IsHardware = false;
        _positioned = false;
    }

    /// <param name="device">Taken over, or null for software.</param>
    private void OpenCodec(AVBufferRef* device)
    {
        AVCodecParameters* parameters = _format->streams[_source.VideoStream]->codecpar;
        AVCodec* decoder = ffmpeg.avcodec_find_decoder(parameters->codec_id);

        // FFmpeg's own AV1 decoder is a shell around the graphics card's; dav1d decodes by itself.
        if (parameters->codec_id == AVCodecID.AV_CODEC_ID_AV1)
        {
            AVCodec* named = ffmpeg.avcodec_find_decoder_by_name(device is null ? "libdav1d" : "av1");
            if (named is not null) decoder = named;
        }

        if (decoder is null)
        {
            ffmpeg.av_buffer_unref(&device);
            throw new MediaException($"{_source.Name}: no decoder for {_source.Codec}");
        }

        _codec = ffmpeg.avcodec_alloc_context3(decoder);
        FFmpegLibrary.Check(ffmpeg.avcodec_parameters_to_context(_codec, parameters), $"Opening {_source.Name}");
        _codec->pkt_timebase = _format->streams[_source.VideoStream]->time_base;
        if (device is not null)
        {
            _codec->hw_device_ctx = device;
            _codec->get_format = _pickFormat;
            _codec->extra_hw_frames = 4;
        }
        else
        {
            _codec->thread_count = _threads;
        }

        FFmpegLibrary.Check(ffmpeg.avcodec_open2(_codec, decoder, null), $"Opening {_source.Name}");
    }

    private static AVPixelFormat PickFormat(AVCodecContext* context, AVPixelFormat* offered)
    {
        for (AVPixelFormat* format = offered; *format != AVPixelFormat.AV_PIX_FMT_NONE; format++)
        {
            if (*format == AVPixelFormat.AV_PIX_FMT_D3D11) return *format;
        }

        return AVPixelFormat.AV_PIX_FMT_NONE;
    }

    private void CloseCodec()
    {
        fixed (AVCodecContext** codec = &_codec) ffmpeg.avcodec_free_context(codec);
    }

    public void Dispose()
    {
        fixed (AVFrame** frame = &_decoded) ffmpeg.av_frame_free(frame);
        CloseCodec();
        fixed (AVFormatContext** format = &_format) ffmpeg.avformat_close_input(format);
        AVPacket* packet = _packet;
        if (packet is not null && !_disposed) ffmpeg.av_packet_free(&packet);
        _disposed = true;
        ffmpeg.sws_freeContext(_convert);
        _convert = null;
    }

    private bool _disposed;
}
