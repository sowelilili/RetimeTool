namespace RetimeTool.Core.Media;

/// <summary>The frames around the playhead of one file, whole and as they were decoded: what a lane shows.</summary>
public sealed class FrameServer : PictureServer<VideoFrame>
{
    /// <summary>What a lane that is being worked on may keep; a 1080p frame is about 3 MB.</summary>
    public const long FullBudget = 240L << 20;

    /// <summary>Enough for a step either way in a lane that is only being looked at.</summary>
    public const long SmallBudget = 110L << 20;

    private readonly long _size;
    private long _budget;

    /// <param name="budget">How many bytes of pictures to keep.</param>
    /// <param name="start">Where the playhead is to begin with.</param>
    public FrameServer(SourceInfo source, DecodeMode mode, long budget = FullBudget, int start = 0, DecoderPool? pool = null, Action? changed = null)
        : base(new WholeFile(source), mode, new AsItIs(), new ServerSizes(36, 8, 8), RoomFor(source, budget), start, pool, changed, $"decode {source.Name}")
    {
        _size = Size(source);
        _budget = budget;
    }

    public long Budget
    {
        get => _budget;
        set
        {
            if (_budget == value) return;
            _budget = value;
            Room = RoomFor(_size, value);
        }
    }

    private static long Size(SourceInfo source) => Math.Max(1, source.Width * source.Height * 3L / 2);

    private static int RoomFor(SourceInfo source, long budget) => RoomFor(Size(source), budget);

    private static int RoomFor(long size, long budget) => (int)Math.Clamp(budget / size, 16, 400);

    private sealed class WholeFile(SourceInfo source) : IReel
    {
        private readonly Stretch _all = new(source, 0, 0, source.FrameCount);

        public int Count => _all.Until;

        public Stretch At(int place) => _all;

        public bool IsShown(int place) => true;
    }

    private sealed class AsItIs : IPictureMaker<VideoFrame>
    {
        public VideoFrame Make(VideoFrame frame) => frame;

        public void Dispose()
        {
        }
    }
}
