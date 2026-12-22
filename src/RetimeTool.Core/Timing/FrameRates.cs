namespace RetimeTool.Core.Timing;

/// <summary>Finding the true rate behind a list of timestamps, and snapping measured rates to the ones video uses.</summary>
public static class FrameRates
{
    public static readonly Rational Fps60 = 60;
    public static readonly Rational Fps5994 = new(60000, 1001);
    public static readonly Rational Fps30 = 30;
    public static readonly Rational Fps2997 = new(30000, 1001);

    private static readonly Rational[] Standard =
    [
        Fps60, Fps5994, Fps30, Fps2997, 50, 25, 24, new(24000, 1001), 120, new(120000, 1001), 48, 144, 240, 15, 20,
    ];

    /// <summary>
    /// The constant rate these timestamps were made from, or null when there is none.
    /// <para>
    /// Many files cannot write 1/60 s exactly: Matroska, WebM and anything that has been through a
    /// live stream round every timestamp to a whole millisecond, so a perfectly constant 60 fps
    /// reads 0, 17, 33, 50. A retime of such a file is "frames / fps", not the difference of two
    /// rounded numbers. So the timestamps are laid over the grid of each likely rate, and one that
    /// every single frame of the file fits, within that rounding, is the rate. One dropped or
    /// doubled frame moves everything after it by a whole frame time and no rate fits: that file
    /// has a variable rate and is timed by its timestamps.
    /// </para>
    /// </summary>
    public static Rational? Constant(IReadOnlyList<long> pts, Rational timeBase, params Rational?[] hints)
    {
        if (pts.Count == 0) return null;
        if (pts.Count == 1) return hints.FirstOrDefault(h => h is { IsPositive: true });

        Rational span = (pts[^1] - pts[0]) * timeBase;
        if (!span.IsPositive) return null;
        double average = (pts.Count - 1) / span.ToDouble();

        Rational? best = null;
        double bestSpread = double.MaxValue;
        foreach (var rate in Standard.Concat(hints.OfType<Rational>()))
        {
            if (!rate.IsPositive || Math.Abs(rate.ToDouble() / average - 1) > 0.05) continue;
            if (Spread(pts, timeBase, rate) is not { } spread) continue;

            // The first fit wins unless a later one is clearly better.
            if (spread >= bestSpread - 1e-4) continue;
            best = rate;
            bestSpread = spread;
        }

        // A steady rate nobody has a name for (a capture at 59.87) is still a steady rate. Only
        // asked when no usual one fits: a short file fits its own average as well as it fits 60.
        if (best is null)
        {
            var measured = new Rational(pts.Count - 1, 1) / span;
            if (Spread(pts, timeBase, measured) is not null) best = measured;
        }

        return best;
    }

    /// <summary>How far the frames stray from an even grid, in seconds, or null when it is too far for rounding.</summary>
    private static double? Spread(IReadOnlyList<long> pts, Rational timeBase, Rational rate)
    {
        double tick = timeBase.ToDouble();
        double period = 1 / rate.ToDouble();

        // Rounding to a millisecond spreads the error over 1 ms, twice rounded over 2. A quarter
        // of a frame is the most it may ever be, or a dropped frame could pass for rounding.
        double allowed = Math.Min(Math.Max(0.002, tick) + 1e-9, period / 4);

        // error(i) = pts(i) - i / rate, scaled to integers so that hours of video lose nothing:
        // multiplied by timeBase.Den * rate.Num it is a whole number.
        Int128 a = timeBase.Num * rate.Num;
        Int128 b = timeBase.Den * rate.Den;
        double scale = 1 / ((double)timeBase.Den * (double)rate.Num);

        Int128 low = 0, high = 0;
        var limit = (Int128)Math.Ceiling(allowed / scale);
        for (int i = 1; i < pts.Count; i++)
        {
            var error = (pts[i] - pts[0]) * a - i * b;
            if (error < low) low = error;
            if (error > high) high = error;
            if (high - low > limit) return null;
        }

        return (double)(high - low) * scale;
    }

    /// <summary>The usual rate nearest to a measured one, when it is within half a per cent; the measured one otherwise.</summary>
    public static Rational Snap(Rational measured)
    {
        var nearest = Standard.MinBy(r => Math.Abs(r.ToDouble() - measured.ToDouble()));
        return Math.Abs(nearest.ToDouble() / measured.ToDouble() - 1) < 0.005 ? nearest : measured;
    }

    /// <summary>
    /// The export rate for a set of sources: the highest of theirs, held to 60, so that no lane
    /// loses frames. 59.94 when that is the highest, because 60 would double a frame every 16 s.
    /// </summary>
    public static Rational ForExport(IEnumerable<Rational> sources)
    {
        var highest = Rational.Zero;
        foreach (var rate in sources) highest = Rational.Max(highest, rate);

        // Slow sources still get a 60 fps timer; only the two fractional families keep their own
        // clock, because a 59.94 lane on a 60 grid doubles a frame every 16 seconds.
        double value = highest.ToDouble();
        if (Math.Abs(value - 59.94) < 0.03 || Math.Abs(value - 29.97) < 0.015) return Fps5994;
        if (value is 50 or 25) return 50;
        return Fps60;
    }
}
