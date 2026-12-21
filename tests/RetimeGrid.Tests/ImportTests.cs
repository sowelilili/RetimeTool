using System.Net;
using System.Security.Cryptography;
using RetimeGrid.Core.Import;
using RetimeGrid.Core.Media;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("retimegrid-import-").FullName;

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", null)]
    [InlineData("youtube.com/watch?feature=x&v=dQw4w9WgXcQ&list=PL123&t=1m30s", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "90")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ&t=75", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "75")]
    [InlineData(" https://youtu.be/dQw4w9WgXcQ?t=12.5 ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "25/2")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", null)]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ?start=30", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "30")]
    [InlineData("https://www.twitch.tv/videos/1234567890?t=1h2m3s", "https://www.twitch.tv/videos/1234567890", "3723")]
    [InlineData("https://www.twitch.tv/somebody/clip/FunnyClipName-abc_DEF123?filter=clips", "https://clips.twitch.tv/FunnyClipName-abc_DEF123", null)]
    [InlineData("https://clips.twitch.tv/FunnyClipName", "https://clips.twitch.tv/FunnyClipName", null)]
    public void Links_to_one_video_are_taken(string text, string url, string? start)
    {
        Assert.Null(VideoLink.Parse(text, out var link));
        Assert.Equal(url, link!.Url);
        Assert.Equal(start, link.Start?.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com.evil.net/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://notyoutube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com@evil.net/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://user:pw@youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com:8080/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/playlist?list=PL123")]
    [InlineData("https://www.youtube.com/@somebody")]
    [InlineData("https://www.youtube.com/watch?v=--exec")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXc%0A")]
    [InlineData("https://www.twitch.tv/somebody")]
    [InlineData("https://clips.twitch.tv/--exec")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ https://youtu.be/dQw4w9WgXcQ")]
    [InlineData("--exec calc")]
    public void Everything_else_is_refused(string text)
    {
        Assert.NotNull(VideoLink.Parse(text, out var link));
        Assert.Null(link);
    }

    private static DownloadRequest Request(string id, Rational? from = null, Rational? until = null) =>
        new(new VideoLink(VideoSite.YouTube, id, null), from, until);

    [Fact]
    public void The_downloader_is_told_exactly_what_to_do()
    {
        var plain = Downloader.Arguments(Request("dQw4w9WgXcQ"), @"D:\my 100% clips", @"C:\tools\ffmpeg.exe");
        Assert.Equal(["--", "https://www.youtube.com/watch?v=dQw4w9WgXcQ"], plain.TakeLast(2));
        Assert.Contains("--no-playlist", plain);
        Assert.Contains("--ignore-config", plain);
        Assert.Contains("--no-cookies-from-browser", plain);
        Assert.DoesNotContain(plain, a => a is "--cookies" or "--cookies-from-browser" or "--username" or "--netrc" or "--recode-video" or "--force-keyframes-at-cuts" or "--exec");
        Assert.DoesNotContain("--download-sections", plain);
        Assert.Equal(@"D:\my 100% clips", plain[plain.IndexOf("-P") + 1]);
        Assert.Equal(@"C:\tools\ffmpeg.exe", plain[plain.IndexOf("--ffmpeg-location") + 1]);

        var range = Downloader.Arguments(Request("dQw4w9WgXcQ", 90, new Rational(2005, 10)), "x", null);
        Assert.Equal("*85-205.5", range[range.IndexOf("--download-sections") + 1]);
        Assert.Contains("[yt-dQw4w9WgXcQ 90-200.5]", range[range.IndexOf("-o") + 1]);
        Assert.DoesNotContain("--ffmpeg-location", range);

        var start = Downloader.Arguments(Request("dQw4w9WgXcQ", 3), "x", null);
        Assert.Equal("*0-inf", start[start.IndexOf("--download-sections") + 1]);
    }

    [Fact]
    public void Progress_lines_are_read_and_others_are_not()
    {
        Assert.Equal(new DownloadProgress("Downloading", 0.25, 2048.5, 3), Downloader.ParseProgress("RGRID|downloading|250|NA|1000.0|2048.5|3"));
        Assert.Equal(new DownloadProgress("Downloading", null, null, null), Downloader.ParseProgress("RGRID|downloading|250|NA|NA|NA|NA"));
        Assert.Equal(1, Downloader.ParseProgress("RGRID|finished|1000|1000|NA|NA|NA")!.Fraction);
        Assert.Equal("Joining picture and sound", Downloader.ParseProgress("RGRID|joining|||||")!.Stage);
        Assert.Null(Downloader.ParseProgress("[download]  12.0% of 3MiB"));
        Assert.Null(Downloader.ParseProgress("RGRID"));
    }

    private static string FakeYtDlp
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "tests", "FakeYtDlp"))) folder = folder.Parent;
            return Directory.GetFiles(Path.Combine(folder!.FullName, "tests", "FakeYtDlp", "bin"), "FakeYtDlp.exe", SearchOption.AllDirectories)
                .MaxBy(File.GetLastWriteTimeUtc)!;
        }
    }

    [Fact]
    public void A_download_reports_progress_gives_the_file_and_is_not_repeated()
    {
        var downloader = new Downloader(FakeYtDlp, null, _folder);
        var steps = new List<DownloadProgress>();
        string file = downloader.Download(Request("good-vid_01", 10, 20), p =>
        {
            lock (steps) steps.Add(p);
        }, default);

        Assert.Equal("Tëst – 100% rún [yt-good-vid_01 10-20].mp4", Path.GetFileName(file));
        Assert.Equal("whole", File.ReadAllText(file));
        Assert.Contains(steps, s => s.Fraction == 0.75);
        Assert.Equal(Downloader.Arguments(Request("good-vid_01", 10, 20), _folder, null), File.ReadAllLines(Path.Combine(_folder, "arguments.txt")));

        File.Delete(Path.Combine(_folder, "arguments.txt"));
        Assert.Equal(file, downloader.Download(Request("good-vid_01", 10, 20), null, default));
        Assert.False(File.Exists(Path.Combine(_folder, "arguments.txt")));
        Assert.Null(downloader.Cached(Request("good-vid_01")));
        Assert.Null(downloader.Cached(Request("good-vid_01", 10, 21)));
    }

    [Fact]
    public async Task Stopping_a_download_leaves_no_part_and_touches_nothing_else()
    {
        var downloader = new Downloader(FakeYtDlp, null, _folder);
        string other = Path.Combine(_folder, "Other [yt-abcdefghijk].mp4");
        File.WriteAllText(other, "mine");
        using var cancel = new CancellationTokenSource();
        var running = Task.Run(() => downloader.Download(Request("slow-vid_01"), p =>
        {
            if (p.Fraction >= 0.75) cancel.Cancel();
        }, cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["Other [yt-abcdefghijk].mp4", "arguments.txt"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_failure_says_what_the_site_said()
    {
        var error = Assert.Throws<MediaException>(() => new Downloader(FakeYtDlp, null, _folder).Download(Request("gone-vid_01"), null, default));
        Assert.Equal("Private video. Sign in if you've been granted access", error.Message);
        Assert.Contains("could not be started", Assert.Throws<MediaException>(() =>
            new Downloader(Path.Combine(_folder, "nothing.exe"), null, _folder).Download(Request("good-vid_01"), null, default)).Message);
    }

    [Fact]
    public void The_playhead_goes_to_the_time_in_the_link()
    {
        var source = new SourceInfo("x", new Rational(1, 60), Enumerable.Range(0, 6000).Select(i => (long)i).ToArray(), [0], 6000, 60);
        var link = new VideoLink(VideoSite.YouTube, "dQw4w9WgXcQ", 50);
        Assert.Equal(50, new DownloadRequest(link).PlayheadIn(source));
        Assert.Equal(15, new DownloadRequest(link, 40, 60).PlayheadIn(source));
        Assert.Equal(5, new DownloadRequest(link with { Start = null }, 40, 60).PlayheadIn(source));
        Assert.Equal(2, new DownloadRequest(link with { Start = null }, 2, 60).PlayheadIn(source));
        Assert.Equal(100, new DownloadRequest(link with { Start = 5000 }).PlayheadIn(source));
        Assert.Null(new DownloadRequest(link with { Start = null }).PlayheadIn(source));
    }

    // ------------------------------------------------------------------ installing yt-dlp

    private sealed class FakeWeb(byte[] program, string sums) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            string url = request.RequestUri!.ToString();
            Asked.Add(url);
            HttpContent? content = url.EndsWith("SHA2-256SUMS", StringComparison.Ordinal) ? new StringContent(sums)
                : url.EndsWith("yt-dlp.exe", StringComparison.Ordinal) ? new ByteArrayContent(program) : null;
            return Task.FromResult(new HttpResponseMessage(content is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = content });
        }
    }

    [Fact]
    public async Task Yt_dlp_is_installed_only_when_its_checksum_is_right()
    {
        byte[] program = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7))];
        string sum = Convert.ToHexString(SHA256.HashData(program)).ToLowerInvariant();
        string sums = $"{new string('0', 64)}  yt-dlp\n{sum}  yt-dlp.exe\n{new string('1', 64)}  yt-dlp_x86.exe\n";

        var web = new FakeWeb(program, sums);
        string path = await new YtDlpInstaller(new HttpClient(web), _folder).InstallAsync(null, default);
        Assert.Equal(program, File.ReadAllBytes(path));
        Assert.All(web.Asked, url => Assert.StartsWith("https://github.com/yt-dlp/yt-dlp/releases/latest/download/", url));
        Assert.Equal(path, YtDlpInstaller.Find(null, _folder));

        var tampered = new FakeWeb([.. program, 0], sums);
        await Assert.ThrowsAsync<MediaException>(() => new YtDlpInstaller(new HttpClient(tampered), _folder).InstallAsync(null, default));
        Assert.Equal(program, File.ReadAllBytes(path));
        await Assert.ThrowsAsync<MediaException>(() => new YtDlpInstaller(new HttpClient(new FakeWeb(program, "nothing")), _folder).InstallAsync(null, default));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
