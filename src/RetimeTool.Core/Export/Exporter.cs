using System.Diagnostics;
using System.Globalization;
using RetimeTool.Core.Media;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core.Export;

public sealed record ExportProgress(string Stage, double Fraction, long Frame, long TotalFrames, TimeSpan? Remaining);

public sealed record ExportResult(string Path, long Frames, Rational Rate, string Encoder, TimeSpan Elapsed, long Bytes, int Substituted);

/// <summary>
/// Turns a plan into an MP4. The app draws every output frame itself and hands it to ffmpeg, which
/// only compresses it.
/// <para>
/// Letting ffmpeg's filters do the cutting and the timer does not hold to the frame. trim, tpad and
/// fps each round their own length in seconds, so a 9.99 s lane and its 10.01 s of padding come to
/// 1201 frames instead of 1200. And drawtext prints the time of the source frame that fps happened
/// to pick, so on a 59.94 lane in a 60 fps grid the timer is a frame late from about frame 500 on.
/// Here the frame count is a whole number fixed before the first frame is drawn, a timer is that
/// frame's number over the rate, no length in seconds is ever given to ffmpeg, and the finished file
/// is opened again and counted before it is called done.
/// </para>
/// </summary>
public sealed class Exporter(string ffmpeg, string workFolder)
{
    public DecodeMode Decode { get; init; } = DecodeMode.HardwareFirst;

