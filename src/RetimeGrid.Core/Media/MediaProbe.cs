using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using FFmpeg.AutoGen;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.Core.Media;

/// <summary>
/// Opens a file and lists every frame's timestamp, by walking its packets without decoding them.
/// <para>
/// An MP4 keeps all of that in one table, so its walk needs no video data at all: the demuxer is
/// given a reader that hands it the real header and then pretends to have read the pictures. A
/// three-hour capture is listed in about a second instead of being read off the disk from end to
/// end, and the numbers are still the demuxer's own, edit lists and all, which are the same ones
/// the decoder will put on the frames.
/// </para>
/// </summary>
public static unsafe class MediaProbe
{
    /// <param name="path">The video file; opened for reading only.</param>
    /// <param name="progress">0 to 1, for the formats that do have to be read through.</param>
    public static SourceInfo Open(string path, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        FFmpegLibrary.EnsureLoaded();
        if (!File.Exists(path)) throw new MediaException($"There is no file at {path}");

        bool tabled = IsWholeMp4(path);
        AVFormatContext* format = OpenBare(path);
        try
        {
            FFmpegLibrary.Check(ffmpeg.avformat_find_stream_info(format, null), $"Reading {Path.GetFileName(path)}");

            int video = ffmpeg.av_find_best_stream(format, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
            if (video < 0) throw new MediaException($"{Path.GetFileName(path)} has no video in it");
            int audio = ffmpeg.av_find_best_stream(format, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, video, null, 0);

            AVStream* stream = format->streams[video];
            var timeBase = FFmpegLibrary.ToRational(stream->time_base);

            var frames = tabled ? ListFromTable(path, video, cancel) : ListByReading(path, video, progress, cancel);
            if (frames.Pts.Length == 0) throw new MediaException($"{Path.GetFileName(path)} has no video frames");

            var parameters = stream->codecpar;
            var rate = FrameRates.Constant(frames.Pts, timeBase, Hint(stream->r_frame_rate));
            var aspect = ffmpeg.av_guess_sample_aspect_ratio(format, stream, null);

            // A constant rate says how long the last frame lasts better than its packet does.
            long end = frames.End;
            if (rate is { } fps) end = Math.Max(frames.Pts[^1] + 1, frames.Pts[0] + (frames.Pts.Length / fps / timeBase).Round());

            return new SourceInfo(path, timeBase, frames.Pts, frames.Keys, end, rate)
            {
                Width = parameters->width,
                Height = parameters->height,
                PixelAspect = aspect.num > 0 && aspect.den > 0 ? (double)aspect.num / aspect.den : 1,
                Codec = ffmpeg.avcodec_get_name(parameters->codec_id),
                Matrix = MatrixOf(parameters->color_space, parameters->height),
                FullRange = parameters->color_range == AVColorRange.AVCOL_RANGE_JPEG,
                VideoStream = video,
                AudioStream = audio < 0 ? -1 : audio,
            };
        }
        finally
        {
            ffmpeg.avformat_close_input(&format);
        }
    }

    /// <param name="stream">
    /// A stream that has to be there. Some formats, transport streams and Flash video among them, do
    /// not name their streams at the beginning, and only looking into the file brings them out.
    /// </param>
    internal static AVFormatContext* OpenFormat(string path, int stream)
    {
        AVFormatContext* format = OpenBare(path);
        if (stream < format->nb_streams && format->streams[stream]->codecpar->codec_id != AVCodecID.AV_CODEC_ID_NONE) return format;

        ffmpeg.avformat_find_stream_info(format, null);
        if (stream < format->nb_streams) return format;
        ffmpeg.avformat_close_input(&format);
        throw new MediaException($"{Path.GetFileName(path)} has changed since it was opened");
    }

    private static AVFormatContext* OpenBare(string path)
    {
        AVFormatContext* format = null;
        FFmpegLibrary.Check(ffmpeg.avformat_open_input(&format, Url(path), null, null), $"Opening {Path.GetFileName(path)}");
        return format;
    }

    /// <summary>"file:" in front, so that a name with a colon in it is never taken for a protocol.</summary>
    private static string Url(string path) => "file:" + path;

    private static Rational? Hint(AVRational rate) => rate.num > 0 && rate.den > 0 ? new Rational(rate.num, rate.den) : null;

    /// <summary>What an unlabelled file means depends on its size, by the same convention every player follows.</summary>
    private static ColourMatrix MatrixOf(AVColorSpace space, int height) => space switch
    {
        AVColorSpace.AVCOL_SPC_BT709 => ColourMatrix.Bt709,
        AVColorSpace.AVCOL_SPC_BT470BG or AVColorSpace.AVCOL_SPC_SMPTE170M or AVColorSpace.AVCOL_SPC_FCC => ColourMatrix.Bt601,
        AVColorSpace.AVCOL_SPC_BT2020_NCL or AVColorSpace.AVCOL_SPC_BT2020_CL => ColourMatrix.Bt2020,
        _ => height >= 720 ? ColourMatrix.Bt709 : ColourMatrix.Bt601,
    };

    // ------------------------------------------------------------------ listing frames

    private readonly record struct Frames(long[] Pts, int[] Keys, long End);

    private static Frames ListByReading(string path, int video, IProgress<double>? progress, CancellationToken cancel)
    {
        AVFormatContext* format = OpenFormat(path, video);
        try
        {
            return Walk(format, video, new FileInfo(path).Length, progress, cancel);
        }
        finally
        {
            ffmpeg.avformat_close_input(&format);
        }
    }

    private static Frames ListFromTable(string path, int video, CancellationToken cancel)
    {
        using var reader = new HeaderOnlyReader(path);
        AVFormatContext* format = ffmpeg.avformat_alloc_context();
        format->pb = reader.Context;

        // The parsers would try to make sense of the pictures, and there are none.
        format->flags |= ffmpeg.AVFMT_FLAG_NOPARSE | ffmpeg.AVFMT_FLAG_CUSTOM_IO;
        FFmpegLibrary.Check(ffmpeg.avformat_open_input(&format, null, null, null), $"Opening {Path.GetFileName(path)}");
        try
        {
            for (int i = 0; i < format->nb_streams; i++)
            {
                if (i != video) format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
            }

            reader.SkipData = true;
            return Walk(format, video, 0, null, cancel);
        }
        finally
        {
            ffmpeg.avformat_close_input(&format);
        }
    }

    private static Frames Walk(AVFormatContext* format, int video, long size, IProgress<double>? progress, CancellationToken cancel)
    {
        var list = new List<(long Pts, bool Key, long Duration)>(1 << 16);
        long guess = Math.Max(1, FrameTicks(format->streams[video]));
        int unstamped = 0;
        AVPacket* packet = ffmpeg.av_packet_alloc();
        try
        {
            for (int count = 0; ; count++)
            {
                if ((count & 0xFF) == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (size > 0 && packet->pos > 0) progress?.Report(Math.Min(1, (double)packet->pos / size));
                }

                ffmpeg.av_packet_unref(packet);

                // Anything but a packet is the end: a file cut short is listed as far as it goes.
                if (ffmpeg.av_read_frame(format, packet) < 0) break;
                if (packet->stream_index != video || (packet->flags & ffmpeg.AV_PKT_FLAG_DISCARD) != 0) continue;

                if (packet->pts == ffmpeg.AV_NOPTS_VALUE) unstamped++;
                long pts = packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts
                    : packet->dts != ffmpeg.AV_NOPTS_VALUE ? packet->dts
                    : list.Count > 0 ? list[^1].Pts + guess : 0;
                list.Add((pts, (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0, packet->duration));
            }
        }
        finally
        {
            ffmpeg.av_packet_free(&packet);
        }

        // An AVI cannot say when a frame is shown, only in which order they are stored, and with
        // B-frames those differ. Every player guesses, and a guess is a frame off somewhere: better
        // no time than a wrong one.
        if (unstamped > 2 + list.Count / 50)
        {
            throw new MediaException("This file does not say when each frame is shown, so it cannot be timed to the frame. "
                                     + "Converting it to MP4 first helps (AVI files with B-frames are the usual case).");
        }

        // Packets come in decoding order; frames are shown in timestamp order.
        list.Sort((a, b) => a.Pts.CompareTo(b.Pts));

        var pts2 = new List<long>(list.Count);
        var keys = new List<int>();
        foreach (var (pts, key, _) in list)
        {
            if (pts2.Count == 0 || pts2[^1] != pts) pts2.Add(pts);
            if (key && (keys.Count == 0 || keys[^1] != pts2.Count - 1)) keys.Add(pts2.Count - 1);
        }

        long end = 0;
        if (list.Count > 0)
        {
            long last = list[^1].Duration;
            if (last <= 0) last = pts2.Count > 1 ? pts2[^1] - pts2[^2] : guess;
            end = pts2[^1] + last;
        }

        return new Frames(pts2.ToArray(), keys.ToArray(), end);
    }

    private static long FrameTicks(AVStream* stream)
    {
        var rate = stream->r_frame_rate;
        if (rate.num <= 0 || rate.den <= 0) return 1;
        return (FFmpegLibrary.ToRational(rate).Inverse() / FFmpegLibrary.ToRational(stream->time_base)).Round();
    }

    // ------------------------------------------------------------------ MP4 without its pictures

    /// <summary>
    /// True for an MP4 or MOV whose frames are all in one table. A fragmented one scatters the table
    /// through the file, between the pictures, and has to be read.
    /// </summary>
    private static bool IsWholeMp4(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[16];
            bool table = false;
            for (int boxes = 0; file.Position + 8 <= file.Length; boxes++)
            {
                long start = file.Position;
                if (file.ReadAtLeast(header[..8], 8, throwOnEndOfStream: false) < 8) break;
                long size = BinaryPrimitives.ReadUInt32BigEndian(header);
                string type = Encoding.Latin1.GetString(header.Slice(4, 4));
                if (boxes == 0 && type is not ("ftyp" or "moov" or "wide" or "mdat" or "free" or "skip")) return false;

                if (size == 1)
                {
                    if (file.ReadAtLeast(header.Slice(8, 8), 8, throwOnEndOfStream: false) < 8) break;
                    size = (long)BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
                }
                else if (size == 0)
                {
                    size = file.Length - start;
                }

                if (type is "moof" or "sidx") return false;
                if (type == "moov") table = true;
                if (size < 8 || boxes > 10_000) return false;
                file.Position = start + size;
            }

            return table;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>A file reader for the demuxer that can stop reading and only pretend to.</summary>
    private sealed class HeaderOnlyReader : IDisposable
    {
        private const int BufferSize = 1 << 16;

        private readonly FileStream _file;
        private readonly long _length;

        // Held here for the life of the context: the library keeps raw pointers to them.
        private readonly avio_alloc_context_read_packet _read;
        private readonly avio_alloc_context_seek _seek;
        private AVIOContext* _context;
        private long _position;

        public HeaderOnlyReader(string path)
        {
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            _length = _file.Length;
            _read = Read;
            _seek = Seek;
            byte* buffer = (byte*)ffmpeg.av_malloc(BufferSize);
            _context = ffmpeg.avio_alloc_context(buffer, BufferSize, 0, null, _read, null, _seek);
        }

        public AVIOContext* Context => _context;

        /// <summary>From here on every read succeeds at once and leaves the buffer as it was.</summary>
        public bool SkipData { get; set; }

        private int Read(void* opaque, byte* buffer, int size)
        {
            // An exception must not travel through native frames.
            try
            {
                int count = (int)Math.Min(size, _length - _position);
                if (count <= 0) return ffmpeg.AVERROR_EOF;
                if (!SkipData)
                {
                    _file.Position = _position;
                    count = _file.Read(new Span<byte>(buffer, count));
                    if (count <= 0) return ffmpeg.AVERROR_EOF;
                }

                _position += count;
                return count;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                return ffmpeg.AVERROR(5);
            }
        }

        private long Seek(void* opaque, long offset, int whence)
        {
            switch (whence & ~ffmpeg.AVSEEK_FORCE)
            {
                case ffmpeg.AVSEEK_SIZE: return _length;
                case 0: _position = offset; break;
                case 1: _position += offset; break;
                case 2: _position = _length + offset; break;
                default: return ffmpeg.AVERROR(ffmpeg.EINVAL);
            }

            return _position;
        }

        public void Dispose()
        {
            if (_context is not null)
            {
                ffmpeg.av_free(_context->buffer);
                fixed (AVIOContext** context = &_context) ffmpeg.avio_context_free(context);
            }

            _file.Dispose();
        }
    }
}
