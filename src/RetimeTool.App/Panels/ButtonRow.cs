namespace RetimeTool.App.Panels;

/// <summary>
/// What the row of buttons under a video shows. What is left out in a narrow panel is still on the
/// keyboard and the wheel, so the steps go first; the words of Set start and Set end go late, since
/// "Start" and "End" beside the go-to buttons are easily taken for those.
/// </summary>
public readonly record struct ButtonRow(bool Seconds, bool Tens, bool SetWords, bool Ends)
{
    /// <summary>From everything to the least, each narrower than the one before.</summary>
    public static readonly IReadOnlyList<ButtonRow> Choices =
    [
        new(true, true, true, true),
        new(false, true, true, true),
        new(false, false, true, true),
        new(false, false, false, true),
        new(false, false, false, false),
    ];

    /// <summary>The space between the groups of buttons.</summary>
    public float Gap => Tens ? 10 : 6;

    /// <summary>The fullest row that fits.</summary>
    /// <param name="need">The width a row takes, by the font that is there.</param>
    public static ButtonRow For(float width, Func<ButtonRow, float> need)
    {
        foreach (var row in Choices)
        {
            if (need(row) <= width) return row;
        }

        return Choices[^1];
    }

    /// <summary>For the summary of a headless run.</summary>
    public override string ToString() => string.Join('+', new[] { Seconds ? "seconds" : null, Tens ? "tens" : null, SetWords ? "set" : null, Ends ? "ends" : null, "rest" }.Where(w => w is not null));
}