    /// <summary>
    /// Renders the plan to <paramref name="path"/>. The file is written under another name beside it
    /// and only gets its own when it is whole; a failed or cancelled export leaves nothing behind.
    /// </summary>
    public ExportResult Run(RenderPlan plan, string path, bool overwrite, Action<ExportProgress>? progress = null, CancellationToken cancel = default)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path) && !overwrite) throw new MediaException($"{path} already exists");
        foreach (var segment in plan.Lanes.SelectMany(l => l.Schedule.Timing.Segments))
        {
            if (string.Equals(Path.GetFullPath(segment.Source.Path), path, StringComparison.OrdinalIgnoreCase))
            {
                throw new MediaException("The export cannot replace one of the videos it is made from");
            }
        }

        var watch = Stopwatch.StartNew();
        string id = Guid.NewGuid().ToString("N")[..8];
        string partial = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.{id}.partial.mp4");
        string work = Path.Combine(workFolder, "export-" + id);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Directory.CreateDirectory(work);

            string? sound = null;
            using (var mixer = new AudioMixer(plan))
            {
                if (!mixer.IsSilent)
                {
                    sound = Path.Combine(work, "sound.wav");
                    mixer.WriteWav(plan, sound, new Stage(progress, plan, "Mixing the sound", 0, 0.03).Fraction, cancel);
                }
            }

            string encoder;
            int substituted;
            if (plan.Settings.Quality == QualityPreset.TargetSize)
            {
                encoder = Encoders.Software;
                string master = Path.Combine(work, "master.mp4");
                substituted = Render(plan, null, master, Encoders.Software, ["-preset", "ultrafast", "-crf", "10"],
                    new Stage(progress, plan, "Rendering", 0.03, 0.5), cancel);
                Squeeze(plan, master, sound, partial, work, progress, cancel);
            }
            else
            {
                encoder = string.IsNullOrEmpty(plan.Settings.Encoder) ? Encoders.Available(ffmpeg)[0] : plan.Settings.Encoder;
                substituted = Render(plan, sound, partial, encoder, Encoders.QualityArguments(encoder, plan.Settings.Quality),
                    new Stage(progress, plan, "Exporting", 0.03, 1), cancel);
            }

            Verify(plan, partial, cancel);
            cancel.ThrowIfCancellationRequested();
            File.Move(partial, path, overwrite);
            return new ExportResult(path, plan.TotalFrames, plan.Rate, encoder, watch.Elapsed, new FileInfo(path).Length, substituted);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MediaException($"The export could not be written: {ex.Message}", ex);
        }
        finally
        {
            Remove(() => File.Delete(partial));
            Remove(() => Directory.Delete(work, recursive: true));
        }
    }

    // ------------------------------------------------------------------ drawing

    /// <summary>The arguments that take raw frames on standard input; the frames carry no times of their own, only their order.</summary>
    internal static List<string> RenderArguments(RenderPlan plan, string? sound, string output, string encoder, IEnumerable<string> quality)
    {
        List<string> arguments =
        [
            "-hide_banner", "-v", "error", "-nostats", "-y",
            "-f", "rawvideo", "-pix_fmt", "yuv420p", "-s", $"{plan.Layout.Width}x{plan.Layout.Height}",
            "-framerate", plan.Rate.ToString(), "-i", "pipe:0",
        ];
        if (sound is not null) arguments.AddRange(["-i", sound, "-map", "0:v", "-map", "1:a"]);
        arguments.AddRange(["-vf", "setparams=range=tv:color_primaries=bt709:color_trc=bt709:colorspace=bt709", "-c:v", encoder]);
        arguments.AddRange(quality);
        arguments.AddRange(["-pix_fmt", "yuv420p", "-g", Number((plan.Rate * 4).Round())]);
        arguments.AddRange(Finish(plan, sound is null ? 0 : 192_000));
        arguments.Add(output);
        return arguments;
    }

    /// <summary>
    /// Every frame through as it is, on a clock that can say every frame's instant exactly:
    /// passthrough is what forbids ffmpeg to drop or double one to please the rate.
    /// </summary>
    private static IEnumerable<string> Finish(RenderPlan plan, long audioBitrate)
    {
        long scale = (long)plan.Rate.Num;
        while (scale < 10_000) scale *= 10;
        string[] sound = audioBitrate == 0 ? ["-an"] : ["-c:a", "aac", "-b:a", Number(audioBitrate)];
        return ["-fps_mode", "passthrough", "-video_track_timescale", Number(scale), "-movflags", "+faststart", .. sound];
    }

    private int Render(RenderPlan plan, string? sound, string output, string encoder, IEnumerable<string> quality, Stage progress, CancellationToken cancel)
    {
        // Drawing the next frame while the last one goes down the pipe: two canvases in turn.
        using var one = new Canvas(plan.Layout.Width, plan.Layout.Height);
        using var two = new Canvas(plan.Layout.Width, plan.Layout.Height);
        var (drawing, sending) = (one, two);

        using var renderer = new GridRenderer(plan, Decode);
        using var process = new ToolProcess(ffmpeg, RenderArguments(plan, sound, output, encoder, quality), input: true, cancel: cancel);
        var send = Task.CompletedTask;
        long written = 0;
        try
        {
            while (renderer.Next(drawing, cancel))
            {
                send.GetAwaiter().GetResult();
                (drawing, sending) = (sending, drawing);
                var frame = sending;
                send = Task.Run(() => process.Input.Write(frame.Data), CancellationToken.None);
                written++;
                progress.Frame(written);
            }

            send.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // The canvas must outlive the write, and the write only ends when ffmpeg does.
            process.Kill();
            Task.WhenAny(send).Wait(CancellationToken.None);
            cancel.ThrowIfCancellationRequested();
            if (ex is not IOException) throw;
            process.Wait();
            throw new MediaException($"ffmpeg stopped after {written} frames: {process.LastError}", ex);
        }

        if (written != plan.TotalFrames) throw new MediaException($"{written} frames were drawn instead of {plan.TotalFrames}");

        process.CloseInput();
        Finished(process, cancel);
        return renderer.Substituted;
    }

    private static void Finished(ToolProcess process, CancellationToken cancel)
    {
        int code = process.Wait();
        cancel.ThrowIfCancellationRequested();
        if (code != 0) throw new MediaException($"ffmpeg failed: {process.LastError}");
    }

    // ------------------------------------------------------------------ to a size

    /// <summary>Video bits per second that fit the target beside the sound, with a little left for the container.</summary>
    public static long VideoBitrate(long targetBytes, Rational duration, long audioBitrate) =>
        (long)(targetBytes * 8 * 0.97 / duration.ToDouble()) - audioBitrate;

    /// <summary>Two passes over the finished picture; the second is repeated lower if it still came out too big.</summary>
    private void Squeeze(RenderPlan plan, string master, string? sound, string output, string work, Action<ExportProgress>? progress, CancellationToken cancel)
    {
        long target = plan.Settings.TargetMegabytes * 1_000_000L;
        long audio = sound is null ? 0 : target * 8 / plan.Duration.ToDouble() < 1_200_000 ? 96_000 : 160_000;
        long video = VideoBitrate(target, plan.Duration, audio);
        if (video < 80_000)
        {
            throw new MediaException($"{plan.Settings.TargetMegabytes} MB is too small for {TimeText.Format(plan.Duration, 0)} of video");
        }

        string log = Path.Combine(work, "pass");
        for (int attempt = 0; ; attempt++)
        {
            string[] start = ["-hide_banner", "-v", "error", "-nostats", "-y", "-progress", "pipe:1", "-i", master];
            string[] rate = ["-c:v", Encoders.Software, "-preset", "fast", "-b:v", Number(video), "-pix_fmt", "yuv420p", "-passlogfile", log];
            if (attempt == 0)
            {
                Encode([.. start, .. rate, "-pass", "1", "-fps_mode", "passthrough", "-an", "-f", "null", "-"],
                    new Stage(progress, plan, "Measuring", 0.5, 0.7), cancel);
            }

            string[] input = sound is null ? start : [.. start, "-i", sound, "-map", "0:v", "-map", "1:a"];
            Encode([.. input, .. rate, "-pass", "2", .. Finish(plan, audio), output],
                new Stage(progress, plan, "Compressing to size", 0.7, 1), cancel);

            long size = new FileInfo(output).Length;
            if (size <= target) return;
            if (attempt == 3) throw new MediaException($"The video could not be made smaller than {size / 1_000_000.0:0.0} MB");
            video = (long)(video * 0.97 * target / size);
        }
    }

    private void Encode(IEnumerable<string> arguments, Stage progress, CancellationToken cancel)
    {
        using var process = new ToolProcess(ffmpeg, arguments, output: line =>
        {
            if (line.StartsWith("frame=", StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out long frame)) progress.Frame(frame);
        }, cancel: cancel);
        Finished(process, cancel);
    }

    // ------------------------------------------------------------------ checking

    /// <summary>Counts the frames of the finished file and checks that each stands exactly on its beat.</summary>
    private static void Verify(RenderPlan plan, string path, CancellationToken cancel)
    {
        var made = MediaProbe.Open(path, null, cancel);
        if (made.FrameCount != plan.TotalFrames)
        {
            throw new MediaException($"The encoder wrote {made.FrameCount} frames instead of {plan.TotalFrames}, so the file was not kept");
        }

        for (int i = 0; i < made.FrameCount; i++)
        {
            var off = (made.PtsOf(i) - made.First) * made.TimeBase - i / plan.Rate;
            if (off > made.TimeBase || off < -made.TimeBase)
            {
                throw new MediaException($"Frame {i} of the export has the wrong time, so the file was not kept");
            }
        }
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Remove(Action delete)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                delete();
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A process that was just ended lets go of its files a moment later.
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>One stage's share of the whole bar, reported a few times a second.</summary>
    private sealed class Stage(Action<ExportProgress>? report, RenderPlan plan, string name, double from, double until)
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private double _last = -1;

        public void Fraction(double fraction) => Report(fraction, 0);

        public void Frame(long frame) => Report((double)frame / plan.TotalFrames, frame);

        private void Report(double fraction, long frame)
        {
            double now = _watch.Elapsed.TotalSeconds;
            if (report is null || (now - _last < 0.1 && fraction < 1)) return;
            _last = now;
            fraction = Math.Clamp(fraction, 0, 1);

            // Judged by this stage's own speed, once there is enough of it to judge by, with the
            // stages still to come taken to go at the same speed along the bar.
            double share = until - from;
            TimeSpan? remaining = now > 0.8 && fraction > 0.01
                ? TimeSpan.FromSeconds(now / fraction * ((1 - fraction) * share + (1 - until)) / share)
                : null;
            report(new ExportProgress(name, from + share * fraction, frame, plan.TotalFrames, remaining));
        }
    }
}
