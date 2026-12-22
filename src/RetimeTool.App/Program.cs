using System.Globalization;
using RetimeTool.App;
using RetimeTool.Core;
using RetimeTool.Core.Export;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

// Before anything writes a line: a GUI application started from a terminal has to attach itself
// to that terminal's console to be read there.
ParentConsole.Attach();

double exitAfter = 0;
string? dataDir = null, screenshot = null, export = null, show = null;
var open = new List<string>();
(int, int)? size = null;
float scale = 1;
Rational? at = null;
bool overwrite = false;
InputScript? script = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--exit-after" when i + 1 < args.Length:
            double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out exitAfter);
            break;
        case AppPaths.Flag when i + 1 < args.Length:
            dataDir = args[++i];
            break;
        case "--open":
            while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) open.Add(args[++i]);
            break;
        case "--screenshot" when i + 1 < args.Length:
            screenshot = args[++i];
            break;
        case "--export" when i + 1 < args.Length:
            export = args[++i];
            break;
        case "--overwrite":
            overwrite = true;
            break;
        case "--show" when i + 1 < args.Length:
            show = args[++i];
            break;
        case "--at" when i + 1 < args.Length:
            if (TimeText.TryParse(args[++i], out var time)) at = time;
            break;
        case "--size" when i + 1 < args.Length:
            string[] sides = args[++i].Split('x');
            if (sides.Length == 2 && int.TryParse(sides[0], out int w) && int.TryParse(sides[1], out int h)) size = (w, h);
            break;
        case "--scale" when i + 1 < args.Length:
            // Not in the help: display scaling made up for tests and screenshots, as 1.5 for 150%.
            if (!float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out scale)) scale = 1;
            break;
        case "--do" when i + 1 < args.Length:
            try
            {
                script = InputScript.Parse(args[++i]);
            }
            catch (FormatException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }

            break;
        case "--help" or "-h":
            Console.WriteLine($"{AppVersion.Name}: retime speedruns to the frame and compare up to four");
            Console.WriteLine("  <files>                 videos to load, or one .retime project");
            Console.WriteLine("  --open <files>          the same");
            Console.WriteLine("  --data-dir <path>       keep settings and the session there (default %APPDATA%\\RetimeTool)");
            Console.WriteLine("  --export <out.mp4>      export without opening the window, print a summary and exit");
            Console.WriteLine("  --overwrite             let --export replace an existing file");
            Console.WriteLine("  --exit-after <seconds>  close after this long and print a summary, without audio");
            Console.WriteLine("  --screenshot <file.png> with --exit-after, save the last frame");
            Console.WriteLine("  --show <what>           with --exit-after, open: comparison, play, export, import, settings, shortcuts, crop, drop");
            Console.WriteLine("  --at <time>             with --exit-after, put the playheads or the comparison there");
            Console.WriteLine("  --do <actions>          with --exit-after, made-up input: \"key ctrl+Z; click 300 200; wheel 300 200 -1 shift\"");
            Console.WriteLine("  --size <w>x<h>          with --exit-after, the window's size");
            return 0;
        default:
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Unknown option or missing value: {args[i]}. See --help.");
                return 2;
            }

            open.Add(args[i]);
            break;
    }
}

// Before anything opens a file: the data folder is where every one of the app's own lives.
if (dataDir is not null) AppPaths.Use(dataDir);
AppPaths.EnsureRoot();
var settings = AppSettings.Load(AppPaths.Root);

if (export is not null) return ExportOnly(open, export, overwrite, settings);

var state = new AppState(settings, AppPaths.Root) { Silent = exitAfter > 0 };
if (open.Count > 0) state.Drop(open.Select(Path.GetFullPath).ToList(), null);
else state.RestoreSession();

var headless = new HeadlessRun { ExitAfter = exitAfter, Screenshot = screenshot, Show = show, At = at, Size = size, Scale = scale, Script = script };
using var window = new AppWindow(state, headless);
window.Run();
if (window.Failure is { } failure) Console.Error.WriteLine($"Retime Tool exited on {failure.GetType().Name}: {failure.Message}");
if (exitAfter > 0) Console.WriteLine($"{Summary(state)} comparison=[{headless.Comparison}]");
return window.Failure is null ? 0 : 1;

