using System.Globalization;

namespace RetimeTool.Core.Timing;

/// <summary>
/// An exact fraction. Every time in the app is one of these from the moment a timestamp is read out
/// of a file to the moment its digits are drawn: a time that has been through a double is a time
/// that can print as 9.499 when it is 9.500. Always reduced, and the denominator is always positive.
/// Arithmetic is checked, so a value too large for it throws instead of wrapping.
/// </summary>
public readonly struct Rational : IEquatable<Rational>, IComparable<Rational>
{
    private readonly Int128 _den;

    public Rational(Int128 numerator, Int128 denominator)
    {
        if (denominator == 0) throw new DivideByZeroException("A rational number needs a denominator");
        if (denominator < 0)
        {
            numerator = checked(-numerator);
            denominator = checked(-denominator);
        }

        var divisor = Gcd(numerator < 0 ? -numerator : numerator, denominator);
        Num = numerator / divisor;
        _den = denominator / divisor;
    }

    public Int128 Num { get; }

    /// <summary>The default value has a zero in the field; it reads as 0/1.</summary>
    public Int128 Den => _den == 0 ? 1 : _den;

    public static Rational Zero => new(0, 1);

    public bool IsZero => Num == 0;

    public bool IsPositive => Num > 0;

    /// <summary>For drawing and for the ear only. Nothing that is shown as a time or counts a frame goes through here.</summary>
    public double ToDouble() => (double)Num / (double)Den;

    /// <summary>The largest whole number not above this one, for negative values too.</summary>
    public long Floor()
    {
        var quotient = Num / Den;
        if (Num < 0 && quotient * Den != Num) quotient--;
        return checked((long)quotient);
    }

    /// <summary>The smallest whole number not below this one.</summary>
    public long Ceiling() => checked(-(-this).Floor());

    /// <summary>The nearest whole number, halves upwards.</summary>
    public long Round() => (this + new Rational(1, 2)).Floor();

    public Rational Inverse() => new(Den, Num);

    public static Rational Min(Rational a, Rational b) => a <= b ? a : b;

    public static Rational Max(Rational a, Rational b) => a >= b ? a : b;

    public static Rational operator +(Rational a, Rational b) =>
        a.Den == b.Den ? new(checked(a.Num + b.Num), a.Den) : new(checked(a.Num * b.Den + b.Num * a.Den), checked(a.Den * b.Den));

    public static Rational operator -(Rational a) => new(checked(-a.Num), a.Den);

    public static Rational operator -(Rational a, Rational b) => a + -b;

    public static Rational operator *(Rational a, Rational b) => new(checked(a.Num * b.Num), checked(a.Den * b.Den));

    public static Rational operator /(Rational a, Rational b) => new(checked(a.Num * b.Den), checked(a.Den * b.Num));

    public static implicit operator Rational(long value) => new(value, 1);

    public static bool operator <(Rational a, Rational b) => a.CompareTo(b) < 0;

    public static bool operator >(Rational a, Rational b) => a.CompareTo(b) > 0;

    public static bool operator <=(Rational a, Rational b) => a.CompareTo(b) <= 0;

    public static bool operator >=(Rational a, Rational b) => a.CompareTo(b) >= 0;

    public static bool operator ==(Rational a, Rational b) => a.Equals(b);

    public static bool operator !=(Rational a, Rational b) => !a.Equals(b);

    public int CompareTo(Rational other) => checked(Num * other.Den).CompareTo(checked(other.Num * Den));

    public bool Equals(Rational other) => Num == other.Num && Den == other.Den;

    public override bool Equals(object? obj) => obj is Rational other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Num, Den);

    /// <summary>"60000/1001", or "60" for a whole number: the form ffmpeg takes a rate in.</summary>
    public override string ToString() => Den == 1
        ? Num.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Num}/{Den}");

    /// <summary>Reads what <see cref="ToString"/> writes.</summary>
    public static bool TryParse(string? text, out Rational value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string[] halves = text.Trim().Split('/');
        if (halves.Length > 2) return false;
        if (!long.TryParse(halves[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long numerator)) return false;

        long denominator = 1;
        if (halves.Length == 2
            && !long.TryParse(halves[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out denominator)) return false;
        if (denominator == 0) return false;

        value = new Rational(numerator, denominator);
        return true;
    }

    private static Int128 Gcd(Int128 a, Int128 b)
    {
        // Nearly every value here fits 64 bits, where the division is a hardware one.
        if (a <= ulong.MaxValue && b <= ulong.MaxValue)
        {
            ulong x = (ulong)a, y = (ulong)b;
            while (y != 0) (x, y) = (y, x % y);
            return x == 0 ? 1 : x;
        }

        while (b != 0) (a, b) = (b, a % b);
        return a == 0 ? 1 : a;
    }
}
