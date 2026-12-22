using System.Collections.Concurrent;
using RetimeTool.Core;
using RetimeTool.Core.Export;
using RetimeTool.Core.Import;
using RetimeTool.Core.Media;
using RetimeTool.Core.Model;
using RetimeTool.Core.Playback;
using RetimeTool.Core.Timing;

namespace RetimeTool.App;

public enum NoticeKind { Info, Success, Warning, Error }

public sealed record Notice(NoticeKind Kind, string Text)
{
    public double Left { get; set; } = Kind is NoticeKind.Error ? 9 : 5;
}

/// <summary>An export that is running or has ended.</summary>
public sealed class ExportJob(string path)
{
    public string Path { get; } = path;

    public CancellationTokenSource Cancel { get; } = new();

    public ExportProgress Progress { get; set; } = new("Starting", 0, 0, 0, null);

    public ExportResult? Result { get; set; }

    public string? Error { get; set; }

    public bool IsRunning { get; set; } = true;
}

/// <summary>
/// Everything the window shows and everything its buttons do. All of it runs on the render thread;
/// work that takes time runs elsewhere and comes back through <see cref="Post"/>.
/// </summary>
public sealed class AppState : IDisposable
{
    /// <summary>How long after the last change the session is written.</summary>
    private const double AutosaveDelay = 1.5;

    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly List<Notice> _notices = [];
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private int _autosaved;
    private int _changed;
    private double _sinceChange;
    private double _sinceLent;

    public AppState(AppSettings settings, string dataFolder)
    {
        Settings = settings;
        DataFolder = dataFolder;
        Session = new EditSession();
        Library = new SourceLibrary(Post);
        Library.Opened += OnOpened;
        Lanes = [.. Enumerable.Range(0, Lane.Count).Select(i => new LaneView(this) { Index = i })];
    }

    public AppSettings Settings { get; }

    public string DataFolder { get; }

    public EditSession Session { get; }

    public SourceLibrary Library { get; }

    public LaneView[] Lanes { get; }

    /// <summary>Open decoders on their way between the lanes and the comparison.</summary>
    public DecoderPool Decoders { get; } = new();

    /// <summary>Has the window draw again; for any thread.</summary>
    public Action Wake { get; set; } = () => { };

    /// <summary>The lane the keyboard works on.</summary>
    public int Focus { get; set; }

    public LaneView Focused => Lanes[Focus];

    public string? ProjectPath { get; private set; }

    public IReadOnlyList<Notice> Notices => _notices;

    public ComparisonPlayer? Comparison { get; private set; }

    public ExportJob? Export { get; private set; }

    /// <summary>For runs nobody is sitting in front of: no sound is played, and the saved session is read but never written.</summary>
    public bool Silent { get; init; }

    public DecodeMode DecodeMode => Settings.HardwareDecoding ? DecodeMode.HardwareFirst : DecodeMode.SoftwareOnly;

    /// <summary>The project file's name, or what an unsaved one is called.</summary>
    public string Title => ProjectPath is null ? "Untitled" : Path.GetFileNameWithoutExtension(ProjectPath);

    // ------------------------------------------------------------------ every frame

    /// <summary>Runs something on the render thread at the start of the next frame.</summary>
    public void Post(Action action)
    {
        _posted.Enqueue(action);
        Wake();
    }

    /// <summary>True while something on the screen changes by itself: then it is drawn as often as the display shows it.</summary>
    public bool IsMoving => !_posted.IsEmpty || Comparison is { Error: null } and ({ IsPlaying: true } or { IsReady: false })
        || (Comparison is null && Lanes.Any(l => l.IsMoving));

    /// <summary>True while there is something to tell about work going on elsewhere, a few times a second.</summary>
    public bool IsWorking => Library.IsBusy || Export is { IsRunning: true } || InstallProgress is not null || Notices.Count > 0
        || Lanes.Any(l => l.Download is not null || l.Opening.Count > 0);

    /// <summary>
    /// True when everything that was asked for is there: files open, and the pictures at the playheads
    /// the exact ones. What plays is as settled as it gets.
    /// </summary>
    public bool IsSettled => _posted.IsEmpty && !Library.IsBusy && Lanes.All(l => l.Download is null && l.Opening.Count == 0)
        && (Comparison is { } player ? player.Error is not null || player.IsReady || player.IsPlaying : Lanes.All(l => l.IsPlaying || !l.IsMoving));

