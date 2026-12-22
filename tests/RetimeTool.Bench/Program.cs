using System.Diagnostics;
using System.Globalization;
using RetimeTool.App;
using RetimeTool.Core;
using RetimeTool.Core.Playback;

// Measures the real window on a real project: RetimeTool.Bench <project> <scratch data folder> [scenario ...]
// Scenarios: lanes, scrub, open, play, step, jump, drag, idle. All of them when none is named.
// The project's videos are only read. Nobody's settings are touched: the data folder is the scratch one.

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 2)
{
    Console.Error.WriteLine("RetimeTool.Bench <project> <scratch data folder> [lanes scrub open play step jump drag idle]");
    return 2;
}

AppPaths.Use(args[1]);
AppPaths.EnsureRoot();
var state = new AppState(new AppSettings { HardwareDecoding = !args.Contains("software") }, AppPaths.Root) { Silent = true };
if (!state.OpenProject(args[0])) return 1;

var wanted = args.Skip(2).Where(a => a != "software").ToHashSet();
var bench = new Bench(state, wanted);
HeadlessRun? run = null;
bench.Resting = resting => { if (run is not null) run.AlwaysDraws = !resting; };
var headless = run = new HeadlessRun { ExitAfter = 1e9, Size = (1600, 900), EachFrame = _ => bench.Next(), FrameMade = bench.Made };
using var window = new AppWindow(state, headless);
bench.Done = window.Close;
window.Run();
return window.Failure is null ? 0 : 1;

internal sealed class Bench
{
    private readonly AppState _state;
    private readonly HashSet<string> _wanted;
    private readonly IEnumerator<object?> _script;
    private readonly List<double> _made = [];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Process _process = Process.GetCurrentProcess();

    private ulong _cycles;
    private double _since;
    private long _allocated;
    private bool _over;

    public Bench(AppState state, HashSet<string> wanted)
    {
        _state = state;
        _wanted = wanted;
        _script = Script().GetEnumerator();
    }

    public Action? Done { get; set; }

    /// <summary>Lets the window stop drawing while nothing moves, as it does for people.</summary>
    public Action<bool>? Resting { get; set; }

    public void Made(double milliseconds) => _made.Add(milliseconds);

    public void Next()
    {
        if (_over || _script.MoveNext()) return;
        _over = true;
        Done?.Invoke();
    }

