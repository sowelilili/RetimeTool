using FFmpeg.AutoGen;

namespace RetimeGrid.Core.Media;

public enum PixelLayout { Nv12, I420 }

/// <summary>
/// One decoded picture, 8-bit 4:2:0, in main memory. It wraps the decoder's own buffer rather than
/// a copy of it, and is counted: whoever keeps one calls <see cref="Share"/>, and everyone calls
/// Dispose once for what they were given.
/// </summary>
public sealed unsafe class VideoFrame : IDisposable
{
    private AVFrame* _frame;
    private int _references = 1;

    /// <summary>Takes the frame over: it is freed when the last reference goes.</summary>
    internal VideoFrame(AVFrame* frame, int index, SourceInfo source)
    {
        _frame = frame;
        Index = index;
        Source = source;
        Width = frame->width;
        Height = frame->height;
        Layout = (AVPixelFormat)frame->format == AVPixelFormat.AV_PIX_FMT_NV12 ? PixelLayout.Nv12 : PixelLayout.I420;
        FullRange = frame->color_range == AVColorRange.AVCOL_RANGE_JPEG
                    || (AVPixelFormat)frame->format == AVPixelFormat.AV_PIX_FMT_YUVJ420P;
        Bytes = Height * (StrideOf(0) + StrideOf(1) / 2 + StrideOf(2) / 2);
    }

    /// <summary>Which frame of the source this is.</summary>
    public int Index { get; }

    public SourceInfo Source { get; }

    public int Width { get; }

    public int Height { get; }

    public PixelLayout Layout { get; }

    public bool FullRange { get; }

    public int Bytes { get; }

    /// <summary>Plane 0 is Y; plane 1 is UV in NV12 and U in I420, whose plane 2 is V.</summary>
    public byte* Plane(int plane) => _frame->data[(uint)plane];

    public int StrideOf(int plane) => _frame->linesize[(uint)plane];

    public VideoFrame Share()
    {
        // Only ever called by someone who holds a reference, so the count cannot have reached zero.
        Interlocked.Increment(ref _references);
        return this;
    }

    public void Dispose()
    {
        if (Interlocked.Decrement(ref _references) != 0) return;
        fixed (AVFrame** frame = &_frame) ffmpeg.av_frame_free(frame);
    }
}
