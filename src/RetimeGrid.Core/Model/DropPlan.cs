namespace RetimeGrid.Core.Model;

/// <summary>
/// Where files dropped on the window go. One file goes to the lane it was dropped on, several go
/// into the empty lanes in order. Nothing that is already loaded is replaced without asking.
/// </summary>
public sealed record DropPlan
{
    /// <summary>A project file among the files is opened, and nothing else happens.</summary>
    public string? Project { get; private init; }

    public IReadOnlyList<(int Lane, string File)> Load { get; private init; } = [];

    /// <summary>The filled lane to ask "replace or append?" about, and the files that is about.</summary>
    public (int Lane, IReadOnlyList<string> Files)? Ask { get; private init; }

    /// <summary>Files that are not videos, or for which there was no room.</summary>
    public IReadOnlyList<string> Left { get; private init; } = [];

    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".webm", ".avi", ".ts", ".m2ts", ".mts", ".flv", ".m4v", ".wmv", ".mpg", ".mpeg", ".3gp", ".ogv", ".y4m",
    };

    public static bool IsVideo(string path) => Videos.Contains(Path.GetExtension(path));

    /// <param name="under">The lane under the cursor, or null when it was over none.</param>
    /// <param name="filled">For each lane, whether it has a video or one on the way.</param>
    /// <param name="focused">The lane to ask about when none was pointed at and all are filled.</param>
    public static DropPlan For(IReadOnlyList<string> files, int? under, IReadOnlyList<bool> filled, int focused)
    {
        if (files.FirstOrDefault(f => Path.GetExtension(f).Equals("." + ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) is { } project)
        {
            return new DropPlan { Project = project };
        }

        var videos = files.Where(IsVideo).ToList();
        var others = files.Where(f => !IsVideo(f)).ToList();
        if (videos.Count == 0) return new DropPlan { Left = others };

        var empty = Enumerable.Range(0, filled.Count).Where(i => !filled[i]).ToList();
        if (videos.Count == 1 && under is { } pointed)
        {
            return filled[pointed]
                ? new DropPlan { Ask = (pointed, videos), Left = others }
                : new DropPlan { Load = [(pointed, videos[0])], Left = others };
        }

        if (empty.Count == 0) return new DropPlan { Ask = (under ?? focused, videos), Left = others };

        // Several: from the empty lane that was pointed at on, then the ones before it.
        if (under is { } start) empty = [.. empty.Where(i => i >= start), .. empty.Where(i => i < start)];
        return new DropPlan
        {
            Load = videos.Take(empty.Count).Select((file, i) => (empty[i], file)).ToList(),
            Left = [.. videos.Skip(empty.Count), .. others],
        };
    }
}
