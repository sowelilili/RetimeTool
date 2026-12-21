using System.Numerics;
using ImGuiNET;
using RetimeGrid.Core.Export;
using RetimeGrid.Core.Model;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.App.Panels;

/// <summary>What the export looks like, how it is encoded, and how far it is.</summary>
public static class ExportDialog
{
    private const float Label = 118;

    private static bool _open;

    /// <summary>The encoders that work here, found out once, on another thread.</summary>
    private static IReadOnlyList<string>? _encoders;
    private static bool _looking;

    public static bool IsOpen => _open;

    public static void Open(AppState state)
    {
        if (state.NotReady is { } reason && state.Export is null)
        {
            state.Toast(NoticeKind.Warning, reason);
            return;
        }

        state.CloseComparison();
        _open = true;
        if (_encoders is not null || _looking || Encoders.FindFfmpeg(state.Settings.FfmpegPath) is not { } ffmpeg) return;
        _looking = true;
        state.Work(() => Encoders.Available(ffmpeg), found =>
        {
            _encoders = found;
            _looking = false;
        });
    }

    public static void Draw(AppState state)
    {
        if (!_open) return;
        if (!Ui.BeginModal("Export comparison", 800))
        {
            // Closing the box does not stop an export; the bar at the top shows that it runs on.
            _open = false;
            state.ForgetExport();
            return;
        }

        if (state.Export is { } job) DrawJob(state, job);
        else if (state.Plan() is { } plan) DrawOptions(state, plan);
        else
        {
            Ui.Warning(state.NotReady ?? string.Empty);
            if (ImGui.Button("Close")) _open = false;
        }

        if (!_open) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    // ------------------------------------------------------------------ options

    private static void DrawOptions(AppState state, RenderPlan plan)
    {
        var s = state.Session.Project.Export;
        int lanes = plan.Lanes.Count;
        if (ImGui.BeginTable("##columns", 2, ImGuiTableFlags.None))
        {
            ImGui.TableSetupColumn("a", ImGuiTableColumnFlags.WidthFixed, 380);
            ImGui.TableSetupColumn("b", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextColumn();
            Ui.Heading("Picture");
            var arrangement = s.Arrangement;
            Ui.Row("Layout", Label);
            string auto = lanes switch { 1 => "one picture", 2 => "side by side", _ => "2 x 2" };
            if (Ui.Combo("layout", ref arrangement, lanes switch
                {
                    1 => [(GridArrangement.Auto, "Auto (one picture)")],
                    2 => [(GridArrangement.Auto, $"Auto ({auto})"), (GridArrangement.SideBySide, "Side by side"), (GridArrangement.Stacked, "Stacked"), (GridArrangement.Grid, "2 x 2")],
                    _ => [(GridArrangement.Auto, $"Auto ({auto})"), (GridArrangement.SideBySide, "In a row"), (GridArrangement.Stacked, "Stacked"), (GridArrangement.Grid, "2 x 2")],
                })) s = s with { Arrangement = arrangement };

            int height = s.Height;
            Ui.Row("Size", Label);
            if (Ui.Combo("size", ref height, [(720, "720p (1280 x 720)"), (1080, "1080p (1920 x 1080)"), (1440, "1440p (2560 x 1440)"), (2160, "4K (3840 x 2160)")])) s = s with { Height = height };

            bool trim = s.TrimFrame;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Label - ImGui.GetStyle().WindowPadding.X);
            if (ImGui.Checkbox("Trim the empty edges", ref trim)) s = s with { TrimFrame = trim };
            Ui.Tooltip("Makes every cell 16:9 and the video only as large as they are together: two side by side become 1920 x 540 instead of having black above and below.");

            var rate = s.Rate;
            Ui.Row("Frame rate", Label);
            var best = RenderPlan.Create(state.Session.Project with { Export = s with { Rate = OutputRate.Auto } }, state.Library.Open).Rate;
            if (Ui.Combo("rate", ref rate,
                [
                    (OutputRate.Auto, $"Auto ({TimeText.Rate(best)} fps, from the videos)"), (OutputRate.Fps60, "60 fps"), (OutputRate.Fps5994, "59.94 fps"), (OutputRate.Fps50, "50 fps"), (OutputRate.Fps30, "30 fps"),
                ])) s = s with { Rate = rate };

            ImGui.Spacing();
            Ui.Heading("File");
            s = DrawFile(state, s, plan);

            ImGui.Spacing();
            Ui.Heading("Sound");
            var audio = (s.Audio, s.AudioLane);
            Ui.Row("Hear", Label);
            var voices = new List<((AudioChoice, int), string)> { ((AudioChoice.Mix, s.AudioLane), "All of them, mixed"), ((AudioChoice.None, s.AudioLane), "Nothing") };
            voices.AddRange(plan.Lanes.Select(l => ((AudioChoice.Lane, l.LaneIndex), $"Only {l.Label}")));
            if (Ui.Combo("audio", ref audio, voices)) s = s with { Audio = audio.Audio, AudioLane = audio.AudioLane };
            Ui.Tooltip("The mix follows each lane's volume and mute");

            ImGui.TableNextColumn();
            Sketch(plan, new Vector2(ImGui.GetContentRegionAvail().X, 180));
            ImGui.Spacing();
            Ui.Heading("On the picture");
            s = DrawOverlay(s, lanes);
            ImGui.EndTable();
        }

        state.Session.SetExport(s);
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        Ui.Text(Ui.Grey, $"{plan.Layout.Width} x {plan.Layout.Height}, {TimeText.Rate(plan.Rate)} fps, {TimeText.Format(plan.Duration)} long, exactly {plan.TotalFrames} frames");

        bool ready = Encoders.FindFfmpeg(state.Settings.FfmpegPath) is not null;
        if (!ready) Ui.Error("ffmpeg was not found. Install it, or name it in Settings.");
        ImGui.BeginDisabled(!ready);
        if (Ui.MainButton("Export...", new Vector2(120, 0)))
        {
            state.Ask(FileDialog.SaveAsync("Export the comparison", FileDialog.Exports, state.Settings.LastExportFolder, state.SuggestedName + ".mp4", "mp4"), files => state.StartExport(files[0]));
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Preview it", new Vector2(120, 0)))
        {
            _open = false;
            state.OpenComparison();
        }

        ImGui.SameLine();
        if (ImGui.Button("Close", new Vector2(120, 0))) _open = false;
    }

    private static ExportSettings DrawFile(AppState state, ExportSettings s, RenderPlan plan)
    {
        var quality = s.Quality;
        Ui.Row("Quality", Label);
        if (Ui.Combo("quality", ref quality,
            [
                (QualityPreset.High, "High (large file)"), (QualityPreset.Good, "Good"), (QualityPreset.Small, "Small file"), (QualityPreset.TargetSize, "Discord size (up to a limit)"),
            ])) s = s with { Quality = quality };

        if (s.Quality == QualityPreset.TargetSize)
        {
            int size = s.TargetMegabytes;
            Ui.Row("At most", Label, 110);
            if (ImGui.InputInt("MB", ref size, 5, 25)) s = s with { TargetMegabytes = Math.Clamp(size, 1, 4000) };
            Ui.Tooltip("Discord takes 10 MB, or more with Nitro or in a boosted server. This is encoded in two passes on the processor and takes longer.");

            long rate = Exporter.VideoBitrate(s.TargetMegabytes * 1_000_000L, plan.Duration, 128_000);
            double perPixel = rate / plan.Rate.ToDouble() / plan.Layout.Width / plan.Layout.Height;
            if (rate < 80_000) Ui.Error("That is too small for a video this long.");
            else if (perPixel < 0.025) Ui.Warning($"{rate / 1e6:0.0} Mbit/s is little for this size: {(s.Height > 720 ? "720p or " : string.Empty)}30 fps will look better.");
            else Ui.Hint($"{rate / 1e6:0.0} Mbit/s");
        }
        else
        {
            string encoder = s.Encoder;
            var found = _encoders ?? [];
            Ui.Row("Encoder", Label);
            var choices = new List<(string, string)> { (string.Empty, found.Count == 0 ? "Auto (looking...)" : $"Auto: {Encoders.Describe(found[0])}") };
            choices.AddRange(found.Select(e => (e, Encoders.Describe(e))));
            if (encoder.Length > 0 && !found.Contains(encoder)) choices.Add((encoder, Encoders.Describe(encoder)));
            if (Ui.Combo("encoder", ref encoder, choices)) s = s with { Encoder = encoder };
            Ui.Tooltip("Only encoders that passed a short test here are listed. The processor's gives the smallest files.");
        }

        return s;
    }

    private static readonly (Corner, string)[] Corners =
    [
        (Corner.TopLeft, "Top left"), (Corner.TopCentre, "Top middle"), (Corner.TopRight, "Top right"),
        (Corner.BottomLeft, "Bottom left"), (Corner.BottomCentre, "Bottom middle"), (Corner.BottomRight, "Bottom right"),
    ];

    private static ExportSettings DrawOverlay(ExportSettings s, int lanes)
    {
        bool timer = s.Timer, labels = s.Labels, gaps = s.Gaps, winner = s.HighlightWinner;
        var timerCorner = s.TimerCorner;
        var labelCorner = s.LabelCorner;
        if (ImGui.Checkbox("Timers", ref timer)) s = s with { Timer = timer };
        ImGui.SameLine(Label);
        ImGui.BeginDisabled(!s.Timer);
        ImGui.SetNextItemWidth(140);
        if (Ui.Combo("timercorner", ref timerCorner, Corners)) s = s with { TimerCorner = timerCorner };
        ImGui.SameLine();
        int decimals = s.TimerDecimals;
        ImGui.SetNextItemWidth(-1);
        if (Ui.Combo("decimals", ref decimals, [(2, "0.00"), (3, "0.000")])) s = s with { TimerDecimals = decimals };
        Ui.Tooltip("For the running timers. Final times always have three decimals.");
        ImGui.EndDisabled();

        if (ImGui.Checkbox("Names", ref labels)) s = s with { Labels = labels };
        ImGui.SameLine(Label);
        ImGui.BeginDisabled(!s.Labels);
        ImGui.SetNextItemWidth(140);
        if (Ui.Combo("labelcorner", ref labelCorner, Corners)) s = s with { LabelCorner = labelCorner };
        ImGui.EndDisabled();

        var size = s.TimerSize;
        Ui.Row("Text size", Label, 140);
        if (Ui.Combo("textsize", ref size, [(TextSize.Small, "Small"), (TextSize.Medium, "Medium"), (TextSize.Large, "Large")])) s = s with { TimerSize = size };

        ImGui.BeginDisabled(lanes < 2);
        if (ImGui.Checkbox("Gap to the fastest, when finished", ref gaps)) s = s with { Gaps = gaps };
        if (ImGui.Checkbox("Fastest time in green", ref winner)) s = s with { HighlightWinner = winner };
        ImGui.EndDisabled();

        int tail = s.TailSeconds;
        Ui.Row("Hold the end", Label, 140);
        if (ImGui.SliderInt("##tail", ref tail, 0, 15, "%d s", ImGuiSliderFlags.AlwaysClamp)) s = s with { TailSeconds = tail };
        Ui.Tooltip("How long the finished grid stays after the slowest video ends, so that its time can be read");
        return s;
    }

    /// <summary>The cells and where their words go, to scale.</summary>
    private static void Sketch(RenderPlan plan, Vector2 room)
    {
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        float scale = Math.Min(room.X / plan.Layout.Width, room.Y / plan.Layout.Height);
        var size = new Vector2(plan.Layout.Width, plan.Layout.Height) * scale;
        var at = origin + new Vector2((room.X - size.X) / 2, 0);
        draw.AddRectFilled(at, at + size, Ui.Pack(0x000000));
        for (int i = 0; i < plan.Lanes.Count; i++)
        {
            var lane = plan.Lanes[i];
            var corner = at + new Vector2(lane.Cell.X, lane.Cell.Y) * scale;
            var cell = new Vector2(lane.Cell.Width, lane.Cell.Height) * scale;
            var source = lane.Schedule.Timing.Segments[0].Source;
            var place = PicturePlacement.For(source.DisplayWidth, source.Height, cell.X, cell.Y, lane.Picture);
            var picture = corner + new Vector2((float)place.X, (float)place.Y);
            draw.AddRectFilled(picture, picture + new Vector2((float)place.Width, (float)place.Height), Ui.Pack(lane.Colour, 0.45f));
            draw.AddRect(corner, corner + cell, Ui.Pack(0x5A5F6C));

            string time = plan.FinalText(i);
            var width = ImGui.CalcTextSize(time);
            draw.AddText(corner + (cell - width) / 2, Ui.Pack(plan.Settings.HighlightWinner && plan.Lanes.Count > 1 && plan.IsFastest(i) ? 0x7EE08C : 0xFFFFFF), time);
            if (plan.Settings.Labels) Plate(plan.Settings.LabelCorner, lane.Colour, 0.42f, 0);
            if (plan.Settings.Timer) Plate(plan.Settings.TimerCorner, 0xFFFFFF, 0.3f, plan.Settings.Labels && plan.Settings.TimerCorner == plan.Settings.LabelCorner ? 1 : 0);

            void Plate(Corner where, int colour, float share, int row)
            {
                float w = Math.Min(cell.X * share, 60), h = 7, gap = 4;
                float x = where switch
                {
                    Corner.TopLeft or Corner.BottomLeft => gap,
                    Corner.TopRight or Corner.BottomRight => cell.X - w - gap,
                    _ => (cell.X - w) / 2,
                };
                bool top = where is Corner.TopLeft or Corner.TopCentre or Corner.TopRight;
                float y = top ? gap + row * (h + 3) : cell.Y - h - gap - row * (h + 3);
                draw.AddRectFilled(corner + new Vector2(x, y), corner + new Vector2(x + w, y + h), Ui.Pack(colour, 0.95f), 2);
            }
        }

        ImGui.Dummy(new Vector2(room.X, size.Y));
    }

    // ------------------------------------------------------------------ running

    private static void DrawJob(AppState state, ExportJob job)
    {
        ImGui.TextUnformatted(Ui.Elide(job.Path, ImGui.GetContentRegionAvail().X));
        ImGui.Spacing();
        if (job.IsRunning)
        {
            var progress = job.Progress;
            ImGui.ProgressBar((float)progress.Fraction, new Vector2(-1, 26), $"{progress.Fraction:0%}");
            string left = progress.Remaining is { } time ? $", {TimeText.Format((long)Math.Ceiling(time.TotalSeconds), 0)} left" : string.Empty;
            Ui.Text(Ui.Grey, progress.Frame > 0 ? $"{progress.Stage}: frame {progress.Frame} of {progress.TotalFrames}{left}" : $"{progress.Stage}{left}");
            ImGui.Spacing();
            if (ImGui.Button("Cancel", new Vector2(120, 0))) job.Cancel.Cancel();
            return;
        }

        if (job.Result is { } result)
        {
            double seconds = Math.Max(0.1, result.Elapsed.TotalSeconds);
            double length = (result.Frames / result.Rate).ToDouble();
            Ui.Text(Ui.Green, $"Done: {result.Frames} frames, checked, {result.Bytes / 1e6:0.0} MB");
            Ui.Hint($"{TimeText.Format((long)seconds, 0)} with {Encoders.Describe(result.Encoder)}, {length / seconds:0.0} times real time");
            if (result.Substituted > 0) Ui.Warning($"{result.Substituted} damaged frames in the sources were replaced by their neighbours.");
            ImGui.Spacing();
            if (Ui.MainButton("Open file", new Vector2(120, 0)) && Shell.OpenVideo(result.Path) is { } a) state.Toast(NoticeKind.Error, a);
            ImGui.SameLine();
            if (ImGui.Button("Show in folder", new Vector2(120, 0)) && Shell.ShowInFolder(result.Path) is { } b) state.Toast(NoticeKind.Error, b);
        }
        else
        {
            Ui.Error($"The export failed: {job.Error}");
        }

        if (job.Result is not null) ImGui.SameLine();
        if (ImGui.Button("Back to the options", new Vector2(150, 0))) state.ForgetExport();
        ImGui.SameLine();
        if (ImGui.Button("Close", new Vector2(120, 0)))
        {
            state.ForgetExport();
            _open = false;
        }
    }
}
