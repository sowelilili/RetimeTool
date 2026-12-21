using System.Collections.Concurrent;
using System.Globalization;
using RetimeGrid.Core.Media;

namespace RetimeGrid.Core.Export;

/// <summary>Which encoders work on this machine, found out by using them rather than by asking what card is in it.</summary>
public static class Encoders
{
    public const string Software = "libx264";

    /// <summary>In order of preference.</summary>
    public static readonly IReadOnlyList<string> Hardware = ["h264_nvenc", "h264_amf", "h264_qsv"];

    private static readonly ConcurrentDictionary<(string, string), bool> Tried = new();

    public static string Describe(string encoder) => encoder switch
    {
        "h264_nvenc" => "NVIDIA (h264_nvenc)",
        "h264_amf" => "AMD (h264_amf)",
        "h264_qsv" => "Intel (h264_qsv)",
        Software => "Processor (libx264)",
        _ => encoder,
    };

    public static string? FindFfmpeg(string? setting) => ToolProcess.Find("ffmpeg", setting);

    /// <summary>True when a few black frames come through this encoder without an error.</summary>
    public static bool Works(string ffmpeg, string encoder) => Tried.GetOrAdd((ffmpeg, encoder), _ =>
    {
        try
        {
            using var process = new ToolProcess(ffmpeg,
            [
                "-hide_banner", "-v", "error", "-f", "lavfi", "-i", "color=black:s=640x360:r=30", "-frames:v", "5",
                "-pix_fmt", "yuv420p", "-c:v", encoder, "-f", "null", "-",
            ]);
            return process.Wait() == 0;
        }
        catch (MediaException)
        {
            return false;
        }
    });

    /// <summary>All that work, the preferred one first; the processor's is always last and always there.</summary>
    public static IReadOnlyList<string> Available(string ffmpeg) =>
        [.. Hardware.AsParallel().AsOrdered().Where(e => Works(ffmpeg, e)), Software];

    /// <summary>The encoder's own way of saying "small", "good" and "high".</summary>
    public static IEnumerable<string> QualityArguments(string encoder, QualityPreset quality)
    {
        int step = quality switch { QualityPreset.Small => 0, QualityPreset.High => 2, _ => 1 };
        string Level(params int[] levels) => levels[step].ToString(CultureInfo.InvariantCulture);
        return encoder switch
        {
            "h264_nvenc" => ["-preset", "p5", "-rc", "vbr", "-cq", Level(28, 22, 18), "-b:v", "0"],
            "h264_amf" => ["-quality", step == 0 ? "balanced" : "quality", "-rc", "cqp", "-qp_i", Level(27, 21, 17), "-qp_p", Level(29, 23, 19), "-bf", "0"],
            "h264_qsv" => ["-preset", "medium", "-global_quality", Level(28, 22, 18)],
            _ => ["-preset", step == 2 ? "medium" : "veryfast", "-crf", Level(26, 20, 16)],
        };
    }
}