    private static readonly double Megahertz = Convert.ToDouble(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 3000));

    [System.Runtime.InteropServices.DllImport("kernel32")]
    private static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);

    private double Now => _watch.Elapsed.TotalMilliseconds;

    private bool Wants(string name) => _wanted.Count == 0 || _wanted.Contains(name);

    private void Begin()
    {
        _made.Clear();
        _process.Refresh();
        QueryProcessCycleTime(_process.Handle, out _cycles);
        _allocated = GC.GetTotalAllocatedBytes();
        _since = Now;
    }

    private void End(string name, string more = "")
    {
        double wall = Now - _since;
        _process.Refresh();

        // Processor time is counted in whole ticks of 15 ms and misses threads that wake for less; the
        // cycle counter does not. It runs at the processor's rated speed, which Stopwatch cannot tell.
        QueryProcessCycleTime(_process.Handle, out ulong cycles);
        double cores = (cycles - _cycles) / (wall * Megahertz * 1000);
        double allocated = (GC.GetTotalAllocatedBytes() - _allocated) / 1024.0 / Math.Max(1, _made.Count);
        Console.WriteLine($"{name,-22} ui p50 {At(_made, 0.5):0.00} p95 {At(_made, 0.95):0.00} p99 {At(_made, 0.99):0.00} max {At(_made, 1):0.0} ms, {_made.Count / wall * 1000:0} fps, {cores:0.00} cores, {allocated:0} KB/frame, {_process.PrivateMemorySize64 >> 20} MB private{(more.Length > 0 ? "\n                         " + more : "")}");
    }

    private static double At(List<double> values, double share)
    {
        if (values.Count == 0) return double.NaN;
        var sorted = values.Order().ToList();
        return sorted[Math.Min(sorted.Count - 1, (int)(share * sorted.Count))];
    }

    private static string Three(List<double> values) => $"median {At(values, 0.5):0} p90 {At(values, 0.9):0} worst {At(values, 1):0} ms";

    private IEnumerable<object?> Wait(double milliseconds)
    {
        double until = Now + milliseconds;
        while (Now < until) yield return null;
    }

    /// <summary>Asked of the number of the frame on the screen as well, not only of what the lane says about it.</summary>
    private static bool Ready(LaneView view) => view.IsExact && view.Timeline is { } timeline && timeline.Locate(view.Place).Frame is var frame
        && view.ShownFrame == Math.Min(frame, timeline.Locate(view.Place).Piece.Source.FrameCount - 1);

    private IEnumerable<object?> Script()
    {
        double begin = Now;
        while (_state.Library.IsBusy || !_state.Lanes.Where(l => !l.Lane.IsEmpty).All(Ready)) yield return null;
        Console.WriteLine($"four lanes on screen after {Now - begin:0} ms");
        foreach (var _ in Wait(1500)) yield return null;

        if (Wants("lanes"))
        {
            Resting?.Invoke(true);
            Begin();
            foreach (var _ in Wait(5000)) yield return null;
            End("lanes, idle");
            Resting?.Invoke(false);
        }

        if (Wants("scrub"))
        {
            foreach (int lane in new[] { 0, 1 })
            {
                var view = _state.Lanes[lane];
                int all = view.Timeline!.End;
                foreach (var _ in Drag($"lane {lane + 1}", 2500, t => (long)(all * (0.1 + 0.8 * t)), view)) yield return null;
                foreach (var _ in Drag($"lane {lane + 1}", 2500, t => (long)(all * (0.9 - 0.8 * t)), view)) yield return null;
                foreach (var _ in Drag($"lane {lane + 1} slow", 2500, t => (long)(all * 0.5 + 450 * t), view)) yield return null;
                foreach (var _ in Drag($"lane {lane + 1} slow", 2500, t => (long)(all * 0.5 + 450 - 450 * t), view)) yield return null;

                var random = new Random(3);
                var any = new List<double>();
                var exact = new List<double>();
                Begin();
                for (int i = 0; i < 15; i++)
                {
                    int before = view.ShownFrame, to = random.Next(all);
                    view.Go(to, follow: false);
                    double from = Now, first = -1;
                    while (true)
                    {
                        yield return null;
                        if (first < 0 && (view.ShownFrame != before || Ready(view))) first = Now - from;
                        if (Ready(view)) break;
                    }

                    any.Add(first);
                    exact.Add(Now - from);
                    foreach (var _ in Wait(200)) yield return null;
                }

                End($"lane {lane + 1} jumps", $"first picture {Three(any)}; exact {Three(exact)}");
            }
        }

        if (_wanted.Count > 0 && !_wanted.Overlaps(["open", "again", "play", "step", "jump", "drag", "idle"])) yield break;

        begin = Now;
        Begin();
        _state.OpenComparison();
        if (_state.Comparison is not { } player) throw new InvalidOperationException("No comparison");
        while (!Shown(player)) yield return null;
        End("open the comparison", $"on screen after {Now - begin:0} ms");
        foreach (var _ in Wait(1200)) yield return null;
        Begin();
        yield return null;
        End("a second later");
        if (Wants("again"))
        {
            _state.CloseComparison();
            foreach (var _ in Wait(1200)) yield return null;
            begin = Now;
            Begin();
            _state.OpenComparison();
            player = _state.Comparison!;
            while (!Shown(player)) yield return null;
            End("open it again", $"on screen after {Now - begin:0} ms");
            foreach (var _ in Wait(1200)) yield return null;
        }

        long total = player.Plan.TotalFrames;

        if (Wants("play"))
        {
            foreach (double at in new[] { 0.0, 0.35 })
            {
                player.Seek((long)(total * at));
                while (!Shown(player)) yield return null;
                foreach (var _ in Wait(500)) yield return null;
                var (shown, jumps) = player.Statistics;
                long start = player.Position;
                var gaps = new List<double>();
                int late = 0, repeated = 0, skipped = 0;
                Begin();
                player.Play();
                double until = Now + 8000;
                long lastPosition = start, lastShown = player.ShownFrame;
                while (Now < until)
                {
                    yield return null;
                    if (player.ShownFrame != player.Position) late++;
                    if (player.Position == lastPosition) repeated++;
                    if (player.ShownFrame > lastShown + 1) skipped += (int)(player.ShownFrame - lastShown - 1);
                    (lastPosition, lastShown) = (player.Position, player.ShownFrame);
                }

                End($"play from {at:0%}", $"{player.Statistics.Shown - shown} shown of {player.Position - start} due, {skipped} passed over, {late} screens behind the clock, {repeated} screens with nothing new due, {player.Statistics.Late - jumps} late");
                player.Pause();
                foreach (var _ in Wait(300)) yield return null;
            }
        }

        if (Wants("step"))
        {
            foreach (int direction in new[] { 1, -1 })
            {
                player.Seek(total / 3);
                while (!Shown(player)) yield return null;
                foreach (var _ in Wait(700)) yield return null;
                var times = new List<double>();
                Begin();
                for (int i = 0; i < 25; i++)
                {
                    player.Seek(player.Position + direction);
                    double from = Now;
                    do yield return null;
                    while (!Shown(player));
                    times.Add(Now - from);
                    foreach (var _ in Wait(80)) yield return null;
                }

                End($"step {direction:+0;-0}", Three(times));
            }
        }

        if (Wants("jump"))
        {
            var random = new Random(3);
            var any = new List<double>();
            var exact = new List<double>();
            Begin();
            for (int i = 0; i < 15; i++)
            {
                long shown = player.Statistics.Shown;
                player.Seek(random.NextInt64(total * 9 / 10));
                double from = Now, first = -1;
                while (true)
                {
                    yield return null;
                    if (first < 0 && player.Statistics.Shown != shown) first = Now - from;
                    if (Shown(player)) break;
                }

                any.Add(first < 0 ? Now - from : first);
                exact.Add(Now - from);
                foreach (var _ in Wait(250)) yield return null;
            }

            End("jumps", $"first picture {Three(any)}; exact {Three(exact)}");
        }

        if (Wants("drag"))
        {
            foreach (var _ in DragBar("bar", 3000, t => (long)(total * (0.05 + 0.8 * t)), player)) yield return null;
            foreach (var _ in DragBar("bar", 3000, t => (long)(total * (0.85 - 0.8 * t)), player)) yield return null;
            foreach (var _ in DragBar("bar slow", 3000, t => (long)(total * 0.4 + 400 * t), player)) yield return null;
            foreach (var _ in DragBar("bar slow", 3000, t => (long)(total * 0.4 + 400 - 400 * t), player)) yield return null;
        }

        if (Wants("idle"))
        {
            foreach (var _ in Wait(1500)) yield return null;
            Resting?.Invoke(true);
            Begin();
            foreach (var _ in Wait(5000)) yield return null;
            End("comparison, idle");
            Resting?.Invoke(false);
        }

        _state.CloseComparison();
        foreach (var _ in Wait(1000)) yield return null;
        Begin();
        yield return null;
        End("closed again");
    }

    private static bool Shown(ComparisonPlayer player) => player.ShownFrame == player.Position && player.IsReady;

    private IEnumerable<object?> Drag(string name, double length, Func<double, long> path, LaneView view)
    {
        long begin = path(0), end = path(1);
        view.Go((int)begin, follow: false);
        while (!Ready(view)) yield return null;
        foreach (var _ in Wait(400)) yield return null;
        var off = new List<double>();
        var gaps = new List<double>();
        int exact = 0, frames = 0, pictures = 0, last = view.ShownFrame;
        double changed = Now, from = Now;
        Begin();
        while (Now - from < length)
        {
            view.Go((int)path((Now - from) / length), follow: false);
            yield return null;
            frames++;
            if (Ready(view)) exact++;
            off.Add(Math.Abs(view.Timeline!.Locate(view.Place).Frame - view.ShownFrame));
            if (view.ShownFrame == last) continue;
            gaps.Add(Now - changed);
            (last, changed) = (view.ShownFrame, Now);
            pictures++;
        }

        double released = Now;
        while (!Ready(view)) yield return null;
        End($"{name} {(end > begin ? "->" : "<-")}", $"{pictures / length * 1000:0} pictures/s, longest without a new one {(gaps.Count == 0 ? length : gaps.Max()):0} ms, exact on {100.0 * exact / frames:0}% of screens, off by median {At(off, 0.5):0} p90 {At(off, 0.9):0} frames, exact {Now - released:0} ms after letting go");
    }

    private IEnumerable<object?> DragBar(string name, double length, Func<double, long> path, ComparisonPlayer player)
    {
        long begin = path(0), end = path(1);
        player.Seek(begin);
        while (!Shown(player)) yield return null;
        foreach (var _ in Wait(400)) yield return null;
        int exact = 0, frames = 0;
        var off = new List<double>();
        long shown = player.Statistics.Shown, first = shown;
        double changed = Now, from = Now, longest = 0;
        Begin();
        while (Now - from < length)
        {
            long to = path((Now - from) / length);
            if (to != player.Position) player.Seek(to);
            yield return null;
            frames++;
            off.Add(player.Off);
            if (Shown(player)) exact++;
            if (player.Statistics.Shown == shown) continue;
            longest = Math.Max(longest, Now - changed);
            (shown, changed) = (player.Statistics.Shown, Now);
        }

        longest = Math.Max(longest, Now - changed);
        double released = Now;
        while (!Shown(player)) yield return null;
        End($"{name} {(end > begin ? "->" : "<-")}", $"{(shown - first) / length * 1000:0} pictures/s, longest without a new one {longest:0} ms, exact on {100.0 * exact / frames:0}% of screens, off by median {At(off, 0.5):0} p90 {At(off, 0.9):0} frames, exact {Now - released:0} ms after letting go");
    }
}
