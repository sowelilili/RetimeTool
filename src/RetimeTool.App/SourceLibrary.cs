using RetimeTool.Core.Media;

namespace RetimeTool.App;

/// <summary>The video files of the project, each opened and listed once, on a worker thread. Render thread only.</summary>
public sealed class SourceLibrary(Action<Action> post)
{
    public sealed class Entry(string path)
    {
        public string Path { get; } = path;

        public SourceInfo? Source { get; internal set; }

        public string? Error { get; internal set; }

        /// <summary>The file is not where the project says, which locating it can mend.</summary>
        public bool IsMissing { get; internal set; }

        public double Progress { get; internal set; }

        public bool IsLoading => Source is null && Error is null;

        internal CancellationTokenSource Cancel { get; } = new();
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Counts every file that finished opening, for whoever caches something made from them.</summary>
    public int Version { get; private set; }

    /// <summary>Called on the render thread when a file has been opened.</summary>
    public event Action<SourceInfo>? Opened;

    public bool IsBusy => _entries.Values.Any(e => e.IsLoading);

    /// <summary>The file's state, starting to open it when it is asked for the first time.</summary>
    public Entry Get(string path)
    {
        if (_entries.TryGetValue(path, out var known)) return known;

        var entry = _entries[path] = new Entry(path);
        Task.Run(() =>
        {
            SourceInfo? source = null;
            string? error = null;
            try
            {
                source = MediaProbe.Open(path, new Report(value => entry.Progress = value), entry.Cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // Whatever is wrong with one file, the others are still there to work on.
                error = ex.Message;
            }

            post(() =>
            {
                if (!_entries.TryGetValue(path, out var still) || still != entry) return;
                entry.Source = source;
                entry.Error = error;
                entry.IsMissing = !File.Exists(path);
                Version++;
                if (source is not null) Opened?.Invoke(source);
            });
        });
        return entry;
    }

    public SourceInfo? Open(string path) => Get(path).Source;

    /// <summary>Forgets a file that failed, so that it is tried again.</summary>
    public void Retry(string path)
    {
        if (_entries.Remove(path, out var entry)) entry.Cancel.Cancel();
        Version++;
    }

    /// <summary>Lets go of the files that are in no lane and in no undo step worth keeping them for.</summary>
    public void Clear()
    {
        foreach (var entry in _entries.Values) entry.Cancel.Cancel();
        _entries.Clear();
        Version++;
    }

    private sealed class Report(Action<double> report) : IProgress<double>
    {
        void IProgress<double>.Report(double value) => report(value);
    }
}
