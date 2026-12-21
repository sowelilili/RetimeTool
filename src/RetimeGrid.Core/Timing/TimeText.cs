using System.Globalization;

namespace RetimeGrid.Core.Timing;

/// <summary>
/// Times as text. Always truncated, never rounded up: a run that took 53.1999 seconds has not
/// taken 53.200, and a running timer must not show an instant that has not come yet.
/// </summary>
public static class TimeText
{
    /// <summary>"53.200", "1:23.456", "1:02:03.456".</summary>
    public static string Format(Rational seconds, int decimals = 3)
    {
        if (decimals is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(decimals));

        bool negative = seconds < Rational.Zero;
        if (negative) seconds = -seconds;

        long scale = 1;
        for (int i = 0; i < decimals; i++) scale *= 10;

        return FormatUnits((seconds * scale).Floor(), scale, decimals, negative);
    }

    /// <summary>
    /// The gap between two finished times as a viewer would work it out from the two times on the
    /// screen: the difference of the truncated values, so that "53.200" and "+0.900" always add up
    /// to the "54.100" beside them.
    /// </summary>
    public static string FormatGap(Rational time, Rational fastest)
    {
        long gap = Milliseconds(time) - Milliseconds(fastest);
        return (gap < 0 ? "-" : "+") + FormatUnits(Math.Abs(gap), 1000, 3, negative: false);
    }

    public static long Milliseconds(Rational seconds) => (seconds * 1000).Floor();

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
