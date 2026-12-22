using System.Diagnostics;

namespace RetimeTool.Core.Playback;

/// <summary>
/// Evens out a clock that is read once a screen. Screens follow each other at even distances, but
/// the moments at which the program gets to look at its clock do not: read as it is, a 60 fps video
/// on a 60 Hz display shows one frame twice and passes over the next every few seconds. This one
/// moves by whole screens and is drawn gently to the clock, a few thousandths of a second away from
/// it at most times and never more than <see cref="Loose"/>.
/// </summary>
public sealed class SteadyTime
{
    private const double Loose = 0.025;

    private double _seen = double.NaN;
    private double _screen = 1 / 60.0;
    private double _at;

    /// <param name="clock">What the clock says, in seconds.</param>
    public double Read(double clock) => Read(clock, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);

    internal double Read(double clock, double now)
    {
        double step = now - _seen;
        _seen = now;
        if (double.IsNaN(step) || clock <= 0) return _at = clock;

        // How many screens went by, by the even time, which is off by one look's unevenness and not two.
        double screens = Math.Max(1, Math.Round((clock - _at) / _screen));
        if (step > 0.002) _screen += (Math.Clamp(step / screens, _screen * 0.8, _screen * 1.25) - _screen) * 0.05;

        double next = _at + screens * _screen;
        next += (clock - next) * 0.05;
        if (Math.Abs(clock - next) > Loose) next = clock;

        // A time already given is never taken back.
        return _at = Math.Max(_at, next);
    }
}
