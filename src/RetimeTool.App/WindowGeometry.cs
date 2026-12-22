namespace RetimeTool.App;

/// <summary>
/// The main window's size and place: the size the layout is drawn for, and the rules that bring a
/// size and a position saved on some other desktop back onto this one. The usual and the smallest
/// size are in points and grow with the display's scaling; everything else is in pixels. All
/// arithmetic over plain rectangles; nothing in here asks GLFW anything.
/// </summary>
public static class WindowGeometry
{
    /// <summary>The client size the window opens at when nothing was saved.</summary>
    public const int DefaultWidth = 1280;

    public const int DefaultHeight = 800;

    public const int MinimumWidth = 900;

    public const int MinimumHeight = 600;

    /// <summary>One monitor's usable area, in the screen coordinates a window's position is in.</summary>
    public readonly record struct Area(int X, int Y, int Width, int Height, float Scale = 1)
    {
        public int Right => X + Width;

        public int Bottom => Y + Height;

        public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
    }

    /// <summary>The desktop a saved window is put back on when the caller knows of no monitors at all.</summary>
    public static Area Fallback => new(0, 0, DefaultWidth, DefaultHeight);

    /// <summary>
    /// The size to use and the position to ask for, or no position at all when the saved one is on a
    /// monitor this desktop no longer has and the window should open where the platform puts it.
    /// </summary>
    public static (int Width, int Height, int? X, int? Y) Restore(
        int? width, int? height, int? x, int? y, IReadOnlyList<Area> monitors)
    {
        var home = HomeMonitor(x, y, monitors);
        var (fittedWidth, fittedHeight) = Size(width, height, home);
        var place = Position(x, y, fittedWidth, fittedHeight, monitors);

        return (fittedWidth, fittedHeight, place?.X, place?.Y);
    }

    /// <summary>Never too small to work in, never bigger than the monitor it is opening on.</summary>
    public static (int Width, int Height) Size(int? width, int? height, Area monitor) =>
        (Fit(width, UiScale.Pixels(DefaultWidth, monitor.Scale), UiScale.Pixels(MinimumWidth, monitor.Scale), monitor.Width),
            Fit(height, UiScale.Pixels(DefaultHeight, monitor.Scale), UiScale.Pixels(MinimumHeight, monitor.Scale), monitor.Height));

    /// <summary>The smallest window on a monitor, which is never more than the monitor has.</summary>
    public static (int Width, int Height) Minimum(Area monitor) =>
        (Math.Min(UiScale.Pixels(MinimumWidth, monitor.Scale), monitor.Width), Math.Min(UiScale.Pixels(MinimumHeight, monitor.Scale), monitor.Height));

    /// <summary>
    /// Where to open, or null for "wherever the platform likes". A saved corner on a monitor that has
    /// gone away is dropped; one that hangs off its monitor's far edge is pulled back until it fits.
    /// </summary>
    public static (int X, int Y)? Position(int? x, int? y, int width, int height, IReadOnlyList<Area> monitors)
    {
        if (x is not { } left || y is not { } top) return null;

        foreach (var monitor in monitors)
        {
            if (!monitor.Contains(left, top)) continue;

            return (
                Math.Max(monitor.X, Math.Min(left, monitor.Right - width)),
                Math.Max(monitor.Y, Math.Min(top, monitor.Bottom - height)));
        }

        return null;
    }

    /// <summary>The monitor a saved corner is on, or the first.</summary>
    public static Area HomeMonitor(int? x, int? y, IReadOnlyList<Area> monitors)
    {
        if (monitors.Count == 0) return Fallback;

        if (x is { } left && y is { } top)
        {
            foreach (var monitor in monitors)
            {
                if (monitor.Contains(left, top)) return monitor;
            }
        }

        return monitors[0];
    }

    private static int Fit(int? saved, int usual, int floor, int available)
    {
        int wanted = saved is { } value && value > 0 ? value : usual;
        return Math.Max(Math.Min(floor, available), Math.Min(wanted, available));
    }
}
