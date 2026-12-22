using System.Numerics;
using ImGuiNET;
using RetimeTool.Core.Export;
using RetimeTool.Core.Model;
using RetimeTool.Core.Playback;
using RetimeTool.Core.Timing;

namespace RetimeTool.App.Panels;

/// <summary>One video's panel: its name, picture, timeline, times and buttons.</summary>
public static class LanePanel
{
    private const float TimelineHeight = 46;

    /// <summary>What a gesture on the picture began with.</summary>
    private static int _dragPlace;
    private static float _dragX;
    private static bool _dragging;

    /// <summary>Wheel turns smaller than a notch, kept until they make one.</summary>
    private static float _wheel;

    public static void Draw(AppState state, LaneView view, Vector2 size)
    {
        ImGui.PushID(view.Index);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(7, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(5, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 5);
        bool focused = state.Focus == view.Index;
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, focused ? 2.5f : 1);
        ImGui.PushStyleColor(ImGuiCol.Border, focused ? Ui.Accent : new Vector4(0.80f, 0.80f, 0.84f, 1));
        bool open = ImGui.BeginChild("##lane", size, ImGuiChildFlags.Borders, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();

        if (open)
        {
            if (ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
                && (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))) state.Focus = view.Index;

            if (view.Lane.IsEmpty) DrawWaiting(state, view);
            else
            {
                DrawHeader(state, view);
                if (view.Timeline is null) DrawNotOpen(state, view);
                else DrawLoaded(state, view);
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(3);
        ImGui.PopID();
    }

    // ------------------------------------------------------------------ nothing to show yet

    /// <summary>The whole window while there is no video: where one goes in, and what to do with it.</summary>
    public static void DrawWelcome(AppState state, LaneView view, Vector2 size)
    {
        const float button = 150, high = 32, between = 8;
        string[] steps =
        [
            "1. Find the first frame of the run and press Set start. Find the frame where timing stops and press Set end.",
            "2. To remove a load, Shift+drag over it on the timeline and press X.",
            "3. Copy the retime for a mod, or export the comparison as a video.",
        ];

        ImGui.PushID("welcome");
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.93f, 0.94f, 0.97f, 1));
        if (ImGui.BeginChild("##empty", size, ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar))
        {
            var origin = ImGui.GetWindowPos();
            Dashes(ImGui.GetWindowDrawList(), origin + new Vector2(8, 8), origin + size - new Vector2(8, 8));

            float line = ImGui.GetTextLineHeightWithSpacing();
            float block = ImGuiController.TimeSize + 6 + line + 16 + high + 28 + steps.Length * line;
            float y = Math.Max(20, (size.Y - block) / 2);
            ImGui.SetCursorPosY(y);
            ImGui.PushFont(ImGuiController.BigFont);
            Ui.Centred(Ui.Neutral, "Drop videos here");
            ImGui.PopFont();
            ImGui.SetCursorPosY(y += ImGuiController.TimeSize + 6);
            Ui.Centred(Ui.Grey, "Up to four. YouTube and Twitch links work too.");

            ImGui.SetCursorPos(new Vector2((size.X - 2 * button - between) / 2, y += line + 16));
            if (Ui.MainButton("Open videos...", new Vector2(button, high))) state.OpenDialog(view.Index);
            ImGui.SameLine(0, between);
            if (ImGui.Button("Import link...", new Vector2(button, high))) ImportDialog.Open(view.Index, append: false);

            y += high + 28;
            float left = Math.Max(20, (size.X - steps.Max(s => ImGui.CalcTextSize(s).X)) / 2);
            foreach (string step in steps)
            {
                ImGui.SetCursorPos(new Vector2(left, y));
                Ui.Text(Ui.Neutral, step);
                y += line;
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopID();
    }

    /// <summary>The drop target for one more video.</summary>
    public static void DrawEmpty(AppState state, LaneView view, Vector2 size, bool narrow)
    {
        ImGui.PushID("empty");
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.93f, 0.94f, 0.97f, 1));
        if (ImGui.BeginChild("##empty", size, ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar))
        {
            var origin = ImGui.GetWindowPos();
            Dashes(ImGui.GetWindowDrawList(), origin + new Vector2(8, 8), origin + size - new Vector2(8, 8));

            string[] words = narrow ? ["Drop", "another", "video"] : ["Drop a video here", "or"];
            float line = ImGui.GetTextLineHeightWithSpacing();
            float block = words.Length * line + 2 * (ImGui.GetFrameHeight() + 6);
            ImGui.SetCursorPosY(Math.Max(10, (size.Y - block) / 2));
            foreach (string word in words) Ui.Centred(Ui.Grey, word);

            float width = narrow ? size.X - 34 : 130;
            void Centre(float w) => ImGui.SetCursorPosX((size.X - w) / 2);
            if (narrow)
            {
                Centre(width);
                if (ImGui.Button("Open...", new Vector2(width, 0))) state.OpenDialog(view.Index);
                Centre(width);
                if (ImGui.Button("Link...", new Vector2(width, 0))) ImportDialog.Open(view.Index, append: false);
            }
            else
            {
                Centre(2 * width + 8);
                if (ImGui.Button("Open videos...", new Vector2(width, 0))) state.OpenDialog(view.Index);
                ImGui.SameLine(0, 8);
                if (ImGui.Button("Import link...", new Vector2(width, 0))) ImportDialog.Open(view.Index, append: false);
                ImGui.Spacing();
                Ui.Centred(Ui.Grey, "YouTube videos and Shorts, Twitch VODs and clips");
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopID();
    }

    private static void Dashes(ImDrawListPtr draw, Vector2 a, Vector2 b)
    {
        uint colour = Ui.Pack(0xA9B4CC);
        for (float x = a.X; x < b.X; x += 14)
        {
            draw.AddLine(new Vector2(x, a.Y), new Vector2(Math.Min(x + 8, b.X), a.Y), colour, 2);
            draw.AddLine(new Vector2(x, b.Y), new Vector2(Math.Min(x + 8, b.X), b.Y), colour, 2);
        }

        for (float y = a.Y; y < b.Y; y += 14)
        {
            draw.AddLine(new Vector2(a.X, y), new Vector2(a.X, Math.Min(y + 8, b.Y)), colour, 2);
            draw.AddLine(new Vector2(b.X, y), new Vector2(b.X, Math.Min(y + 8, b.Y)), colour, 2);
        }
    }

    private static void DrawWaiting(AppState state, LaneView view)
    {
        ImGui.SetCursorPosY(ImGui.GetWindowHeight() / 2 - 40);
        DrawProgress(state, view);
    }

    /// <summary>A download or a file being opened, with its bar. False when there is neither.</summary>
    private static bool DrawProgress(AppState state, LaneView view)
    {
        float width = Math.Min(420, ImGui.GetContentRegionAvail().X - 20);
        if (view.Download is { } download)
        {
            var progress = download.Progress;
            Ui.Centred(Ui.Neutral, progress.Stage);
            ImGui.SetCursorPosX((ImGui.GetWindowWidth() - width) / 2);
            string detail = string.Join(", ", new[]
            {
                progress.BytesPerSecond is { } speed ? $"{speed / 1e6:0.0} MB/s" : null,
                progress.SecondsLeft is { } left ? $"{Labels.Span((long)left)} left" : null,
            }.Where(w => w is not null));
            ImGui.ProgressBar((float)(progress.Fraction ?? 0), new Vector2(width, 0), progress.Fraction is { } f ? $"{f:0%}  {detail}" : detail);
            ImGui.SetCursorPosX((ImGui.GetWindowWidth() - 90) / 2);
            if (ImGui.Button("Cancel", new Vector2(90, 0))) download.Cancel.Cancel();
            return true;
        }

        if (view.Opening.Count > 0)
        {
            var entry = view.Opening[0].Entry;
            Ui.Centred(Ui.Neutral, Ui.Elide($"Opening {Path.GetFileName(entry.Path)}", width));
            ImGui.SetCursorPosX((ImGui.GetWindowWidth() - width) / 2);
            ImGui.ProgressBar((float)entry.Progress, new Vector2(width, 0), entry.Progress > 0 ? $"{entry.Progress:0%}" : string.Empty);
            return true;
        }

        return false;
    }

    /// <summary>A lane of the project whose file is still being read, is gone, or cannot be read.</summary>
    private static void DrawNotOpen(AppState state, LaneView view)
    {
        ImGui.Dummy(new Vector2(0, 20));
        foreach (string path in view.Lane.Parts.Select(p => p.Path).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var entry = state.Library.Get(path);
            if (entry.Source is not null) continue;
            ImGui.PushID(path);
            if (entry.IsLoading)
            {
                Ui.Centred(Ui.Neutral, $"Opening {Path.GetFileName(path)}");
                ImGui.ProgressBar((float)entry.Progress, new Vector2(-1, 0), entry.Progress > 0 ? $"{entry.Progress:0%}" : string.Empty);
            }
            else
            {
                Ui.Error(entry.IsMissing ? $"Can't find {Path.GetFileName(path)}" : entry.Error ?? "Couldn't open this file");
                Ui.Hint(path);
                if (ImGui.Button("Locate..."))
                {
                    state.Ask(FileDialog.OpenAsync($"Locate {Path.GetFileName(path)}", FileDialog.Videos, Path.GetDirectoryName(path), several: false), files => state.Locate(path, files[0]));
                }

                ImGui.SameLine();
                if (ImGui.Button("Try again")) state.Library.Retry(path);
                ImGui.SameLine();
                if (ImGui.Button("Remove")) state.ClearLane(view.Index);
            }

            ImGui.PopID();
            ImGui.Spacing();
        }
    }

    // ------------------------------------------------------------------ the head of the panel

    private static void DrawHeader(AppState state, LaneView view)
    {
        var lane = view.Lane;
        var colour = new Vector3((lane.Colour >> 16 & 255) / 255f, (lane.Colour >> 8 & 255) / 255f, (lane.Colour & 255) / 255f);
        if (ImGui.ColorEdit3("##colour", ref colour, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.NoTooltip))
        {
            int rgb = ((int)(colour.X * 255 + 0.5f) << 16) | ((int)(colour.Y * 255 + 0.5f) << 8) | (int)(colour.Z * 255 + 0.5f);
            state.Session.Apply(view.Index, lane with { Colour = rgb }, "colour");
        }

        if (ImGui.IsItemDeactivatedAfterEdit()) state.Session.EndMerge(view.Index);
        Ui.Tooltip("Colour of this panel, also shown beside the name in the export");

        // The right end first, to know what room the name has.
        var source = view.Timeline?.Locate(view.Place).Piece.Source;
        string facts = source is null ? string.Empty
            : $"{source.Width}x{source.Height}  {(source.IsVariable ? "~" : string.Empty)}{TimeText.Rate(source.Rate)} fps  {source.Codec}";
        float factsWidth = ImGui.CalcTextSize(facts).X;
        float badges = (source?.IsVariable == true ? 48 : 0) + (lane.Crop.IsWhole ? 0 : 34);
        float right = badges + Ui.IconWidth + 14;
        float free = ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - 5 - right;
        bool showFacts = free > factsWidth + 130;

        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Max(60, free - (showFacts ? factsWidth + 10 : 0)));
        string label = lane.Label;
        if (ImGui.InputTextWithHint("##label", "Runner name", ref label, 200)) state.Session.Apply(view.Index, lane with { Label = label }, "label");
        if (ImGui.IsItemActivated()) state.Focus = view.Index;
        if (ImGui.IsItemDeactivatedAfterEdit()) state.Session.EndMerge(view.Index);
        if (source is not null) Ui.Tooltip($"Shown in the comparison and in the copied retime.\n{source.Path}\n{facts}");

        if (showFacts)
        {
            ImGui.SameLine();
            Ui.Text(Ui.Grey, facts);
        }

        if (source?.IsVariable == true)
        {
            ImGui.SameLine();
            Badge("VFR", Ui.Pack(0xB56A00), Ui.Pack(0xB56A00), Ui.Pack(0xFFFFFF));
            Ui.Tooltip($"Variable frame rate, about {TimeText.Rate(source.Rate)} fps on average. "
                       + "The frames aren't evenly spaced, so this video is timed by its timestamps, not by frames / fps.");
        }

        if (!lane.Crop.IsWhole)
        {
            ImGui.SameLine();
            if (Badge(ImGuiController.HasIcons ? Icons.Crop : "crop", Ui.Pack(Ui.On), ImGui.GetColorU32(ImGuiCol.ButtonHovered), ImGui.GetColorU32(ImGuiCol.Text))) view.Cropping = true;
            var (w, h) = lane.Crop.SizeIn(source?.Width ?? 0, source?.Height ?? 0);
            Ui.Tooltip(source is null ? "Cropped" : $"Cropped to {w} x {h}. Click to change.");
        }

        ImGui.SameLine(ImGui.GetWindowWidth() - Ui.IconWidth - ImGui.GetStyle().WindowPadding.X);
        if (Ui.IconButton("more", Icons.More, "...", "Append, crop, swap, remove")) ImGui.OpenPopup("##more");
        DrawMenu(state, view);
    }

    private static bool Badge(string text, uint colour, uint hovered, uint letters)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, colour);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, hovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, hovered);
        ImGui.PushStyleColor(ImGuiCol.Text, letters);
        bool pressed = ImGui.Button(text);
        ImGui.PopStyleColor(4);
        return pressed;
    }

    private static void DrawMenu(AppState state, LaneView view)
    {
        if (!ImGui.BeginPopup("##more")) return;
        var session = state.Session;
        var lane = view.Lane;
        if (ImGui.MenuItem("Append video...")) state.OpenDialog(view.Index, append: true);
        Ui.Tooltip("For a run recorded in several files. Plays after this one and counts as the same run.");
        if (ImGui.MenuItem("Append from link...")) ImportDialog.Open(view.Index, append: true);
        ImGui.Separator();
        if (ImGui.MenuItem("Crop...", string.Empty, view.Cropping, view.Timeline is not null)) view.Cropping = !view.Cropping;
        if (ImGui.MenuItem("Remove crop", string.Empty, false, !lane.Crop.IsWhole)) session.Apply(view.Index, lane with { Crop = CropBox.Whole });
        ImGui.Separator();
        if (ImGui.MenuItem("Copy retime", "Ctrl+C", false, view.Timing is not null)) Copy(state, view);
        if (ImGui.MenuItem("Go to time or frame...", "G", false, view.Timeline is not null)) GoToDialog.Open(view.Index);
        SendItems(state, view);
        if (ImGui.MenuItem("Reset start, end and cuts", string.Empty, false, view.Timeline is not null) && view.Timeline is { } timeline)
        {
            int part = timeline.Locate(view.Place).Piece.Part;
            session.Apply(view.Index, LaneEdits.WithPart(lane, part, LaneEdits.Whole(lane.Parts[part])));
        }

        if (lane.Parts.Count > 1) Ui.Tooltip("Only for the file at the playhead");

        if (ImGui.MenuItem("Redo", "Ctrl+Y", false, session.CanRedo(view.Index))) state.Redo(view.Index);

        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Volume");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130);
        DrawVolume(state, view);

        ImGui.Separator();
        if (ImGui.BeginMenu("Swap with"))
        {
            foreach (int i in Enumerable.Range(0, Lane.Count).Where(i => i != view.Index).OrderBy(state.NumberOf))
            {
                string there = session[i].IsEmpty ? "empty" : RenderPlan.Name(session[i], i);
                if (ImGui.MenuItem($"Panel {state.NumberOf(i)} ({there})")) state.SwapLanes(view.Index, i);
            }

            ImGui.EndMenu();
        }

        if (ImGui.MenuItem("Replace video...")) state.Ask(FileDialog.OpenAsync("Replace video", FileDialog.Videos, state.Settings.LastVideoFolder, false), files => state.AddFile(view.Index, files[0], append: false));
        if (ImGui.MenuItem("Remove")) state.ClearLane(view.Index);
        ImGui.EndPopup();
    }

    /// <summary>The menu items that give the marked range a panel of its own, for each menu that has them.</summary>
    public static void SendItems(AppState state, LaneView view)
    {
        string? reason = view.Selection is null ? "Select something first: Shift+drag on the timeline, or use A and B" : state.NoPanel;
        if (ImGui.MenuItem("Move selection to a new panel", "Shift+X", false, reason is null)) state.SendSelection(view, move: true);
        Ui.Tooltip(reason ?? "Cuts it from this video and opens it in its own panel");
        if (ImGui.MenuItem("Copy selection to a new panel", string.Empty, false, reason is null)) state.SendSelection(view, move: false);
        Ui.Tooltip(reason ?? "Opens it in its own panel. This video doesn't change.");
    }

    private static void DrawVolume(AppState state, LaneView view)
    {
        int percent = (int)Math.Round(view.Lane.Volume * 100);
        if (ImGui.SliderInt("##volume", ref percent, 0, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp)) state.Session.Apply(view.Index, view.Lane with { Volume = percent / 100.0, Muted = false }, "volume");
        if (ImGui.IsItemDeactivatedAfterEdit()) state.Session.EndMerge(view.Index);
        Ui.Tooltip("Volume here and in the export");
    }

    public static void Copy(AppState state, LaneView view)
    {
        if (view.Timing is not { } timing) return;
        ImGui.SetClipboardText(RetimeNote.Write(RenderPlan.Name(view.Lane, view.Index), timing));
        state.Toast(NoticeKind.Success, "Retime copied");
    }

    // ------------------------------------------------------------------ picture, timeline, buttons

    private static void DrawLoaded(AppState state, LaneView view)
    {
        float row = ImGui.GetFrameHeight();
        float spacing = ImGui.GetStyle().ItemSpacing.Y;
        bool waiting = view.Download is not null || view.Opening.Count > 0;
        float below = TimelineHeight + 34 + row + 3 * spacing + (waiting ? 3 * (row + spacing) : 0);
        float height = Math.Max(60, ImGui.GetContentRegionAvail().Y - below);
        var size = new Vector2(ImGui.GetContentRegionAvail().X, height);

        if (view.Cropping) CropView.Draw(state, view, size);
        else DrawPicture(state, view, size);

        if (waiting) DrawProgress(state, view);
        TimelineBar.Draw(state, view, TimelineHeight);
        DrawTimes(state, view);
        DrawButtons(view, state);
    }

    private static void DrawPicture(AppState state, LaneView view, Vector2 size)
    {
        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##picture", size);
        bool hovered = ImGui.IsItemHovered(), active = ImGui.IsItemActive();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, Ui.Pack(0x15171C), 3);

        if (view.HasPicture)
        {
            // As the export's cell will show it, less the empty edges a cell of another shape adds.
            var source = view.Timeline!.Locate(view.Place).Piece.Source;
            double aspect = view.Texture.Width * source.PixelAspect / view.Texture.Height;
            var place = PicturePlacement.For(view.Texture.Height * aspect, view.Texture.Height, size.X, size.Y, view.Lane.Crop);
            var at = origin + new Vector2((float)place.X, (float)place.Y);
            draw.AddImage(view.Texture.Texture, at, at + new Vector2((float)place.Width, (float)place.Height),
                new Vector2((float)place.SourceX, (float)place.SourceY),
                new Vector2((float)(place.SourceX + place.SourceWidth), (float)(place.SourceY + place.SourceHeight)));
        }
        else if (view.DecodeError is null)
        {
            draw.AddText(origin + size / 2 - new Vector2(30, 8), Ui.Pack(0x9AA0AC), "Loading");
        }

        if (view.DecodeError is { } error) draw.AddText(origin + new Vector2(10, 10), Ui.Pack(0xFF9A8A), Ui.Elide(error, size.X - 20));
        if (view.HasPicture && !view.IsExact)
        {
            // A stand-in is said to be one: a start must not be set on a picture that is not there.
            draw.AddRectFilled(origin + new Vector2(8, 8), origin + new Vector2(94, 30), Ui.Pack(0x000000, 0.6f), 4);
            draw.AddText(origin + new Vector2(16, 11), Ui.Pack(0xFFD37A), "Seeking...");
        }

        if (view.Place >= view.Timeline!.End) Note(draw, origin, size, "End of video", 0x9FD0FF);
        else if (IsEndFrame(view)) Note(draw, origin, size, "End frame (not counted)", 0x9FD0FF);
        else if (Labels.Uncounted(view.Timeline.StateAt(view.Place)) is { } uncounted) Note(draw, origin, size, uncounted, 0xFFB3A0);

        Gestures(state, view, hovered, active, size.X);
    }

    /// <summary>The frame that marks the lane's end instant; it is not shown, but it is not cut out either.</summary>
    private static bool IsEndFrame(LaneView view) => view.Timeline!.Kept().Select(k => k.Until).LastOrDefault(-1) == view.Place;

    private static void Note(ImDrawListPtr draw, Vector2 origin, Vector2 size, string text, int colour)
    {
        var width = ImGui.CalcTextSize(text).X;
        var at = origin + new Vector2(size.X - width - 16, 11);
        draw.AddRectFilled(at - new Vector2(8, 3), at + new Vector2(width + 8, 19), Ui.Pack(0x000000, 0.6f), 4);
        draw.AddText(at, Ui.Pack(colour), text);
    }

    /// <summary>On the picture the wheel steps and a drag scrubs, by the same stretch of time the timeline shows.</summary>
    private static void Gestures(AppState state, LaneView view, bool hovered, bool active, float width)
    {
        var io = ImGui.GetIO();
        var timeline = view.Timeline!;
        if (ImGui.IsItemActivated())
        {
            state.Focus = view.Index;
            _dragPlace = view.Place;
            _dragX = io.MousePos.X;
            _dragging = false;
        }

        if (active)
        {
            float moved = io.MousePos.X - _dragX;
            _dragging |= Math.Abs(moved) > 3;
            if (_dragging)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
                int to = timeline.PlaceAt(Math.Max(0, timeline.SecondsAt(_dragPlace) + moved / width * view.ViewSpan + 0.0005));
                if (to != view.Place) view.Go(to);
            }
        }

        if (!hovered) return;
        _wheel += io.MouseWheel != 0 ? io.MouseWheel : io.MouseWheelH;
        int notches = (int)_wheel;
        if (notches == 0) return;
        _wheel -= notches;
        state.Focus = view.Index;

        // Down is onward, like a page.
        if (io.KeyCtrl) view.StepSeconds(-notches);
        else view.Step(-notches * (io.KeyShift ? 10 : 1));
    }

    private static void DrawTimes(AppState state, LaneView view)
    {
        var timeline = view.Timeline!;
        var (piece, frame) = timeline.Locate(view.Place);
        var start = ImGui.GetCursorPos();
        float width = ImGui.GetContentRegionAvail().X;

        string time = view.Timing is { } timing ? TimeText.Format(timing.Duration, state.Settings.Decimals) : "-";
        ImGui.PushFont(ImGuiController.BigFont);
        float timeWidth = ImGui.CalcTextSize(time).X;
        ImGui.SetCursorPos(start + new Vector2(width - timeWidth, 0));
        Ui.Text(Ui.Neutral, time);
        ImGui.PopFont();
        Ui.Tooltip((view.Timing is { } full ? $"With milliseconds: {TimeText.Format(full.Duration)}\n\n" : string.Empty)
                   + "Time from the start frame to the end frame, without the cuts. The end frame itself isn't counted.\n"
                   + "Constant frame rate: frames / fps. Variable (VFR): difference between the timestamps.\n"
                   + "Cut off, not rounded. You can change the decimals in Settings.");

        // Two small lines on the left: where the playhead is, and what the lane holds.
        string place = frame >= piece.Source.FrameCount ? $"end of video ({piece.Source.FrameCount} frames)" : $"frame {frame} of {piece.Source.FrameCount}";
        ImGui.SetCursorPos(start);
        float room = width - timeWidth - Ui.IconWidth - 16;
        ImGui.TextUnformatted(Ui.Elide($"{TimeText.Format(piece.Source.TimeOf(frame))}   {place}", room));
        ImGui.SetCursorPos(start + new Vector2(0, 16));
        string inLane = timeline.TimeAt(view.Place) is { } at ? $"Timer {TimeText.Format(at, state.Settings.Decimals)}   " : string.Empty;
        string holds = view.Timing is { } t ? $"{t.Frames} frames{(t.Segments.Count > 1 ? $" in {t.Segments.Count} parts" : string.Empty)}" : string.Empty;
        Ui.Text(Ui.Grey, Ui.Elide(inLane + holds, room));

        ImGui.SetCursorPos(start + new Vector2(width - timeWidth - Ui.IconWidth - 8, 3));
        if (Ui.IconButton("copy", Icons.Copy, "Copy", "Copy the retime with start, end, frames and fps, to paste for a mod (Ctrl+C)")) Copy(state, view);
        ImGui.SetCursorPos(start + new Vector2(0, 34));
        ImGui.Dummy(new Vector2(0, 0));
        ImGui.SetCursorPos(start + new Vector2(0, 34 + ImGui.GetStyle().ItemSpacing.Y));
    }

    private const float ButtonSpacing = 3, ArrowWidth = 22;

    /// <summary>The width a row of buttons takes, less the volume, which only ever takes what is left.</summary>
    private static float WidthOf(ButtonRow row)
    {
        float width = 0;
        int count = 0;
        void Add(float button)
        {
            width += button;
            count++;
        }

        void Word(string text) => Add(SmallWidth(text));
        void Icon(string word) => Add(ImGuiController.HasIcons ? Ui.IconWidth : Plain(word));
        static float Plain(string text) => ImGui.CalcTextSize(text).X + 2 * ImGui.GetStyle().FramePadding.X;

        if (row.Ends) Icon("|<");
        if (row.Seconds) Word("-1s");
        if (row.Tens) Word("-10");
        Word("-1");
        Icon("Pause");
        Word("+1");
        if (row.Tens) Word("+10");
        if (row.Seconds) Word("+1s");
        if (row.Ends) Icon(">|");
        Add(Plain(row.SetWords ? "Set start" : "Start"));
        Add(Plain(row.SetWords ? "Set end" : "End"));
        Word("A");
        Word("B");
        Icon("Cut");
        Add(ArrowWidth);
        Icon("Undo");
        Icon("Unmute");

        // Three wider gaps between the groups, and the arrow close to the scissors it belongs to.
        return width + (count - 5) * ButtonSpacing + 3 * row.Gap + 1;
    }

    private static void DrawButtons(LaneView view, AppState state)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ButtonSpacing, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(5, 4));
        float width = ImGui.GetContentRegionAvail().X, end = ImGui.GetCursorScreenPos().X + width;
        var row = ButtonRow.For(width, WidthOf);

        if (row.Ends)
        {
            if (Ui.IconButton("in", Icons.First, "|<", "Go to start (Home)")) view.GoToStart();
            ImGui.SameLine();
        }

        if (row.Seconds)
        {
            if (Small("-1s", "Back 1 second (Ctrl+Left)")) view.StepSeconds(-1);
            ImGui.SameLine();
        }

        if (row.Tens)
        {
            if (Small("-10", "Back 10 frames (Shift+Left)")) view.Step(-10);
            ImGui.SameLine();
        }

        if (Small("-1", "Back 1 frame (Left)")) view.Step(-1);
        ImGui.SameLine();
        if (Ui.IconButton("play", view.IsPlaying ? Icons.Pause : Icons.Play, view.IsPlaying ? "Pause" : "Play", "Play or pause (Space)", on: view.IsPlaying)) view.TogglePlay();
        ImGui.SameLine();
        if (Small("+1", "Forward 1 frame (Right)")) view.Step(1);
        if (row.Tens)
        {
            ImGui.SameLine();
            if (Small("+10", "Forward 10 frames (Shift+Right)")) view.Step(10);
        }

        if (row.Seconds)
        {
            ImGui.SameLine();
            if (Small("+1s", "Forward 1 second (Ctrl+Right)")) view.StepSeconds(1);
        }

        if (row.Ends)
        {
            ImGui.SameLine();
            if (Ui.IconButton("out", Icons.Last, ">|", "Go to end (End)")) view.GoToEnd();
        }

        // Blue only in the panel the keyboard works on, or with four of them everything is blue.
        bool focused = state.Focus == view.Index;
        bool Main(string label) => focused ? Ui.MainButton(label) : ImGui.Button(label);
        ImGui.SameLine(0, row.Gap);
        if (Main((row.SetWords ? "Set start" : "Start") + "###start")) view.SetStart();
        Ui.Tooltip("Start timing on this frame (I or [)");
        ImGui.SameLine();
        if (Main((row.SetWords ? "Set end" : "End") + "###end")) view.SetEnd();
        Ui.Tooltip("Stop timing on this frame (O or ]). This frame isn't counted.\nTo time to the very end of the video, step past the last frame first.");

        ImGui.SameLine(0, row.Gap);
        if (Small("A", "Selection start: the first frame to cut (A).\nOr Shift+drag on the timeline.", on: view.MarkFrom is not null || view.Selection is not null)) view.Mark(end: false);
        ImGui.SameLine();
        if (Small("B", "Selection end: the first frame to keep (B)", on: view.Selection is not null)) view.Mark(end: true);
        ImGui.SameLine();
        if (Ui.IconButton("cut", Icons.Cut, "Cut", "Cut the selection, for example a load (X)", view.Selection is not null)) view.CutSelection();
        ImGui.SameLine(0, 1);
        ImGui.BeginDisabled(view.Selection is null);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(2, 4));
        if (ImGui.Button((ImGuiController.HasIcons ? Icons.Down : "v") + "##send", new Vector2(ArrowWidth, 0))) ImGui.OpenPopup("##sendmenu");
        ImGui.PopStyleVar();
        ImGui.EndDisabled();
        Ui.Tooltip("Move or copy the selection to a new panel");
        if (ImGui.BeginPopup("##sendmenu"))
        {
            SendItems(state, view);
            ImGui.EndPopup();
        }

        ImGui.SameLine(0, row.Gap);
        if (Ui.IconButton("undo", Icons.Undo, "Undo", "Undo (Ctrl+Z). Each panel has its own undo.", state.Session.CanUndo(view.Index))) state.Undo(view.Index);
        ImGui.SameLine();
        if (Ui.IconButton("mute", view.Lane.Muted ? Icons.Mute : Icons.Volume, view.Lane.Muted ? "Unmute" : "Mute", view.Lane.Muted ? "Unmute (M)" : "Mute (M)", on: view.Lane.Muted)) ToggleMute(state, view);
        (view.Buttons, view.ButtonRoom) = (row, end - ImGui.GetItemRectMax().X);
        if (view.ButtonRoom > 70)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(Math.Min(110, ImGui.GetContentRegionAvail().X));
            DrawVolume(state, view);
        }

        ImGui.PopStyleVar(2);
    }

    public static void ToggleMute(AppState state, LaneView view) => state.Session.Apply(view.Index, view.Lane with { Muted = !view.Lane.Muted });

    private static float SmallWidth(string text) => Math.Max(Ui.IconWidth, ImGui.CalcTextSize(text).X + 8);

    /// <summary>A button with a word on it, at least as wide as one with a picture.</summary>
    public static bool Small(string text, string tooltip, bool on = false)
    {
        if (on) ImGui.PushStyleColor(ImGuiCol.Button, Ui.On);
        bool pressed = ImGui.Button(text, new Vector2(SmallWidth(text), 0));
        if (on) ImGui.PopStyleColor();
        Ui.Tooltip(tooltip);
        return pressed;
    }
}
