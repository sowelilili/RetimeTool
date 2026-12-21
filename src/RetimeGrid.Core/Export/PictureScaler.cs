using FFmpeg.AutoGen;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Model;

namespace RetimeGrid.Core.Export;

/// <summary>Draws a decoded picture into a cell-sized canvas: crops, scales and converts its colours to the output's.</summary>
public sealed unsafe class PictureScaler : IDisposable
{
    private readonly record struct Setup(int Width, int Height, PixelLayout Layout, ColourMatrix Matrix, bool FullRange, Box Crop, Box Target);

    private SwsContext* _context;

    /// <summary>
    /// Where the scaler writes. It works in blocks and runs a few pixels past the width it was given,
    /// which in the cell itself would be a grey line beside every picture narrower than it.
    /// </summary>
    private AVFrame* _scaled;
    private Setup _setup;

    public void Draw(VideoFrame frame, CropBox box, Canvas cell)
    {
        var source = frame.Source;

        // To whole pairs of pixels, which is what a 4:2:0 picture is made of. The place in the cell is
        // worked out from the box after that, or a small one would come out a little stretched.
        var crop = box.IsWhole ? new Box(0, 0, frame.Width, frame.Height) : Snap(box.Left * frame.Width, box.Top * frame.Height,
            (box.Right - box.Left) * frame.Width, (box.Bottom - box.Top) * frame.Height, frame.Width, frame.Height);
        var place = PicturePlacement.For(frame.Width * source.PixelAspect, frame.Height, cell.Width, cell.Height, new CropBox(
            (double)crop.X / frame.Width, (double)crop.Y / frame.Height, (double)crop.Right / frame.Width, (double)crop.Bottom / frame.Height));
        var target = Snap(place.X, place.Y, place.Width, place.Height, cell.Width, cell.Height);

        var setup = new Setup(frame.Width, frame.Height, frame.Layout, source.Matrix, frame.FullRange, crop, target);
        if (_context is null || setup != _setup) Prepare(setup);

        if (target.Width != cell.Width || target.Height != cell.Height) cell.Clear();

        var from = new byte*[4];
        var fromStride = new int[4];
        from[0] = frame.Plane(0) + crop.Y * frame.StrideOf(0) + crop.X;
        fromStride[0] = frame.StrideOf(0);
        if (frame.Layout == PixelLayout.Nv12)
        {
            from[1] = frame.Plane(1) + crop.Y / 2 * frame.StrideOf(1) + crop.X;
            fromStride[1] = frame.StrideOf(1);
        }
        else
        {
            for (int plane = 1; plane <= 2; plane++)
            {
                from[plane] = frame.Plane(plane) + crop.Y / 2 * frame.StrideOf(plane) + crop.X / 2;
                fromStride[plane] = frame.StrideOf(plane);
            }
        }

        var to = new byte*[4];
        var toStride = new int[4];
        for (int plane = 0; plane < 3; plane++)
        {
            to[plane] = _scaled->data[(uint)plane];
            toStride[plane] = _scaled->linesize[(uint)plane];
        }

        ffmpeg.sws_scale(_context, from, fromStride, 0, crop.Height, to, toStride);

        for (int plane = 0; plane < 3; plane++)
        {
            int shift = plane == 0 ? 0 : 1, width = target.Width >> shift, stride = cell.StrideOf(plane);
            byte* into = cell.Plane(plane) + (target.Y >> shift) * stride + (target.X >> shift);
            for (int y = 0; y < target.Height >> shift; y++)
            {
                Buffer.MemoryCopy(to[plane] + y * toStride[plane], into + y * stride, width, width);
            }
        }
    }

    private void Prepare(Setup setup)
    {
        ffmpeg.sws_freeContext(_context);
        var format = setup.Layout == PixelLayout.Nv12 ? AVPixelFormat.AV_PIX_FMT_NV12 : AVPixelFormat.AV_PIX_FMT_YUV420P;
        int filter = setup.Target.Width < setup.Crop.Width ? ffmpeg.SWS_AREA : ffmpeg.SWS_BICUBIC;
        _context = ffmpeg.sws_alloc_context();

        // The ranges have to be known before the context is set up: with both sizes equal it would
        // otherwise settle on copying the planes, and a full-range picture would stay one.
        void Set(string name, long value) => FFmpegLibrary.Check(ffmpeg.av_opt_set_int(_context, name, value, 0), "Preparing to scale the pictures");
        Set("srcw", setup.Crop.Width);
        Set("srch", setup.Crop.Height);
        Set("src_format", (long)format);
        Set("src_range", setup.FullRange ? 1 : 0);
        Set("dstw", setup.Target.Width);
        Set("dsth", setup.Target.Height);
        Set("dst_format", (long)AVPixelFormat.AV_PIX_FMT_YUV420P);
        Set("dst_range", 0);
        Set("sws_flags", filter);
        FFmpegLibrary.Check(ffmpeg.sws_init_context(_context, null, null), "Preparing to scale the pictures");
        ffmpeg.sws_setColorspaceDetails(_context, Table(setup.Matrix), setup.FullRange ? 1 : 0,
            Table(ColourMatrix.Bt709), 0, 0, 1 << 16, 1 << 16);
        FreeScaled();
        _scaled = ffmpeg.av_frame_alloc();
        _scaled->width = setup.Target.Width + 64;
        _scaled->height = setup.Target.Height + 2;
        _scaled->format = (int)AVPixelFormat.AV_PIX_FMT_YUV420P;
        FFmpegLibrary.Check(ffmpeg.av_frame_get_buffer(_scaled, 0), "Making room for a picture");
        _setup = setup;
    }

    private static int_array4 Table(ColourMatrix matrix)
    {
        int* coefficients = ffmpeg.sws_getCoefficients(matrix switch
        {
            ColourMatrix.Bt601 => ffmpeg.SWS_CS_ITU601,
            ColourMatrix.Bt2020 => ffmpeg.SWS_CS_BT2020,
            _ => ffmpeg.SWS_CS_ITU709,
        });
        var table = new int_array4();
        for (uint i = 0; i < 4; i++) table[i] = coefficients[i];
        return table;
    }

    private static Box Snap(double x, double y, double width, double height, int maxWidth, int maxHeight)
    {
        int left = Math.Clamp(GridLayout.Even(x), 0, maxWidth - 2), top = Math.Clamp(GridLayout.Even(y), 0, maxHeight - 2);
        int right = Math.Clamp(GridLayout.Even(x + width), left + 2, maxWidth);
        int bottom = Math.Clamp(GridLayout.Even(y + height), top + 2, maxHeight);
        return new Box(left, top, right - left, bottom - top);
    }

    private void FreeScaled()
    {
        fixed (AVFrame** frame = &_scaled) ffmpeg.av_frame_free(frame);
    }

    public void Dispose()
    {
        FreeScaled();
        ffmpeg.sws_freeContext(_context);
        _context = null;
    }
}