    public void Tick(double seconds)
    {
        while (_posted.TryDequeue(out var action)) action();
        foreach (var lane in Lanes)
        {
            if (lane.Opening.Count > 0) FinishOpening(lane);
            lane.Tick(hidden: Comparison is not null);
        }

        // What nobody has taken after a few seconds is not going to be taken; it would keep its file open.
        _sinceLent = Decoders.Count == 0 ? 0 : _sinceLent + seconds;
        if (_sinceLent > 5) Decoders.Clear();

        for (int i = _notices.Count - 1; i >= 0; i--)
        {
            _notices[i].Left -= seconds;
            if (_notices[i].Left <= 0) _notices.RemoveAt(i);
        }

        if (Session.Version != _changed)
        {
            _changed = Session.Version;
            _sinceChange = 0;
        }
        else if (_changed != _autosaved)
        {
            _sinceChange += seconds;
            if (_sinceChange > AutosaveDelay) Autosave();
        }
    }

    public void Toast(NoticeKind kind, string text)
    {
        _notices.RemoveAll(n => n.Text == text);
        _notices.Add(new Notice(kind, text));
        if (_notices.Count > 5) _notices.RemoveAt(0);
    }

    /// <summary>Does slow work on another thread and its ending on this one, where errors become messages.</summary>
    public void Work<T>(Func<T> work, Action<T> done, Action<Exception>? failed = null) => Task.Run(() =>
    {
        try
        {
            var result = work();
            Post(() => done(result));
        }
        catch (Exception ex)
        {
            Post(() =>
            {
                if (failed is not null) failed(ex);
                else if (ex is not OperationCanceledException) Toast(NoticeKind.Error, ex.Message);
            });
        }
    });

    // ------------------------------------------------------------------ files into lanes

    /// <summary>Lanes that show something, in order: these are the cells of the grid.</summary>
    public IEnumerable<LaneView> Used => Lanes.Where(l => l.IsUsed);

    /// <summary>
    /// The number a panel goes by, in menus and on the keyboard: its place among those with a video,
    /// as they stand on the screen, and after them the empty ones.
    /// </summary>
    public int NumberOf(int lane)
    {
        bool used = Lanes[lane].IsUsed;
        int before = Lanes.Take(lane).Count(l => l.IsUsed == used);
        return 1 + before + (used ? 0 : Used.Count());
    }

    public LaneView? FirstEmpty => Lanes.FirstOrDefault(l => !l.IsUsed);

    /// <summary>Asks "replace or append" about files dropped on a lane that has some; set by a drop, cleared by the dialog.</summary>
    public (int Lane, IReadOnlyList<string> Files)? DropQuestion { get; set; }

    public void Drop(IReadOnlyList<string> files, int? under)
    {
        var plan = DropPlan.For(files, under, [.. Lanes.Select(l => l.IsUsed)], Focus);
        if (plan.Project is { } project)
        {
            Unsaved(() => OpenProject(project));
            return;
        }

        foreach (var (lane, file) in plan.Load) AddFile(lane, file, append: false);
        if (plan.Load.Count > 0) Focus = plan.Load[0].Lane;
        DropQuestion = plan.Ask;
        if (plan.Left.Count > 0)
        {
            Toast(NoticeKind.Warning, plan.Left.All(DropPlan.IsVideo)
                ? $"Only four videos fit. Left out: {string.Join(", ", plan.Left.Select(Path.GetFileName))}"
                : $"Not a video or project: {string.Join(", ", plan.Left.Where(f => !DropPlan.IsVideo(f)).Select(Path.GetFileName))}");
        }
    }

    /// <summary>Opens a file and puts it in a lane when it is open; the lane shows how far that is.</summary>
    public void AddFile(int lane, string file, bool append, DownloadRequest? from = null)
    {
        file = Path.GetFullPath(file);
        if (from is null && Path.GetDirectoryName(file) is { } folder) Settings.LastVideoFolder = folder;
        if (Library.Get(file).Error is not null) Library.Retry(file);

        var entry = Library.Get(file);
        var view = Lanes[lane];
        view.Opening.Add(new LaneOpening(entry, append, from));
    }

