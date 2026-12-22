using System.Globalization;
using System.Text;
using RetimeTool.Core.Media;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core.Import;

/// <summary>What to fetch: a video, or the stretch of it from <see cref="From"/> to <see cref="Until"/>.</summary>
public sealed record DownloadRequest(VideoLink Link, Rational? From = null, Rational? Until = null)
{
    /// <summary>
    /// A stretch is copied, not encoded again, so it can only begin on a key frame, and the first
    /// and last moments of the copy are the ones where a player's and an editor's ideas of the
    /// timing can differ. The stretch is therefore fetched with this much on either side, and the
    /// cuts that matter are made here, on frames that are whole and stand in the middle.
    /// </summary>
    public const int PaddingSeconds = 5;

    public bool IsRange => From is not null || Until is not null;

    public Rational PaddedFrom => Rational.Max(Rational.Zero, (From ?? Rational.Zero) - PaddingSeconds);

    public Rational? PaddedUntil => Until + PaddingSeconds;

    /// <summary>In the name of the file, and how a second request for the same thing finds it.</summary>
    public string Key => IsRange
        ? $"{Link.Key} {Seconds(From ?? Rational.Zero)}-{(Until is { } until ? Seconds(until) : "end")}"
        : Link.Key;

    /// <summary>Where in the fetched file the time given in the link, or else the start of the stretch, is.</summary>
    public Rational? PlayheadIn(SourceInfo source)
    {
        if ((Link.Start ?? From) is not { } wanted) return null;
        var place = wanted - (IsRange ? PaddedFrom : Rational.Zero);
        return Rational.Min(Rational.Max(Rational.Zero, place), source.Duration);
    }

    internal static string Seconds(Rational value) =>
        (TimeText.Units(value, TimeText.FullDecimals) / 1000m).ToString("0.###", CultureInfo.InvariantCulture);
}

public sealed record DownloadProgress(string Stage, double? Fraction, double? BytesPerSecond, double? SecondsLeft);

/// <summary>Fetches videos with yt-dlp.</summary>
public sealed class Downloader(string ytDlp, string? ffmpeg, string folder)
{
    private const string Mark = "RTOOL";

    /// <summary>
    /// The arguments for one download. Never a cookie, a login or the user's own yt-dlp settings,
    /// which could add any of them.
    /// </summary>
    public static List<string> Arguments(DownloadRequest request, string folder, string? ffmpeg)
    {
        List<string> arguments =
        [
            "--ignore-config", "--no-playlist", "--no-cookies", "--no-cookies-from-browser", "--no-mtime",
            "--windows-filenames", "--no-overwrites", "--no-simulate", "--newline", "--progress", "--color", "never",
            "--progress-template", $"download:{Mark}|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s",
            "--progress-template", $"postprocess:{Mark}|joining|||||",

            // Frames first, then lines: 720p60 tells more about a run than 1080p30. Of what is left,
            // the codec every machine here decodes on its card. Nothing is encoded again.
            "-f", "bv*[height<=1080]+ba/b[height<=1080]/bv*+ba/b",
            "-S", "fps,res:1080,vcodec:h264,acodec:aac",
            "--merge-output-format", "mp4/mkv",
        ];
        if (ffmpeg is not null) arguments.AddRange(["--ffmpeg-location", ffmpeg]);

        if (request.IsRange)
        {
            string until = request.PaddedUntil is { } end ? DownloadRequest.Seconds(end) : "inf";
            arguments.AddRange(["--download-sections", $"*{DownloadRequest.Seconds(request.PaddedFrom)}-{until}"]);
        }

        arguments.AddRange(
        [
            // A per cent sign in the folder would be read as part of the template.
            "-P", folder,
            "-o", $"%(title).80B [{request.Key}].%(ext)s",
            "--print", $"after_move:{Mark}-FILE|%(filepath)s",
            "--", request.Link.Url,
        ]);
        return arguments;
    }