static string Summary(AppState state)
{
    static string Three(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    var lanes = state.Lanes.Where(l => !l.Lane.IsEmpty).Select(l =>
        $"[{l.Index + 1} \"{l.Lane.Label}\" time={(l.Timing is { } t ? TimeText.Format(t.Duration) : "?")} frames={l.Timing?.Frames} "
        + $"place={l.Place} exact={l.WasExact} pieces={l.Timing?.Segments.Count} crop={(l.Timeline?.Locate(l.Place).Piece.Source is { } c && new CropEdit(c.Width, c.Height).Pixels(l.Lane.Crop) is var (x0, y0, x1, y1) ? $"{x0},{y0},{x1},{y1}" : "?")} "
        + $"cropping={l.Cropping} view={Three(l.ViewStart)}+{Three(l.ViewSpan)} marked={(l.Selection is { } s ? $"{s.From}-{s.Until}" : "none")} buttons={l.Buttons} room={l.ButtonRoom:0} muted={l.Lane.Muted}]");
    return $"summary: data=\"{state.DataFolder}\" lanes={state.Lanes.Count(l => !l.Lane.IsEmpty)} {string.Join(" ", lanes)} focus={state.Focus + 1} "
           + $"notices=[{string.Join(" | ", state.Notices.Select(n => n.Text))}]";
}

// --export: the project or the files as they are, through the same plan and the same exporter as
// the window uses.
static int ExportOnly(List<string> open, string path, bool overwrite, AppSettings settings)
{
    try
    {
        var project = new Project();
        var sources = new Dictionary<string, SourceInfo>(StringComparer.OrdinalIgnoreCase);
        SourceInfo Source(string file)
        {
            if (!sources.TryGetValue(file, out var source)) sources[file] = source = MediaProbe.Open(file);
            return source;
        }

        if (open.Count == 1 && ProjectFile.IsProject(open[0]))
        {
            project = ProjectFile.Load(open[0]);
        }
        else
        {
            if (open.Count is 0 or > Lane.Count) throw new MediaException("--export needs --open with a project or with one to four videos");
            for (int i = 0; i < open.Count; i++)
            {
                project = project.WithLane(i, project.Lanes[i] with { Label = Path.GetFileNameWithoutExtension(open[i]), Parts = [Source(Path.GetFullPath(open[i])).NewPart()] });
            }
        }

        for (int lane = 0; lane < Lane.Count; lane++)
        {
            for (int p = 0; p < project.Lanes[lane].Parts.Count; p++)
            {
                var part = project.Lanes[lane].Parts[p];
                var source = Source(part.Path);
                if (source.Adopt(part) is not { } fitting) throw new MediaException($"The cuts don't fit {source.Name}");
                project = project.WithLane(lane, LaneEdits.WithPart(project.Lanes[lane], p, fitting));
            }
        }

        string ffmpeg = Encoders.FindFfmpeg(settings.FfmpegPath) ?? throw new MediaException("ffmpeg.exe not found");
        var plan = RenderPlan.Create(project, sources.GetValueOrDefault, settings.Decimals);
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        double told = 0;
        var exporter = new Exporter(ffmpeg, Path.Combine(AppPaths.Root, "work")) { Decode = settings.HardwareDecoding ? DecodeMode.HardwareFirst : DecodeMode.SoftwareOnly };
        var result = exporter.Run(plan, path, overwrite, p =>
        {
            if (p.Fraction < told) return;
            told = p.Fraction + 0.1;
            Console.WriteLine($"{p.Fraction:0%} {p.Stage}");
        }, cancel.Token);

        for (int i = 0; i < plan.Lanes.Count; i++) Console.WriteLine($"{plan.Lanes[i].Label}: {plan.FinalText(i)} {plan.GapText(i)}");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"summary: out=\"{result.Path}\" size={plan.Layout.Width}x{plan.Layout.Height} rate={result.Rate} frames={result.Frames} encoder={result.Encoder} bytes={result.Bytes} substituted={result.Substituted} seconds={result.Elapsed.TotalSeconds:0.00} speed={plan.Duration.ToDouble() / result.Elapsed.TotalSeconds:0.00}x"));
        return 0;
    }
    catch (Exception ex) when (ex is MediaException or ProjectFileException or OperationCanceledException)
    {
        Console.Error.WriteLine($"--export: {ex.Message}");
        return 1;
    }
}