    private void FinishOpening(LaneView view)
    {
        while (view.Opening.Count > 0 && !view.Opening[0].Entry.IsLoading)
        {
            var (entry, append, from) = view.Opening[0];
            view.Opening.RemoveAt(0);
            if (entry.Source is not { } source)
            {
                Toast(NoticeKind.Error, entry.Error ?? "Couldn't open this file");
                continue;
            }

            var lane = view.Lane;
            bool first = lane.IsEmpty || !append;
            var next = first
                ? lane with { Parts = [source.NewPart()], Crop = CropBox.Whole, Label = LabelFor(source.Path) }
                : LaneEdits.Append(lane, source.NewPart());
            Session.Apply(view.Index, next);
            view.Tick();
            if (first) view.ShowAll();

            int firstPlace = view.Timeline?.Pieces[^1].FirstFrame ?? 0;
            int frame = from?.PlayheadIn(source) is { } time ? source.FrameAtTime(time) : 0;
            view.Go(firstPlace + frame);
        }
    }

    private void OnOpened(SourceInfo source)
    {
        // A project's cuts are on the clock of the file they were made on. If another file is there
        // now under that name, they are moved over to it or the lane says that they do not fit.
        for (int i = 0; i < Lane.Count; i++)
        {
            for (int p = 0; p < Session[i].Parts.Count; p++)
            {
                var part = Session[i].Parts[p];
                if (!string.Equals(part.Path, source.Path, StringComparison.OrdinalIgnoreCase)) continue;
                var adopted = source.Adopt(part);
                if (adopted == part) continue;
                Session.Apply(i, LaneEdits.WithPart(Session[i], p, adopted ?? source.NewPart()));
                Toast(NoticeKind.Warning, adopted is null
                    ? $"{source.Name} isn't the video you made the cuts on. Start, end and cuts were reset."
                    : $"{source.Name} has changed since you made the cuts. Check start, end and cuts.");
            }
        }
    }

    /// <summary>Puts another file where a missing one was, and keeps the cuts that fit it.</summary>
    public void Locate(string missing, string file)
    {
        file = Path.GetFullPath(file);
        Library.Retry(file);
        Work(() => MediaProbe.Open(file), source =>
        {
            int changed = 0;
            for (int i = 0; i < Lane.Count; i++)
            {
                var lane = Session[i];
                for (int p = 0; p < lane.Parts.Count; p++)
                {
                    if (!string.Equals(lane.Parts[p].Path, missing, StringComparison.OrdinalIgnoreCase)) continue;
                    if (source.Adopt(lane.Parts[p]) is { } part)
                    {
                        lane = LaneEdits.WithPart(lane, p, part);
                        changed++;
                    }
                    else
                    {
                        Toast(NoticeKind.Error, $"The cuts don't fit {source.Name}. It's a different video.");
                    }
                }

                Session.Apply(i, lane);
            }

            if (changed > 0) Toast(NoticeKind.Success, $"Found {source.Name}");
        });
    }

    /// <summary>A name to begin with: the file's own, without what the downloader put on the end.</summary>
    private static string LabelFor(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        int tag = name.LastIndexOf(" [", StringComparison.Ordinal);
        if (tag > 0 && name.EndsWith(']') && name[(tag + 2)..] is var key && (key.StartsWith("yt-") || key.StartsWith("tv-") || key.StartsWith("tc-"))) name = name[..tag];
        return name.Length > 40 ? name[..40].TrimEnd() : name;
    }

    public void ClearLane(int lane)
    {
        Lanes[lane].Opening.Clear();
        Lanes[lane].Download?.Cancel.Cancel();
        Session.Apply(lane, Lane.Empty with { Colour = Session[lane].Colour });
    }

    public void SwapLanes(int a, int b)
    {
        Session.Swap(a, b);
        (Lanes[a], Lanes[b]) = (Lanes[b], Lanes[a]);
        Lanes[a].Index = a;
        Lanes[b].Index = b;
        Focus = b;
    }

    // ------------------------------------------------------------------ one stretch, one panel

    /// <summary>Why a stretch cannot go to a panel of its own, or null when it can.</summary>
    public string? NoPanel => FirstEmpty is null ? "All four panels are in use. Remove a video first." : null;

    /// <summary>Puts the marked range of a lane into the first empty panel, and takes it out of the lane or leaves it there.</summary>
    public void SendSelection(LaneView view, bool move)
    {
        if (view.Timeline is not { } timeline || view.Selection is not { } range)
        {
            Toast(NoticeKind.Info, "Select something first: Shift+drag on the timeline, or use A and B");
            return;
        }

        if (!move)
        {
            if (Send(view, range.From, range.Until, null)) view.ClearSelection();
            return;
        }

        if (RangeEdits.Cut(timeline, view.Lane, range.From, range.Until) is not { } rest)
        {
            Toast(NoticeKind.Warning, "That's the whole run, so nothing would be left here. Copy it to a new panel instead.");
            return;
        }

        if (!Send(view, range.From, range.Until, rest)) return;
        view.ClearSelection();
        view.Tick();
        view.Go(range.From);
    }

