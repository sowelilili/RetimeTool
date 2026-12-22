using System.Numerics;
using ImGuiNET;
using RetimeTool.Core.Export;
using RetimeTool.Core.Model;
using RetimeTool.Core.Timing;

namespace RetimeTool.App.Panels;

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
            Ui.Heading("Video");
            var arrangement = s.Arrangement;
            Ui.Row("Layout", Label);
            string auto = lanes switch { 1 => "one video", 2 => "side by side", _ => "2 x 2" };
            if (Ui.Combo("layout", ref arrangement, lanes switch
                {
                    1 => [(GridArrangement.Auto, "Auto (one video)")],
                    2 => [(GridArrangement.Auto, $"Auto ({auto})"), (GridArrangement.SideBySide, "Side by side"), (GridArrangement.Stacked, "Stacked"), (GridArrangement.Grid, "2 x 2")],
                    _ => [(GridArrangement.Auto, $"Auto ({auto})"), (GridArrangement.SideBySide, "Side by side"), (GridArrangement.Stacked, "Stacked"), (GridArrangement.Grid, "2 x 2")],
                })) s = s with { Arrangement = arrangement };

            int height = s.Height;
            Ui.Row("Size", Label);
            if (Ui.Combo("size", ref height, [(720, "720p (1280 x 720)"), (1080, "1080p (1920 x 1080)"), (1440, "1440p (2560 x 1440)"), (2160, "4K (3840 x 2160)")])) s = s with { Height = height };

            // One video and 2 x 2 fill a 16:9 frame as they are.
            bool bars = lanes > 1 && (s.Arrangement is GridArrangement.SideBySide or GridArrangement.Stacked || (s.Arrangement == GridArrangement.Auto && lanes == 2));
            bool trim = s.TrimFrame;
            if (bars)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Label - ImGui.GetStyle().WindowPadding.X);
                if (ImGui.Checkbox("Trim black bars", ref trim)) s = s with { TrimFrame = trim };
                Ui.Tooltip("Makes the video only as big as the panels need. At 1080p, two side by side become 1920 x 540 instead of having black above and below.");
            }

            var rate = s.Rate;
            Ui.Row("Frame rate", Label);
            var best = RenderPlan.Create(state.Session.Project with { Export = s with { Rate = OutputRate.Auto } }, state.Library.Open).Rate;
            if (Ui.Combo("rate", ref rate,
                [
                    (OutputRate.Auto, $"Auto ({TimeText.Rate(best)} fps)"), (OutputRate.Fps60, "60 fps"), (OutputRate.Fps5994, "59.94 fps"), (OutputRate.Fps50, "50 fps"), (OutputRate.Fps30, "30 fps"),
                ])) s = s with { Rate = rate };

            ImGui.Spacing();
            Ui.Heading("File");
            s = DrawFile(state, s, plan);

            ImGui.Spacing();
            Ui.Heading("Audio");
            var audio = (s.Audio, s.AudioLane);
            Ui.Row("Play", Label);
            var voices = new List<((AudioChoice, int), string)> { ((AudioChoice.Mix, s.AudioLane), "All videos, mixed"), ((AudioChoice.None, s.AudioLane), "No audio") };
            voices.AddRange(plan.Lanes.Select(l => ((AudioChoice.Lane, l.LaneIndex), $"Only {l.Label}")));
            if (Ui.Combo("audio", ref audio, voices)) s = s with { Audio = audio.Audio, AudioLane = audio.AudioLane };
            Ui.Tooltip("The mix uses each panel's volume and mute. A single video is heard even if its panel is muted.");

            ImGui.TableNextColumn();
            Sketch(plan, new Vector2(ImGui.GetContentRegionAvail().X, 180));
            ImGui.Spacing();
            Ui.Heading("Timers and names");
            s = DrawOverlay(state, s, lanes);
            ImGui.EndTable();
        }

        state.Session.SetExport(s);
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        Ui.Text(Ui.Grey, $"{plan.Layout.Width} x {plan.Layout.Height}, {TimeText.Rate(plan.Rate)} fps, {TimeText.Format(plan.Duration, plan.Decimals)} long, {plan.TotalFrames} frames");

        bool ready = Encoders.FindFfmpeg(state.Settings.FfmpegPath) is not null;
        if (!ready) Ui.Error("ffmpeg.exe not found. It should be in the same folder as Retime Tool, or you can set its path in Settings.");
        if (Ui.MainButton("Export as...", new Vector2(120, 0), ready))
        {
            state.Ask(FileDialog.SaveAsync("Export comparison", FileDialog.Exports, state.Settings.LastExportFolder, state.SuggestedName + ".mp4", "mp4"), files => state.StartExport(files[0]));
        }

        ImGui.SameLine();
        if (ImGui.Button("Preview", new Vector2(120, 0)))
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
                (QualityPreset.High, "High (large file)"), (QualityPreset.Good, "Good"), (QualityPreset.Small, "Small"), (QualityPreset.TargetSize, "Size limit (for Discord)"),
            ])) s = s with { Quality = quality };

        if (s.Quality == QualityPreset.TargetSize)
        {
            int size = s.TargetMegabytes;
            Ui.Row("Max size", Label, 110);
            if (ImGui.InputInt("MB", ref size, 5, 25)) s = s with { TargetMegabytes = Math.Clamp(size, 1, 4000) };
            Ui.Tooltip("Discord allows 10 MB, or more with Nitro or in a boosted server. Slower, because the CPU encodes the video twice.");

            long rate = Exporter.VideoBitrate(s.TargetMegabytes * 1_000_000L, plan.Duration, 128_000);
            double perPixel = rate / plan.Rate.ToDouble() / plan.Layout.Width / plan.Layout.Height;
            if (rate < 80_000) Ui.Error("Too small for a video this long.");
            else if (perPixel < 0.025) Ui.Warning($"{rate / 1e6:0.0} Mbit/s is low for this size. {Better(s.Height, plan.Rate)}");
            else Ui.Hint($"{rate / 1e6:0.0} Mbit/s");
        }
        else
        {
            string encoder = s.Encoder;
            var found = _encoders ?? [];
            Ui.Row("Encoder", Label);
            var choices = new List<(string, string)> { (string.Empty, found.Count == 0 ? _looking ? "Auto (checking...)" : "Auto" : $"Auto: {Encoders.Describe(found[0])}") };
            choices.AddRange(found.Select(e => (e, Encoders.Describe(e))));
            if (encoder.Length > 0 && !found.Contains(encoder)) choices.Add((encoder, Encoders.Describe(encoder)));
            if (Ui.Combo("encoder", ref encoder, choices)) s = s with { Encoder = encoder };
            Ui.Tooltip("Only encoders that work on this PC are listed. CPU makes the smallest files.");
        }

        return s;
    }

    /// <summary>What would help a low bitrate, of what is not chosen already.</summary>
    private static string Better(int height, Rational rate)
    {
        string choices = string.Join(" or ", new[] { height > 720 ? "720p" : null, rate > 30 ? "30 fps" : null }.Where(c => c is not null));
        return choices.Length > 0 ? $"{choices} will look better." : "The video will look blocky. Raise the size limit.";
    }

    private static readonly (Corner, string)[] Corners =
    [
        (Corner.TopLeft, "Top left"), (Corner.TopCentre, "Top middle"), (Corner.TopRight, "Top right"),
        (Corner.BottomLeft, "Bottom left"), (Corner.BottomCentre, "Bottom middle"), (Corner.BottomRight, "Bottom right"),
    ];

    private static ExportSettings DrawOverlay(AppState state, ExportSettings s, int lanes)
    {
        bool timer = s.Timer, labels = s.Labels, gaps = s.Gaps, winner = s.HighlightWinner;
        var timerCorner = s.TimerCorner;
        var labelCorner = s.LabelCorner;
        if (ImGui.Checkbox("Timers", ref timer)) s = s with { Timer = timer };
        ImGui.SameLine(Label);
        ImGui.BeginDisabled(!s.Timer);
        ImGui.SetNextItemWidth(140);
        if (Ui.Combo("timercorner", ref timerCorner, Corners)) s = s with { TimerCorner = timerCorner };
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

        int decimals = state.Settings.Decimals;
        Ui.Row("Decimals", Label, 140);
        if (Ui.Combo("decimals", ref decimals, SettingsDialog.Decimals)) state.SetDecimals(decimals);
        Ui.Tooltip("For timers, final times and gaps. The same setting as in Settings, so the panels follow it too.");

        ImGui.BeginDisabled(lanes < 2);
        if (ImGui.Checkbox("Gap to the fastest on final times", ref gaps)) s = s with { Gaps = gaps };
        if (ImGui.Checkbox("Fastest time in green", ref winner)) s = s with { HighlightWinner = winner };
        ImGui.EndDisabled();

        int tail = s.TailSeconds;
        Ui.Row("End screen", Label, 140);
        if (ImGui.SliderInt("##tail", ref tail, 0, 15, "%d s", ImGuiSliderFlags.AlwaysClamp)) s = s with { TailSeconds = tail };
        Ui.Tooltip("How long the final times stay up after the last video finishes");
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
            var place = PicturePlacement.For(source.DisplayWidth, source.Height, cell.X, cell.Y, lane.Crop);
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
            string left = progress.Remaining is { } time ? $", {Labels.Span((long)Math.Ceiling(time.TotalSeconds))} left" : string.Empty;
            Ui.Text(Ui.Grey, progress.Frame > 0 ? $"{progress.Stage}: frame {progress.Frame} of {progress.TotalFrames}{left}" : $"{progress.Stage}{left}");
            Ui.Hint("You can close this window. The export keeps running.");
            ImGui.Spacing();
            if (ImGui.Button("Cancel export", new Vector2(120, 0))) job.Cancel.Cancel();
            return;
        }

        if (job.Result is { } result)
        {
            double seconds = Math.Max(0.1, result.Elapsed.TotalSeconds);
            double length = (result.Frames / result.Rate).ToDouble();
            Ui.Text(Ui.Green, $"Done: {result.Bytes / 1e6:0.0} MB, all {result.Frames} frames checked");
            Ui.Hint($"Took {Labels.Span((long)seconds)} with {Encoders.Describe(result.Encoder)} ({length / seconds:0.0} times real time)");
            if (result.Substituted > 0) Ui.Warning($"{result.Substituted} damaged frames in the source videos were replaced with the frame next to them.");
            ImGui.Spacing();
            if (Ui.MainButton("Open file", new Vector2(120, 0)) && Shell.OpenVideo(result.Path) is { } a) state.Toast(NoticeKind.Error, a);
            ImGui.SameLine();
            if (ImGui.Button("Show in folder", new Vector2(120, 0)) && Shell.ShowInFolder(result.Path) is { } b) state.Toast(NoticeKind.Error, b);
        }
        else
        {
            Ui.Error($"Export failed: {job.Error}");
        }

        if (job.Result is not null) ImGui.SameLine();
        if (ImGui.Button("Back to options", new Vector2(150, 0))) state.ForgetExport();
        ImGui.SameLine();
        if (ImGui.Button("Close", new Vector2(120, 0)))
        {
            state.ForgetExport();
            _open = false;
        }
    }
}
