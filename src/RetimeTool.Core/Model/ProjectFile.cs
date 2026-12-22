using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RetimeTool.Core.Export;

namespace RetimeTool.Core.Model;

/// <summary>A project that cannot be read, with words for the person who opened it.</summary>
public sealed class ProjectFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Projects as <c>.retime</c> files: JSON, with every video named both by its full path and by its
/// path from the project file, so that a folder with both in it can be moved or sent as a whole.
/// </summary>
public static class ProjectFile
{
    public const string Extension = "retime";

    /// <summary>What projects were called while the app was Retime Grid; they still open.</summary>
    private const string OldExtension = "rgrid";

    public static bool IsProject(string path) =>
        Path.GetExtension(path).TrimStart('.') is var extension
        && (extension.Equals(Extension, StringComparison.OrdinalIgnoreCase) || extension.Equals(OldExtension, StringComparison.OrdinalIgnoreCase));

    /// <summary>1 had crops as a zoom and a centre, called picture; 2 has them as a box, called crop.</summary>
    private const int Version = 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record FileModel(int Version, List<LaneModel>? Lanes, ExportSettings? Export);

    private sealed record LaneModel(string? Label, string? Colour, double Volume, bool Muted, OldCrop? Picture, CropBox? Crop, List<PartModel>? Parts);

    private sealed record OldCrop(double Zoom, double CenterX, double CenterY);

    private sealed record PartModel(string? Path, string? RelativePath, long First, long End, string? TimeBase, List<Segment>? Segments);

    public static void Save(Project project, string path) => AtomicFile.WriteAllText(path, Write(project, Path.GetDirectoryName(Path.GetFullPath(path))));

    /// <exception cref="ProjectFileException">When it is not a project this app can read.</exception>
    public static Project Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProjectFileException($"Could not read {path}: {ex.Message}", ex);
        }

        return Read(text, Path.GetDirectoryName(Path.GetFullPath(path)));
    }

    /// <param name="folder">Where the project file is, for the relative paths; null leaves them out.</param>
    public static string Write(Project project, string? folder)
    {
        var lanes = project.Lanes.Select(lane => new LaneModel(lane.Label, $"#{lane.Colour:X6}", lane.Volume, lane.Muted, null, lane.Crop,
            lane.Parts.Select(p => new PartModel(p.Path, Relative(folder, p.Path), p.First, p.End, $"{p.TimeBaseNum}/{p.TimeBaseDen}", p.Segments.ToList())).ToList()));
        return JsonSerializer.Serialize(new FileModel(Version, lanes.ToList(), project.Export), Options);
    }

    public static Project Read(string text, string? folder)
    {
        FileModel? file;
        try
        {
            file = JsonSerializer.Deserialize<FileModel>(text, Options);
        }
        catch (JsonException ex)
        {
            throw new ProjectFileException("This is not a Retime Tool project, or it is damaged", ex);
        }

        if (file?.Lanes is null || file.Version <= 0) throw new ProjectFileException("This is not a Retime Tool project");
        if (file.Version > Version) throw new ProjectFileException("This project was made by a newer version of Retime Tool");

        var project = new Project { Export = Sane(file.Export ?? new ExportSettings()) };
        for (int i = 0; i < Math.Min(Lane.Count, file.Lanes.Count); i++)
        {
            var lane = file.Lanes[i];
            project = project.WithLane(i, new Lane
            {
                Label = lane.Label ?? string.Empty,
                Colour = Colour(lane.Colour) ?? Lane.DefaultColour(i),
                Volume = double.IsFinite(lane.Volume) ? Math.Clamp(lane.Volume, 0, 1) : 1,
                Muted = lane.Muted,
                Crop = lane is { Crop: null, Picture: { } old } ? CropBox.FromZoom(old.Zoom, old.CenterX, old.CenterY) : CropBox.Sane(lane.Crop),
                Parts = new((lane.Parts ?? []).Select(p => Part(p, folder))),
            });
        }

        return project;
    }

    private static Part Part(PartModel part, string? folder)
    {
        if (string.IsNullOrWhiteSpace(part.Path) || part.Segments is not { Count: > 0 }) throw new ProjectFileException("The project names a video without its path or its cuts");
        if (!Timing.Rational.TryParse(part.TimeBase, out var timeBase) || !timeBase.IsPositive) throw new ProjectFileException("The project has a video without a time base");

        long last = part.First;
        foreach (var segment in part.Segments)
        {
            if (segment.In < last || segment.Out <= segment.In || segment.Out > part.End) throw new ProjectFileException($"The cuts of {Path.GetFileName(part.Path)} are not in order");
            last = segment.Out;
        }

        return new Part(Find(part, folder), part.First, part.End, (long)timeBase.Num, (long)timeBase.Den, new(part.Segments));
    }

    /// <summary>
    /// The video beside the project first, as a copied folder still has the old full path in it and
    /// may be on the machine that path is real on. A file that is nowhere keeps its full path, which
    /// is what is shown while it is missing.
    /// </summary>
    private static string Find(PartModel part, string? folder)
    {
        if (folder is not null && !string.IsNullOrEmpty(part.RelativePath))
        {
            string beside = Path.GetFullPath(Path.Combine(folder, part.RelativePath));
            if (File.Exists(beside)) return beside;
        }

        return part.Path!;
    }

    private static string? Relative(string? folder, string path)
    {
        if (folder is null) return null;
        string relative = Path.GetRelativePath(folder, path);
        return Path.IsPathRooted(relative) ? null : relative;
    }

    private static int? Colour(string? text) =>
        text is { Length: 7 } && text[0] == '#' && int.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out int value) ? value : null;

    private static ExportSettings Sane(ExportSettings export) => export with
    {
        Height = export.Height is 720 or 1080 or 1440 or 2160 ? export.Height : 1080,
        TargetMegabytes = Math.Clamp(export.TargetMegabytes, 1, 4000),
        TimerDecimals = export.TimerDecimals == 3 ? 3 : 2,
        TailSeconds = Math.Clamp(export.TailSeconds, 0, 30),
        AudioLane = Math.Clamp(export.AudioLane, 0, Lane.Count - 1),
        Encoder = export.Encoder ?? string.Empty,
    };
}
