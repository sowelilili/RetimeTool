using System.Text.Json;
using RetimeTool.Core.Timing;

namespace RetimeTool.Core;

/// <summary>The app's own settings, in <c>settings.json</c> in the data folder.</summary>
public sealed class AppSettings
{
    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string FfmpegPath { get; set; } = string.Empty;

    public string YtDlpPath { get; set; } = string.Empty;

    /// <summary>Empty for the default, <see cref="DefaultDownloadFolder"/>.</summary>
    public string DownloadFolder { get; set; } = string.Empty;

    /// <summary>Decode previews and exports on the graphics card where it can.</summary>
    public bool HardwareDecoding { get; set; } = true;

    /// <summary>How many decimals times have on the panels, in the comparison and in exports: 1, 2 or 3.</summary>
    public int Decimals
    {
        get => _decimals;
        set => _decimals = Math.Clamp(value, TimeText.FewestDecimals, TimeText.FullDecimals);
    }

    private int _decimals = TimeText.UsualDecimals;

    public string LastVideoFolder { get; set; } = string.Empty;

    public string LastProjectFolder { get; set; } = string.Empty;

    public string LastExportFolder { get; set; } = string.Empty;

    /// <summary>The project file the autosaved session belongs to, if it has been saved.</summary>
    public string LastProject { get; set; } = string.Empty;

    public int? WindowWidth { get; set; }

    public int? WindowHeight { get; set; }

    public int? WindowX { get; set; }

    public int? WindowY { get; set; }

    public bool WindowMaximized { get; set; }

    public static string DefaultDownloadFolder
    {
        get
        {
            string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (string.IsNullOrEmpty(videos)) videos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
            return Path.Combine(videos, "Retime Tool");
        }
    }

    public string Downloads => string.IsNullOrWhiteSpace(DownloadFolder) ? DefaultDownloadFolder : DownloadFolder;

    /// <summary>What is there, or the defaults for whatever is missing or cannot be read.</summary>
    public static AppSettings Load(string dataFolder)
    {
        try
        {
            string path = Path.Combine(dataFolder, FileName);
            if (File.Exists(path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Settings are preferences: starting with the usual ones beats not starting.
        }

        return new AppSettings();
    }

    /// <summary>Null when saved, else why not.</summary>
    public string? Save(string dataFolder)
    {
        try
        {
            AtomicFile.WriteAllText(Path.Combine(dataFolder, FileName), JsonSerializer.Serialize(this, Options));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}