    /// <summary>A progress line of <see cref="Arguments"/>, or null for any other line.</summary>
    public static DownloadProgress? ParseProgress(string line)
    {
        string[] fields = line.Trim().Split('|');
        if (fields.Length < 7 || fields[0] != Mark) return null;
        if (fields[1] == "joining") return new DownloadProgress("Merging video and audio", null, null, null);

        double? total = Number(fields[3]) ?? Number(fields[4]);
        double? done = Number(fields[2]);
        double? fraction = fields[1] == "finished" ? 1 : done / total;
        return new DownloadProgress("Downloading", fraction is { } f && double.IsFinite(f) ? Math.Clamp(f, 0, 1) : null, Number(fields[5]), Number(fields[6]));
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    /// <summary>The file an earlier download of the same thing left, or null.</summary>
    public string? Cached(DownloadRequest request)
    {
        if (!Directory.Exists(folder)) return null;
        string tag = $" [{request.Key}].";
        return Directory.EnumerateFiles(folder)
            .Where(f => Path.GetFileName(f).LastIndexOf(tag, StringComparison.Ordinal) is >= 0 and var at
                        && Path.GetFileName(f)[(at + tag.Length)..] is "mp4" or "mkv" or "webm" or "mov")
            .MaxBy(File.GetLastWriteTimeUtc);
    }

    /// <summary>Fetches it, or finds it already fetched, and returns the file. Stopping leaves no half of one.</summary>
    public string Download(DownloadRequest request, Action<DownloadProgress>? progress, CancellationToken cancel)
    {
        if (Cached(request) is { } cached) return cached;

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MediaException($"Couldn't create the download folder: {ex.Message}", ex);
        }

        progress?.Invoke(new DownloadProgress("Getting video info", null, null, null));
        string? file = null;
        bool finished = false;
        try
        {
            // Which of the two outputs its progress goes to depends on its version and on what else
            // was asked for, so both are read the same way.
            void Line(string line)
            {
                if (line.StartsWith(Mark + "-FILE|", StringComparison.Ordinal)) file = line[(Mark.Length + 6)..].Trim();
                else if (ParseProgress(line) is { } step) progress?.Invoke(step);
            }

            using var process = new ToolProcess(ytDlp, Arguments(request, folder, ffmpeg), output: Line, error: Line, cancel: cancel);
            int code = process.Wait();
            cancel.ThrowIfCancellationRequested();
            if (code != 0) throw new MediaException(Explain(process.Errors));
            file = file is not null && File.Exists(file) ? file : Cached(request);
            if (file is null) throw new MediaException("yt-dlp finished but didn't save a file");
            finished = true;
            return file;
        }
        finally
        {
            if (!finished) RemoveParts(request);
        }
    }

    /// <summary>The site's own reason, without the program's trimmings.</summary>
    internal static string Explain(string errors)
    {
        string? line = errors.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal));
        if (line is null) return "yt-dlp failed: " + (errors.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "no message");

        var text = new StringBuilder(line[6..].Trim());
        if (text.Length > 0 && text[0] == '[' && text.ToString().IndexOf(": ", StringComparison.Ordinal) is > 0 and var end) text.Remove(0, end + 2);
        string reason = text.ToString();
        int advice = reason.IndexOf(". Use --", StringComparison.Ordinal);
        if (advice < 0) advice = reason.IndexOf("; please report", StringComparison.Ordinal);
        return advice > 0 ? reason[..advice] : reason;
    }

    /// <summary>Only files with this download's own tag in their name, and never a finished one: there was none when it began.</summary>
    private void RemoveParts(DownloadRequest request)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            bool all = true;
            try
            {
                foreach (string part in Directory.EnumerateFiles(folder).Where(f => Path.GetFileName(f).Contains($" [{request.Key}].", StringComparison.Ordinal)))
                {
                    try
                    {
                        File.Delete(part);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        all = false;
                    }
                }
            }
            catch (IOException)
            {
                return;
            }

            if (all) return;
            Thread.Sleep(100);
        }
    }
}
