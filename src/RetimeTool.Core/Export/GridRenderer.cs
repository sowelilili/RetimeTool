using System.Collections.Concurrent;
using RetimeTool.Core.Media;
using RetimeTool.Core.Timing;
using SkiaSharp;

namespace RetimeTool.Core.Export;

/// <summary>
/// Produces the finished frames of a plan, one after another from any starting frame, for the
/// encoder. The comparison preview gets its pictures in another order and by other means, but makes
/// a cell out of a picture with the same <see cref="PictureScaler"/> and puts the cells and the words
/// together with the same <see cref="GridComposer"/>, so what was previewed is what is exported.
/// <para>
/// Each lane is decoded and scaled on a thread of its own, a few pictures ahead; <see cref="Next"/>
/// puts them together on the caller's thread.
/// </para>
/// </summary>
public sealed class GridRenderer : IDisposable
{
    private readonly RenderPlan _plan;
    private readonly LanePump?[] _pumps;
    private readonly GridComposer _composer;

    public GridRenderer(RenderPlan plan, DecodeMode mode, long startFrame = 0)
    {
        _plan = plan;
        Position = Math.Clamp(startFrame, 0, plan.TotalFrames);
        _composer = new GridComposer(plan);
        _pumps = new LanePump?[plan.Lanes.Count];
        for (int i = 0; i < _pumps.Length; i++)
        {
            if (Position < plan.Lanes[i].Schedule.EndFrame) _pumps[i] = new LanePump(plan.Lanes[i], mode, Position);
        }
    }

    /// <summary>The number of the frame <see cref="Next"/> will draw.</summary>
    public long Position { get; private set; }

    /// <summary>Frames a file listed but could not give, for which a neighbour was shown.</summary>
    public int Substituted => _pumps.Sum(p => p?.Substituted ?? 0);

    /// <summary>Draws the next frame, waiting for its pictures if need be. False after the last one.</summary>
    public bool Next(Canvas output, CancellationToken cancel = default)
    {
        if (Position >= _plan.TotalFrames) return false;

        _composer.Compose(output, Position, lane => _pumps[lane]?.PictureFor(Position, cancel));
        Position++;
        return true;
    }

    public void Dispose()
    {
        foreach (var pump in _pumps) pump?.Stop();
        foreach (var pump in _pumps) pump?.Dispose();
        _composer.Dispose();
    }
}

/// <summary>Puts one output frame together: the cells' pictures at their places and the words over them.</summary>
public sealed class GridComposer(RenderPlan plan) : IDisposable
{
    private readonly OverlayPainter _painter = new(plan);

    /// <param name="picture">
    /// The cell-sized picture of a lane at this frame, asked for only while the lane is running; null
    /// leaves its cell black.
    /// </param>
    public void Compose(Canvas output, long frame, Func<int, Canvas?> picture)
    {
        output.Clear();
        for (int i = 0; i < plan.Lanes.Count; i++)
        {
            var lane = plan.Lanes[i];
            if (frame < lane.Schedule.EndFrame && picture(i) is { } cell) output.Put(cell, lane.Cell.X, lane.Cell.Y);
            _painter.Draw(output, i, frame);
        }
    }

    public void Dispose() => _painter.Dispose();
}

/// <summary>The words over the grid: names, running timers and the finished cells.</summary>
internal sealed class OverlayPainter : IDisposable
{
    private readonly RenderPlan _plan;
    private readonly TextPainter _text = new();
    private readonly OverlayImage?[] _labels;
    private readonly OverlayImage?[] _finished;
    private OverlayImage? _timer;
    private (string Time, float Size, float Room) _timerIs;

    public OverlayPainter(RenderPlan plan)
    {
        _plan = plan;
        _labels = new OverlayImage?[plan.Lanes.Count];
        _finished = new OverlayImage?[plan.Lanes.Count];
    }

