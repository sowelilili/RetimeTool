using System.Globalization;

namespace RetimeTool.Core.Timing;

/// <summary>
/// Times as text. Always truncated, never rounded up: a run that took 53.1999 seconds has not
/// taken 53.200, and a running timer must not show an instant that has not come yet.
/// </summary>
public static class TimeText
{
    /// <summary>How many decimals times have until somebody chooses otherwise, as in LiveSplit.</summary>
    public const int UsualDecimals = 2;

    /// <summary>The choices for the times on the screen; a copied retime always has <see cref="FullDecimals"/>.</summary>
    public const int FewestDecimals = 1, FullDecimals = 3;

    /// <summary>"53.200", "1:23.456", "1:02:03.456".</summary>
    public static string Format(Rational seconds, int decimals = FullDecimals)
    {
        long scale = Scale(decimals);

        bool negative = seconds < Rational.Zero;
        if (negative) seconds = -seconds;

        return FormatUnits((seconds * scale).Floor(), scale, decimals, negative);
    }

    /// <summary>
    /// The gap between two finished times as a viewer would work it out from the two times on the
    /// screen: the difference of the values as they are cut off there, so that "53.20" and "+0.90"
    /// always add up to the "54.10" beside them.
    /// </summary>
    public static string FormatGap(Rational time, Rational fastest, int decimals = FullDecimals)
    {
        long gap = Units(time, decimals) - Units(fastest, decimals);
        return (gap < 0 ? "-" : "+") + FormatUnits(Math.Abs(gap), Scale(decimals), decimals, negative: false);
    }

    /// <summary>A time as a whole number of its last shown digit: 53.1999 s is 5319 with two decimals.</summary>
    public static long Units(Rational seconds, int decimals) => (seconds * Scale(decimals)).Floor();

    private static long Scale(int decimals)
    {
        if (decimals is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(decimals));
        long scale = 1;
        for (int i = 0; i < decimals; i++) scale *= 10;
        return scale;
    }

    /// <summary>A rate the way people say it: "60", "59.94", "23.976".</summary>
    public static string Rate(Rational fps)
    {
        if (fps.Den == 1) return fps.Num.ToString(CultureInfo.InvariantCulture);
        return fps.ToDouble().ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads "90", "90.5", "1:30", "1:02:03.5" and the "1h2m3s" of a video link, as an exact value.
    /// </summary>
    public static bool TryParse(string? text, out Rational seconds)
    {
        seconds = Rational.Zero;
        text = text?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(text)) return false;

        return text.IndexOfAny(['h', 'm', 's']) >= 0 ? TryParseUnits(text, out seconds) : TryParseClock(text, out seconds);
    }

    private static bool TryParseClock(string text, out Rational seconds)
    {
        seconds = Rational.Zero;
        string[] fields = text.Split(':');
        if (fields.Length > 3) return false;

        for (int i = 0; i < fields.Length; i++)
        {
            // Only the last field, the seconds, may have a fraction.
            if (!TryParseDecimal(fields[i], i == fields.Length - 1, out var value)) return false;
            seconds = seconds * 60 + value;
        }

        return true;
    }

    private static bool TryParseUnits(string text, out Rational seconds)
    {
        seconds = Rational.Zero;
        int start = 0;
        long lastUnit = long.MaxValue;
        for (int i = 0; i < text.Length; i++)
        {
            long unit = text[i] switch { 'h' => 3600, 'm' => 60, 's' => 1, _ => 0 };
            if (unit == 0) continue;
            if (unit >= lastUnit || !TryParseDecimal(text[start..i], unit == 1, out var value)) return false;
            seconds += value * unit;
            lastUnit = unit;
            start = i + 1;
        }

        return start == text.Length;
    }

    private static bool TryParseDecimal(string text, bool fraction, out Rational value)
    {
        value = Rational.Zero;
        int dot = text.IndexOf('.');
        string whole = dot < 0 ? text : text[..dot];
        string rest = dot < 0 ? string.Empty : text[(dot + 1)..];
        if (whole.Length is 0 or > 9 || rest.Length > 9 || (dot >= 0 && (!fraction || rest.Length == 0))) return false;
        if (!whole.All(char.IsAsciiDigit) || !rest.All(char.IsAsciiDigit)) return false;

        long scale = 1;
        for (int i = 0; i < rest.Length; i++) scale *= 10;
        value = new Rational(long.Parse(whole + rest, CultureInfo.InvariantCulture), scale);
        return true;
    }

    private static string FormatUnits(long units, long scale, int decimals, bool negative)
    {
        long whole = units / scale;
        long hours = whole / 3600;
        long minutes = whole / 60 % 60;
        long seconds = whole % 60;

        string text = hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}")
            : minutes > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00}")
                : seconds.ToString(CultureInfo.InvariantCulture);

        if (decimals > 0) text += "." + (units % scale).ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0');
        return negative ? "-" + text : text;
    }
}