    /// <summary>Puts the cut-out section at a place into the first empty panel. The lane stays as it is.</summary>
    public void SendSection(LaneView view, int place)
    {
        if (view.Timeline is { } timeline && RangeEdits.SectionAt(timeline, place) is var (from, until)) Send(view, from, until, null);
    }

    /// <param name="rest">What the lane is from now on, or null to leave it.</param>
    private bool Send(LaneView view, int from, int until, Lane? rest)
    {
        if (FirstEmpty is not { } target)
        {
            Toast(NoticeKind.Warning, NoPanel!);
            return false;
        }

        // The picture, the volume and the mute come along; the colour tells the two apart.
        var taken = Lanes.Where(l => !l.Lane.IsEmpty).Select(l => RenderPlan.Name(l.Lane, l.Index));
        var sent = view.Lane with
        {
            Parts = RangeEdits.Take(view.Timeline!, view.Lane, from, until),
            Label = RangeEdits.LabelFor(RenderPlan.Name(view.Lane, view.Index), taken),
            Colour = Lane.DefaultColour(target.Index),
        };

        // A range that was cut out already leaves the lane unchanged when it is moved.
        if (rest is null || rest == view.Lane) Session.Apply(target.Index, sent);
        else Session.ApplyBoth(view.Index, rest, target.Index, sent);
        target.Tick();
        target.ShowAll();
        target.GoToStart();
        Focus = target.Index;
        return true;
    }

    /// <summary>Undoes in a lane, and in the other one when both halves of a move are the last thing done.</summary>
    public void Undo(int lane)
    {
        int? partner = Session.UndoPartner(lane);
        Session.Undo(lane);

        // The panel a move had made is gone with it: the keyboard goes back to where the move came from.
        if (partner is { } other && Session[lane].IsEmpty) Focus = other;
    }

    public void Redo(int lane) => Session.Redo(lane);

    // ------------------------------------------------------------------ projects

    /// <summary>What to do once the user has decided about unsaved changes; null when nothing is being asked.</summary>
    public Action? AfterUnsaved { get; set; }

    public void Unsaved(Action next)
    {
        if (Session.IsDirty && !Session.Project.IsEmpty) AfterUnsaved = next;
        else next();
    }

    public void NewProject()
    {
        StartOver();
        Session.Load(new Project { Export = Session.Project.Export });
        SetProjectPath(null);
    }

    public bool OpenProject(string path)
    {
        try
        {
            var project = ProjectFile.Load(path);
            StartOver();
            Session.Load(project);
            SetProjectPath(Path.GetFullPath(path));
            Settings.LastProjectFolder = Path.GetDirectoryName(ProjectPath) ?? string.Empty;
            return true;
        }
        catch (ProjectFileException ex)
        {
            Toast(NoticeKind.Error, ex.Message);
            return false;
        }
    }

    private void StartOver()
    {
        CloseComparison();
        foreach (var lane in Lanes)
        {
            lane.Stop();
            lane.Opening.Clear();
            lane.Download?.Cancel.Cancel();
        }

        Library.Clear();
        Decoders.Clear();
        Focus = 0;
    }

    private void SetProjectPath(string? path)
    {
        ProjectPath = path;
        Settings.LastProject = path ?? string.Empty;
    }

    public void Save(Action? then = null)
    {
        if (ProjectPath is { } path) SaveTo(path, then);
        else SaveAs(then);
    }

    public void SaveAs(Action? then = null) => Ask(
        FileDialog.SaveAsync("Save project", FileDialog.Projects, Settings.LastProjectFolder, (ProjectPath is null ? SuggestedName : Title) + ".retime", ProjectFile.Extension),
        files => SaveTo(files[0], then));

    private void SaveTo(string path, Action? then)
    {
        try
        {
            ProjectFile.Save(Session.Project, path);
            Session.MarkSaved();
            SetProjectPath(path);
            Settings.LastProjectFolder = Path.GetDirectoryName(path) ?? string.Empty;
            Toast(NoticeKind.Success, $"Saved {Path.GetFileName(path)}");
            then?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast(NoticeKind.Error, $"Couldn't save the project: {ex.Message}");
        }
    }