    public void Draw(Canvas output, int index, long frame)
    {
        var lane = _plan.Lanes[index];
        var settings = _plan.Settings;
        float size = Size(lane.Cell);

        if (frame >= lane.Schedule.EndFrame)
        {
            bool winner = settings.HighlightWinner && _plan.Lanes.Count > 1 && _plan.IsFastest(index);
            _finished[index] ??= _text.Finish(lane.Cell.Width, lane.Cell.Height, size, settings.Labels ? lane.Label : null,
                Colour(lane), _plan.FinalText(index), winner ? TextPainter.Winner : TextPainter.White, _plan.GapText(index));
            _finished[index]!.Draw(output, lane.Cell.X, lane.Cell.Y, lane.Cell);
            return;
        }

        float margin = size * 0.45f;
        float room = lane.Cell.Width - 2 * margin;
        OverlayImage? label = null;
        if (settings.Labels)
        {
            label = _labels[index] ??= _text.Plate(lane.Label, size, TextPainter.White, room, Colour(lane));
            Place(output, lane.Cell, label, settings.LabelCorner, margin, 0);
        }

        if (settings.Timer && _plan.TimerText(index, frame) is { } time)
        {
            var timer = Timer(time, size * 1.15f, room);

            // Both in the same corner: the timer goes on the inner side of the name.
            float beside = label is not null && settings.TimerCorner == settings.LabelCorner ? label.Height + margin * 0.5f : 0;
            Place(output, lane.Cell, timer, settings.TimerCorner, margin, beside);
        }
    }

    /// <summary>Lanes that run together have the same time on them, and cells of one size: it is drawn once.</summary>
    private OverlayImage Timer(string time, float size, float room)
    {
        if (_timer is null || _timerIs != (time, size, room))
        {
            _timer = _text.Plate(time, size, TextPainter.White, room);
            _timerIs = (time, size, room);
        }

        return _timer;
    }

    private float Size(Box cell)
    {
        // By the 16:9 part of the cell, so that tall cells do not get giant letters.
        double height = Math.Min(cell.Height, cell.Width * 9.0 / 16);
        double share = _plan.Settings.TimerSize switch { TextSize.Small => 0.052, TextSize.Large => 0.1, _ => 0.072 };
        return (float)Math.Max(9, height * share);
    }

    private static SKColor Colour(RenderLane lane) => new((byte)(lane.Colour >> 16), (byte)(lane.Colour >> 8), (byte)lane.Colour);

    private static void Place(Canvas output, Box cell, OverlayImage image, Corner corner, float margin, float inward)
    {
        float x = corner switch
        {
            Corner.TopLeft or Corner.BottomLeft => margin,
            Corner.TopRight or Corner.BottomRight => cell.Width - image.Width - margin,
            _ => (cell.Width - image.Width) / 2f,
        };
        float y = corner is Corner.TopLeft or Corner.TopCentre or Corner.TopRight
            ? margin + inward
            : cell.Height - image.Height - margin - inward;
        image.Draw(output, cell.X + (int)x, cell.Y + (int)y, cell);
    }

    public void Dispose() => _text.Dispose();
}

/// <summary>Decodes and scales one lane ahead of the renderer.</summary>
internal sealed class LanePump : IDisposable
{
    private const int Ahead = 6;

    /// <summary>A scaled picture and the output frames it is on screen for.</summary>
    private readonly record struct Shown(Canvas Picture, long From, long Until);

    private readonly RenderLane _lane;
    private readonly DecodeMode _mode;
    private readonly BlockingCollection<Canvas> _free = new();
    private readonly BlockingCollection<Shown> _ready = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private readonly long _start;

    private Shown? _current;
    private Exception? _error;

    public LanePump(RenderLane lane, DecodeMode mode, long start)
    {
        _lane = lane;
        _mode = mode;
        _start = start;
        for (int i = 0; i < Ahead; i++) _free.Add(new Canvas(lane.Cell.Width, lane.Cell.Height));
        _thread = new Thread(Run) { IsBackground = true, Name = $"render lane {lane.LaneIndex + 1}" };
        _thread.Start();
    }

    public int Substituted { get; private set; }

