using System.Text.RegularExpressions;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core.Import;

public enum VideoSite { YouTube, TwitchVideo, TwitchClip }

/// <summary>
/// A link to one video on YouTube or Twitch. What is handed to the downloader is not the pasted text
/// but an address put together here from the site and the video's id, so nothing else that came with
/// the paste reaches it.
/// </summary>
public sealed partial record VideoLink(VideoSite Site, string Id, Rational? Start)
{
    public string Url => Site switch
    {
        VideoSite.YouTube => $"https://www.youtube.com/watch?v={Id}",
        VideoSite.TwitchVideo => $"https://www.twitch.tv/videos/{Id}",
        _ => $"https://clips.twitch.tv/{Id}",
    };

    /// <summary>Names the video in file names; ids of different sites cannot be mixed up.</summary>
    public string Key => Site switch
    {
        VideoSite.YouTube => $"yt-{Id}",
        VideoSite.TwitchVideo => $"tv-{Id}",
        _ => $"tc-{Id}",
    };

    /// <summary>Null when it is a link this app imports, else why it is not.</summary>
    public static string? Parse(string? text, out VideoLink? link)
    {
        link = null;
        text = text?.Trim() ?? string.Empty;
        if (text.Length == 0) return "Paste a YouTube or Twitch link";
        if (text.Length > 2000 || text.Any(char.IsWhiteSpace)) return "That is not a single link";
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return "That is not a link";
        if (uri.Scheme is not ("http" or "https")) return "Only web links can be imported";
        if (!string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return "Only plain YouTube and Twitch links can be imported";

        string host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        else if (host.StartsWith("m.", StringComparison.Ordinal)) host = host[2..];

        string[] path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var query = Query(uri);
        string? First(int index) => index < path.Length ? path[index] : null;

        (VideoSite Site, string? Id)? found = host switch
        {
            "youtube.com" => First(0) switch
            {
                "watch" => (VideoSite.YouTube, query.GetValueOrDefault("v")),
                "shorts" or "live" or "embed" => (VideoSite.YouTube, First(1)),
                _ => null,
            },
            "youtu.be" => (VideoSite.YouTube, First(0)),
            "twitch.tv" => (First(0), First(1), First(2)) switch
            {
                ("videos", { } id, _) => (VideoSite.TwitchVideo, id),
                (_, "clip", { } slug) => (VideoSite.TwitchClip, slug),
                (_, "video" or "v", { } id) => (VideoSite.TwitchVideo, id),
                _ => null,
            },
            "clips.twitch.tv" => First(0) == "embed"
                ? (VideoSite.TwitchClip, query.GetValueOrDefault("clip"))
                : (VideoSite.TwitchClip, First(0)),
            _ => null,
        };

        if (found is null)
        {
            return host is "youtube.com" or "youtu.be" or "twitch.tv" or "clips.twitch.tv"
                ? "That link is not to a single video or clip"
                : "Only YouTube and Twitch links can be imported";
        }

        var (site, name) = found.Value;
        var shape = site switch { VideoSite.YouTube => YouTubeId(), VideoSite.TwitchVideo => TwitchId(), _ => ClipSlug() };
        if (name is null || !shape.IsMatch(name)) return "That link is not to a single video or clip";

        Rational? start = null;
        string? time = query.GetValueOrDefault("t") ?? query.GetValueOrDefault("start") ?? query.GetValueOrDefault("time_continue");
        if (time is null && uri.Fragment.StartsWith("#t=", StringComparison.Ordinal)) time = uri.Fragment[3..];
        if (TimeText.TryParse(time, out var seconds)) start = seconds;

        link = new VideoLink(site, name, start);
        return null;
    }

    private static Dictionary<string, string> Query(Uri uri)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string field in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = field.IndexOf('=');
            if (equals > 0) fields.TryAdd(field[..equals], Uri.UnescapeDataString(field[(equals + 1)..]));
        }

        return fields;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}\z")]
    private static partial Regex YouTubeId();

    [GeneratedRegex(@"^[0-9]{5,15}\z")]
    private static partial Regex TwitchId();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{3,120}\z")]
    private static partial Regex ClipSlug();
}