    /// <summary>Brings the answer of a file dialog home; nothing happens after a cancel.</summary>
    public void Ask(Task<string[]> dialog, Action<string[]> chosen) => dialog.ContinueWith(task => Post(() =>
    {
        if (task.IsFaulted) Toast(NoticeKind.Error, task.Exception!.InnerException!.Message);
        else if (task.Result.Length > 0) chosen(task.Result);
    }), TaskScheduler.Default);

    public void OpenDialog(int? lane, bool append = false) => Ask(
        FileDialog.OpenAsync(append ? "Append videos" : "Open videos", FileDialog.Videos, Settings.LastVideoFolder, several: true), files =>
        {
            if (append && lane is { } to)
            {
                foreach (string file in files) AddFile(to, file, append: true);
            }
            else
            {
                Drop(files, lane);
            }
        });

    public void OpenProjectDialog() => Unsaved(() => Ask(
        FileDialog.OpenAsync("Open project", FileDialog.Projects, Settings.LastProjectFolder, several: false), files => OpenProject(files[0])));

    // ------------------------------------------------------------------ the session

    private string SessionPath => Path.Combine(DataFolder, "session.retime");

    private void Autosave()
    {
        _autosaved = _changed;
        if (Silent) return;
        try
        {
            ProjectFile.Save(Session.Project, SessionPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast(NoticeKind.Warning, $"Autosave failed: {ex.Message}");
        }
    }

    /// <summary>Brings back what was on the desk when the app was last closed, saved or not.</summary>
    public void RestoreSession()
    {
        if (!File.Exists(SessionPath)) return;
        try
        {
            var session = ProjectFile.Load(SessionPath);
            if (Settings.LastProject is { Length: > 0 } last && File.Exists(last))
            {
                // What the file holds is what "unsaved changes" are changes from.
                Session.Load(ProjectFile.Load(last));
                ProjectPath = last;
            }

            Session.Load(session, asSaved: false);
        }
        catch (ProjectFileException ex)
        {
            Toast(NoticeKind.Warning, $"Couldn't restore your last session: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ links

    public string? FindYtDlp() => YtDlpInstaller.Find(Settings.YtDlpPath, DataFolder);

    /// <summary>0 to 1 while yt-dlp itself is being fetched.</summary>
    public double? InstallProgress { get; private set; }

    public void InstallYtDlp()
    {
        if (InstallProgress is not null) return;
        InstallProgress = 0;
        var installer = new YtDlpInstaller(_http, DataFolder);
        Work(() => installer.InstallAsync(p => InstallProgress = p, CancellationToken.None).GetAwaiter().GetResult(), path =>
        {
            InstallProgress = null;
            Settings.YtDlpPath = string.Empty;
            Toast(NoticeKind.Success, "yt-dlp is ready");
        }, ex =>
        {
            InstallProgress = null;
            Toast(NoticeKind.Error, ex.Message);
        });
    }

    public void StartImport(int lane, DownloadRequest request, bool append)
    {
        if (FindYtDlp() is not { } ytDlp)
        {
            Toast(NoticeKind.Error, "yt-dlp not found");
            return;
        }

        var view = Lanes[lane];
        view.Download?.Cancel.Cancel();
        var download = view.Download = new LaneDownload(request, append);
        var downloader = new Downloader(ytDlp, Encoders.FindFfmpeg(Settings.FfmpegPath), Settings.Downloads);
        Work(() => downloader.Download(request, p => download.Progress = p, download.Cancel.Token), file =>
        {
            if (view.Download != download) return;
            view.Download = null;
            AddFile(view.Index, file, append, request);
        }, ex =>
        {
            if (view.Download == download) view.Download = null;
            if (ex is not OperationCanceledException) Toast(NoticeKind.Error, ex.Message);
        });
    }

    // ------------------------------------------------------------------ comparison and export

    /// <summary>Null when the grid can be made, else what is in the way.</summary>
    public string? NotReady
    {
        get
        {
            if (Session.Project.IsEmpty) return "Open a video first";
            foreach (var view in Lanes)
            {
                if (!view.Lane.IsEmpty && view.Timing is null) return $"{RenderPlan.Name(view.Lane, view.Index)} isn't ready. Its file is missing or still opening.";
            }

            return null;
        }
    }

    public RenderPlan? Plan(ExportSettings? settings = null)
    {
        if (NotReady is not null) return null;
        return RenderPlan.Create(settings is null ? Session.Project : Session.Project with { Export = settings }, Library.Open, Settings.Decimals);
    }

    /// <summary>The shape of a lane's cell in the export, for the crop frame.</summary>
    public Box CellOf(int lane)
    {
        var export = Session.Project.Export;
        var used = Lanes.Where(l => !l.Lane.IsEmpty).Select(l => l.Index).ToList();
        var layout = GridLayout.For(used.Count, export.Arrangement, export.Height, export.TrimFrame);
        return layout.Cells[Math.Max(0, used.IndexOf(lane))];
    }

    public void OpenComparison()
    {
        // Drawn at 720 lines whatever the export's size: nobody can see more in a window, and it
        // leaves the machine room to keep up.
        if (Plan(Session.Project.Export with { Height = 720 }) is not { } plan)
        {
            Toast(NoticeKind.Warning, NotReady ?? "The comparison isn't ready yet");
            return;
        }

        CloseComparison();
        foreach (var lane in Lanes) lane.Rest();
        Comparison = new ComparisonPlayer(plan, DecodeMode, sound: !Silent, Decoders, Wake);
    }

    /// <summary>Changes the decimals of every time in the app; an open comparison goes on where it was.</summary>
    public void SetDecimals(int decimals)
    {
        if (decimals == Settings.Decimals) return;
        Settings.Decimals = decimals;
        if (Settings.Save(DataFolder) is { } error) Toast(NoticeKind.Error, $"Couldn't save the settings: {error}");
        if (Comparison is not { } old) return;
        long at = old.Position;
        bool playing = old.IsPlaying;
        OpenComparison();
        Comparison?.Seek(at);
        if (playing) Comparison?.Play();
    }

    public void CloseComparison()
    {
        Comparison?.Dispose();
        Comparison = null;
    }

    /// <summary>A file name made of the lanes' names.</summary>
    public string SuggestedName
    {
        get
        {
            string name = string.Join(" vs ", Lanes.Where(l => !l.Lane.IsEmpty).Select(l => RenderPlan.Name(l.Lane, l.Index)));
            foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, ' ');
            name = name.Trim().TrimEnd('.');
            return name.Length switch { 0 => "Comparison", > 120 => name[..120].TrimEnd(), _ => name };
        }
    }

    public void StartExport(string path)
    {
        if (Export is { IsRunning: true } || Plan() is not { } plan) return;
        if (Encoders.FindFfmpeg(Settings.FfmpegPath) is not { } ffmpeg)
        {
            Toast(NoticeKind.Error, "ffmpeg.exe not found. Set its path in Settings.");
            return;
        }

        CloseComparison();
        foreach (var lane in Lanes) lane.Stop();
        Settings.LastExportFolder = Path.GetDirectoryName(path) ?? string.Empty;
        var job = Export = new ExportJob(path);
        var exporter = new Exporter(ffmpeg, Path.Combine(DataFolder, "work")) { Decode = DecodeMode };
        Work(() => exporter.Run(plan, path, overwrite: true, p => job.Progress = p, job.Cancel.Token), result =>
        {
            job.Result = result;
            job.IsRunning = false;
        }, ex =>
        {
            job.Error = ex is OperationCanceledException ? null : ex.Message;
            job.IsRunning = false;
            if (ex is OperationCanceledException && Export == job) Export = null;
        });
    }

    public void ForgetExport()
    {
        if (Export is { IsRunning: false }) Export = null;
    }

    public void Dispose()
    {
        if (_changed != _autosaved || Session.Version != _autosaved) Autosave();
        if (Export is { IsRunning: true } job)
        {
            // ffmpeg would end by itself without us, but its half-written file would stay.
            job.Cancel.Cancel();
            for (int i = 0; i < 100 && job.IsRunning; i++)
            {
                Thread.Sleep(50);
                while (_posted.TryDequeue(out var action)) action();
            }
        }

        CloseComparison();
        foreach (var lane in Lanes) lane.Dispose();
        Decoders.Dispose();

        // The same for a download: give it a moment to clear its half away.
        for (int i = 0; i < 60 && Lanes.Any(l => l.Download is not null); i++)
        {
            Thread.Sleep(50);
            while (_posted.TryDequeue(out var action)) action();
        }

        _http.Dispose();
    }
}