    /// <summary>The picture for an output frame; frames are asked for in order. It stays the pump's own.</summary>
    public Canvas PictureFor(long frame, CancellationToken cancel)
    {
        while (_current is not { } current || frame >= current.Until)
        {
            if (_current is { } old) _free.Add(old.Picture, CancellationToken.None);
            _current = null;
            if (!_ready.TryTake(out var next, Timeout.Infinite, cancel))
            {
                throw new MediaException(_error?.Message ?? $"The pictures of {_lane.Label} ended early, at frame {frame}", _error);
            }

            _current = next;
        }

        if (frame < _current.Value.From) throw new InvalidOperationException($"Output frame {frame} was asked for after it had gone by");
        return _current.Value.Picture;
    }

    private void Run()
    {
        VideoDecoder? decoder = null;
        using var scaler = new PictureScaler();
        try
        {
            long at = _start;
            while (at < _lane.Schedule.EndFrame)
            {
                var (segment, _) = _lane.Schedule.At(at);
                if (decoder is null || !ReferenceEquals(decoder.Source, segment.Source))
                {
                    decoder?.Dispose();
                    decoder = null;
                    decoder = new VideoDecoder(segment.Source, _mode);
                }

                at = RunSegment(decoder, scaler, segment, at);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // It surfaces where the pictures are taken out.
            _error = ex;
        }
        finally
        {
            decoder?.Dispose();
            _ready.CompleteAdding();
        }
    }

    /// <summary>Renders one segment from output frame <paramref name="at"/> on and returns the first frame of the next.</summary>
    private long RunSegment(VideoDecoder decoder, PictureScaler scaler, TimedSegment segment, long at)
    {
        var show = Showing(segment, at);
        if (show is null) throw new InvalidOperationException("A segment with nothing to show");

        VideoFrame? last = null;
        try
        {
            decoder.Decode(show.Value.Frame, segment.Out - 1, frame =>
            {
                last?.Dispose();
                last = frame;

                // Normally this frame is the one due. When the file skipped the one due, this is the
                // nearest there is, and it is shown for it.
                while (show is { } due && due.Frame <= frame.Index)
                {
                    if (due.Frame != frame.Index) Substituted++;
                    Emit(scaler, frame, due.From, due.Until);
                    at = due.Until;
                    show = Showing(segment, at);
                }
            }, abandon: () => show is null || _stop.IsCancellationRequested, wanted: index => show is { } due && index >= due.Frame);

            _stop.Token.ThrowIfCancellationRequested();

            // The file ended before the segment did: hold its last picture for the time that is left.
            while (show is { } due)
            {
                if (last is null) throw new MediaException($"{segment.Source.Name} gave no pictures at frame {due.Frame}");
                Substituted++;
                Emit(scaler, last, due.From, due.Until);
                at = due.Until;
                show = Showing(segment, at);
            }
        }
        finally
        {
            last?.Dispose();
        }

        return at;
    }

    /// <summary>The source frame at an output frame and how long it stays, or null when another segment is on.</summary>
    private (int Frame, long From, long Until)? Showing(TimedSegment segment, long at)
    {
        var schedule = _lane.Schedule;
        if (at >= schedule.EndFrame) return null;
        var (on, frame) = schedule.At(at);
        if (!ReferenceEquals(on, segment)) return null;

        long until = at + 1;
        while (until < schedule.EndFrame && schedule.At(until) is var next && ReferenceEquals(next.Segment, segment) && next.Frame == frame) until++;
        return (frame, at, until);
    }

    private void Emit(PictureScaler scaler, VideoFrame frame, long from, long until)
    {
        var picture = _free.Take(_stop.Token);
        scaler.Draw(frame, _lane.Crop, picture);
        _ready.Add(new Shown(picture, from, until), _stop.Token);
    }

    public void Stop() => _stop.Cancel();

    public void Dispose()
    {
        Stop();
        _thread.Join();
        if (_current is { } current) current.Picture.Dispose();
        while (_ready.TryTake(out var shown)) shown.Picture.Dispose();
        while (_free.TryTake(out var picture)) picture.Dispose();
        _stop.Dispose();
        _ready.Dispose();
        _free.Dispose();
    }
}
