using System.Diagnostics;
using RetimeTool.Core.Media;
using RetimeTool.Core.Timing;

namespace RetimeTool.Tests;

/// <summary>
/// Small videos in which every frame says which one it is: sixteen blocks across the middle, black
/// or white, spell out the source (3 bits) and the frame number (13 bits), so a machine can read a
/// frame back after any amount of encoding and scaling.
/// </summary>
public sealed class TestMedia : IDisposable
{
    public const int Width = 320;
    public const int Height = 180;
    private const int Bits = 16;
    private const int BlockTop = 70;
    private const int BlockHeight = 40;

    public sealed record Clip(string Name, int Id, int Frames, Rational? Rate, Func<int, Rational> Time)
    {
        public string Path { get; set; } = string.Empty;
    }

    private static readonly Rational R5994 = new(60000, 1001);

    public Clip H264At60 { get; } = Constant("h264_60.mp4", 1, 1300, 60);

    public Clip H264At5994 { get; } = Constant("h264_5994.mp4", 2, 1300, R5994);

    public Clip H264At30 { get; } = Constant("h264_30.mp4", 3, 640, 30);

    /// <summary>x265 with its own defaults: open GOPs 250 frames long and B-frames in layers.</summary>
    public Clip Hevc { get; } = Constant("hevc_60.mp4", 4, 700, 60);

    /// <summary>Uneven frame times and a hole of three frames after frame 100.</summary>
    public Clip Variable { get; } = new("vfr.mp4", 5, 900, null, n => new Rational(VariableTicks(n), 90000));

    /// <summary>A transport stream, whose first timestamp is not zero.</summary>
    public Clip Offset { get; } = Constant("offset.ts", 6, 400, 60);

    /// <summary>Matroska rounds every timestamp to a millisecond: 60 fps reads 0, 17, 33, 50.</summary>
    public Clip Milliseconds { get; } = Constant("ms_60.mkv", 7, 700, 60);

    public string Folder { get; } = Directory.CreateTempSubdirectory("retimetool-media-").FullName;

    public IEnumerable<Clip> All => [H264At60, H264At5994, H264At30, Hevc, Variable, Offset, Milliseconds];

    public TestMedia()
    {
        const string x264 = "-c:v libx264 -preset veryfast -crf 16 -g 250 -keyint_min 250 -sc_threshold 0 -bf 3 -pix_fmt yuv420p";
        const string sound = "-c:a aac -b:a 96k -shortest";
        Parallel.Invoke(
            () => Make(H264At60, "60", x264 + " " + sound, tone: 440),
            () => Make(H264At5994, "60000/1001", x264 + " " + sound, tone: 660),
            () => Make(H264At30, "30", x264),
            () => Make(Hevc, "60", "-c:v libx265 -preset ultrafast -crf 16 -x265-params keyint=250:min-keyint=250:scenecut=0:bframes=4:open-gop=1:log-level=none -pix_fmt yuv420p"),
            () => Make(Variable, "60", "-vf settb=1/90000,setpts=N*1500+mod(N\\,5)*200+gte(N\\,100)*4500 -fps_mode passthrough -enc_time_base 1/90000 -video_track_timescale 90000 " + x264),
            () => Make(Offset, "60", x264 + " -output_ts_offset 7"),
            () => Make(Milliseconds, "60", x264));
    }

    public static long VariableTicks(int n) => n * 1500L + n % 5 * 200 + (n >= 100 ? 4500 : 0);

    private static Clip Constant(string name, int id, int frames, Rational rate) => new(name, id, frames, rate, n => n / rate);

    private void Make(Clip clip, string rate, string options, int tone = 0)
    {
        clip.Path = Path.Combine(Folder, clip.Name);
        string audio = tone == 0 ? string.Empty
            : $"-f lavfi -i sine=f={tone}:r=48000:d={clip.Frames / clip.Rate!.Value.ToDouble():0.######}";
        string arguments = $"-hide_banner -v error -y -f rawvideo -pix_fmt gray -s {Width}x{Height} -framerate {rate} -i pipe:0 {audio} {options} \"{clip.Path}\"";
        Run(arguments, stream =>
        {
            var picture = new byte[Width * Height];
            for (int n = 0; n < clip.Frames; n++)
            {
                Draw(picture, clip.Id, n);
                stream.Write(picture);
            }
        });
    }

    public static void Run(string arguments, Action<Stream>? input = null)
    {
        using var process = Process.Start(new ProcessStartInfo("ffmpeg", arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            input?.Invoke(process.StandardInput.BaseStream);
        }
        catch (IOException)
        {
            // Its own message says more than a broken pipe does.
        }

        process.StandardInput.Close();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"ffmpeg {arguments}\n{errors.Result}");
    }

    private static void Draw(byte[] picture, int id, int number)
    {
        Array.Fill(picture, (byte)110);
        int code = (id << 13) | number;
        for (int bit = 0; bit < Bits; bit++)
        {
            byte shade = (code >> (Bits - 1 - bit) & 1) != 0 ? (byte)235 : (byte)16;
            for (int y = BlockTop; y < BlockTop + BlockHeight; y++)
            {
                picture.AsSpan(y * Width + bit * Width / Bits, Width / Bits).Fill(shade);
            }
        }
    }

    /// <summary>
    /// Reads a frame drawn into the rectangle at (x, y): (source, frame number), or null when the
    /// blocks are not there, which is what a black cell looks like.
    /// </summary>
    public static unsafe (int Id, int Number)? Read(VideoFrame frame, int x = 0, int y = 0, int width = Width, int height = Height)
    {
        // The grey above the blocks is there in every picture and in no black cell.
        int background = Shade(frame, x + width / 2, y + (BlockTop - 12) * height / Height);
        if (background < 60) return null;

        int code = 0;
        for (int bit = 0; bit < Bits; bit++)
        {
            int shade = Shade(frame, x + (2 * bit + 1) * width / (2 * Bits), y + (BlockTop + BlockHeight / 2) * height / Height);
            if (shade is > 70 and < 170) throw new InvalidOperationException($"Block {bit} is neither black nor white ({shade})");
            code = code << 1 | (shade > 120 ? 1 : 0);
        }

        return (code >> 13, code & 0x1FFF);
    }

    public static unsafe int Shade(VideoFrame frame, int x, int y)
    {
        int sum = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++) sum += frame.Plane(0)[(y + dy) * frame.StrideOf(0) + x + dx];
        }

        return sum / 9;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// The test videos, made once for the whole run and used by several classes at the same time: a
/// collection would share them too, but would run its classes one after another.
/// </summary>
public sealed class SharedMedia
{
    private static readonly Lazy<TestMedia> Made = new(() =>
    {
        var media = new TestMedia();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => media.Dispose();
        return media;
    });

    public TestMedia Media => Made.Value;
}
