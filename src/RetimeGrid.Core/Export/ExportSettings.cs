using RetimeGrid.Core.Timing;

namespace RetimeGrid.Core.Export;

public enum GridArrangement { Auto, SideBySide, Stacked, Grid }

public enum OutputRate { Auto, Fps60, Fps5994, Fps50, Fps30 }

public enum QualityPreset { Small, Good, High, TargetSize }

public enum AudioChoice { None, Lane, Mix }

public enum Corner { TopLeft, TopCentre, TopRight, BottomLeft, BottomCentre, BottomRight }

public enum TextSize { Small, Medium, Large }

/// <summary>Everything the export dialog decides, saved with the project.</summary>
public sealed record ExportSettings
{
    public GridArrangement Arrangement { get; init; } = GridArrangement.Auto;

    /// <summary>The height of the output's 16:9 frame: 720, 1080, 1440 or 2160.</summary>
    public int Height { get; init; } = 1080;

    /// <summary>Shrinks the frame to 16:9 cells: two side by side become 1920x540 instead of having bars above and below.</summary>
    public bool TrimFrame { get; init; }

    public OutputRate Rate { get; init; } = OutputRate.Auto;

    /// <summary>An ffmpeg encoder name, or empty for the best one that works here.</summary>
    public string Encoder { get; init; } = string.Empty;

    public QualityPreset Quality { get; init; } = QualityPreset.Good;

    /// <summary>For <see cref="QualityPreset.TargetSize"/>. Discord takes 10 MB from a free account.</summary>
    public int TargetMegabytes { get; init; } = 10;

    public AudioChoice Audio { get; init; } = AudioChoice.Mix;

    /// <summary>For <see cref="AudioChoice.Lane"/>.</summary>
    public int AudioLane { get; init; }

    public bool Timer { get; init; } = true;

    public Corner TimerCorner { get; init; } = Corner.BottomLeft;

    public TextSize TimerSize { get; init; } = TextSize.Medium;

    /// <summary>2 or 3, for the running timer. A final time always has 3.</summary>
    public int TimerDecimals { get; init; } = 2;

    public bool Labels { get; init; } = true;

    public Corner LabelCorner { get; init; } = Corner.TopLeft;

    public bool Gaps { get; init; } = true;

    public bool HighlightWinner { get; init; } = true;

    /// <summary>How long the finished grid is held, in whole seconds.</summary>
    public int TailSeconds { get; init; } = 3;

    public Rational? FixedRate => Rate switch
    {
        OutputRate.Fps60 => FrameRates.Fps60,
        OutputRate.Fps5994 => FrameRates.Fps5994,
        OutputRate.Fps50 => 50,
        OutputRate.Fps30 => FrameRates.Fps30,
        _ => null,
    };
}
