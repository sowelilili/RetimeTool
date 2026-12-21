using System.Numerics;
using ImGuiNET;
using RetimeGrid.Core.Export;
using RetimeGrid.Core.Model;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.App.Panels;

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

    /// <summary>The drop target for a video that is not there yet.</summary>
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
                if (ImGui.Button("Open...", new Vector2(width, 0))) state.OpenDialog(view.Index);
                ImGui.SameLine(0, 8);
                if (ImGui.Button("Paste link", new Vector2(width, 0))) ImportDialog.Open(view.Index, append: false);
                ImGui.Spacing();
                Ui.Centred(Ui.Grey, "YouTube videos and Shorts, Twitch videos and clips");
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
            string detail = progress.BytesPerSecond is { } speed ? $"{speed / 1e6:0.0} MB/s" : string.Empty;
            if (progress.SecondsLeft is { } left) detail += $", {TimeText.Format((long)left, 0)} left";
            ImGui.ProgressBar((float)(progress.Fraction ?? 0), new Vector2(width, 0), progress.Fraction is { } f ? $"{f:0%}  {detail}" : detail);
            ImGui.SetCursorPosX((ImGui.GetWindowWidth() - 90) / 2);
            if (ImGui.Button("Cancel", new Vector2(90, 0))) download.Cancel.Cancel();
            return true;
        }

        if (view.Opening.Count > 0)
        {
            var entry = view.Opening[0].Entry;
            Ui.Centred(Ui.Neutral, Ui.Elide($"Reading {Path.GetFileName(entry.Path)}", width));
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
                Ui.Centred(Ui.Neutral, $"Reading {Path.GetFileName(path)}");
                ImGui.ProgressBar((float)entry.Progress, new Vector2(-1, 0), entry.Progress > 0 ? $"{entry.Progress:0%}" : string.Empty);
            }
            else
            {
                Ui.Error(entry.IsMissing ? $"File missing: {Path.GetFileName(path)}" : entry.Error ?? "The file could not be opened");
                Ui.Hint(path);
                if (ImGui.Button("Locate..."))
                {
                    state.Ask(FileDialog.OpenAsync($"Where is {Path.GetFileName(path)}?", FileDialog.Videos, Path.GetDirectoryName(path), several: false), files => state.Locate(path, files[0]));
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
        Ui.Tooltip("The lane's colour, here and on its name in the export");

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
        if (ImGui.InputTextWithHint("##label", "Runner", ref label, 200)) state.Session.Apply(view.Index, lane with { Label = label }, "label");
        if (ImGui.IsItemActivated()) state.Focus = view.Index;
        if (ImGui.IsItemDeactivatedAfterEdit()) state.Session.EndMerge(view.Index);
        if (source is not null) Ui.Tooltip($"The name shown in the comparison.\n{source.Path}\n{facts}");

        if (showFacts)
        {
            ImGui.SameLine();
            Ui.Text(Ui.Grey, facts);
        }

        if (source?.IsVariable == true)
        {
            ImGui.SameLine();
            Badge("VFR", 0xB56A00);
            Ui.Tooltip($"Variable frame rate: this file's frames are not evenly spaced (about {TimeText.Rate(source.Rate)} fps on average). "
                       + "Its times are taken from the frames' own timestamps, not from frames / fps.");
        }

        if (!lane.Crop.IsWhole)
        {
            ImGui.SameLine();
            if (Badge(ImGuiController.HasIcons ? Icons.Crop : "crop", 0x2E66B8)) view.Cropping = true;
            var (w, h) = lane.Crop.SizeIn(source?.Width ?? 0, source?.Height ?? 0);
            Ui.Tooltip(source is null ? "Cropped" : $"Cropped to {w} x {h}. Click to change it.");
        }

        ImGui.SameLine(ImGui.GetWindowWidth() - Ui.IconWidth - ImGui.GetStyle().WindowPadding.X);
        if (Ui.IconButton("more", Icons.More, "...", "More: append, crop, order, remove")) ImGui.OpenPopup("##more");
        DrawMenu(state, view);
    }

    private static bool Badge(string text, int rgb)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Ui.Pack(rgb));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Ui.Pack(rgb, 0.85f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Ui.Pack(rgb));
        ImGui.PushStyleColor(ImGuiCol.Text, Ui.Pack(0xFFFFFF));
        bool pressed = ImGui.Button(text);
        ImGui.PopStyleColor(4);
        return pressed;
    }

    private static void DrawMenu(AppState state, LaneView view)
    {
        if (!ImGui.BeginPopup("##more")) return;
        var session = state.Session;
        var lane = view.Lane;
        if (ImGui.MenuItem("Append a video...")) state.OpenDialog(view.Index, append: true);
        if (ImGui.MenuItem("Append from a link...")) ImportDialog.Open(view.Index, append: true);
        ImGui.Separator();
        if (ImGui.MenuItem("Crop picture...", string.Empty, view.Cropping, view.Timeline is not null)) view.Cropping = !view.Cropping;
        if (ImGui.MenuItem("Show the whole picture", string.Empty, false, !lane.Crop.IsWhole)) session.Apply(view.Index, lane with { Crop = CropBox.Whole });
        ImGui.Separator();
        if (ImGui.MenuItem("Copy retime", "Ctrl+C", false, view.Timing is not null)) Copy(state, view);
        if (ImGui.MenuItem("Go to a time or frame...", "G", false, view.Timeline is not null)) GoToDialog.Open(view.Index);
        SendItems(state, view);
        if (ImGui.MenuItem("Undo all cuts in this video", string.Empty, false, view.Timeline is not null) && view.Timeline is { } timeline)
        {
            int part = timeline.Locate(view.Place).Piece.Part;
            session.Apply(view.Index, LaneEdits.WithPart(lane, part, LaneEdits.Whole(lane.Parts[part])));
        }

        if (ImGui.MenuItem("Redo", "Ctrl+Y", false, session.CanRedo(view.Index))) state.Redo(view.Index);

        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Volume");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130);
        DrawVolume(state, view);

        ImGui.Separator();
        if (ImGui.BeginMenu("Move to"))
        {
            for (int i = 0; i < Lane.Count; i++)
            {
                if (i == view.Index) continue;
                string there = session[i].IsEmpty ? "empty" : RenderPlan.Name(session[i], i);
                if (ImGui.MenuItem($"Place {i + 1} ({there})")) state.SwapLanes(view.Index, i);
            }

            ImGui.EndMenu();
        }

        if (ImGui.MenuItem("Replace with...")) state.Ask(FileDialog.OpenAsync("Replace the video", FileDialog.Videos, state.Settings.LastVideoFolder, false), files => state.AddFile(view.Index, files[0], append: false));
        if (ImGui.MenuItem("Remove from the comparison")) state.ClearLane(view.Index);
        ImGui.EndPopup();
    }

    /// <summary>The menu items that give the marked range a panel of its own, for each menu that has them.</summary>
    public static void SendItems(AppState state, LaneView view)
    {
        string? reason = view.Selection is null ? "Mark a range first: Shift+drag on the timeline, or A and B at the playhead" : state.NoPanel;
        if (ImGui.MenuItem("Move marked range to a new panel", "Shift+X", false, reason is null)) state.SendSelection(view, move: true);
        Ui.Tooltip(reason ?? "Cuts it out here and shows it as a video of its own, to be compared");
        if (ImGui.MenuItem("Copy marked range to a new panel", string.Empty, false, reason is null)) state.SendSelection(view, move: false);
        Ui.Tooltip(reason ?? "Shows it as a video of its own and leaves this one as it is");
    }

    private static void DrawVolume(AppState state, LaneView view)
    {
        int percent = (int)Math.Round(view.Lane.Volume * 100);
        if (ImGui.SliderInt("##volume", ref percent, 0, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp)) state.Session.Apply(view.Index, view.Lane with { Volume = percent / 100.0, Muted = false }, "volume");
        if (ImGui.IsItemDeactivatedAfterEdit()) state.Session.EndMerge(view.Index);
        Ui.Tooltip("Volume, here and in the export's mix");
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
            draw.AddText(origin + size / 2 - new Vector2(30, 8), Ui.Pack(0x9AA0AC), "Decoding");
        }

        if (view.DecodeError is { } error) draw.AddText(origin + new Vector2(10, 10), Ui.Pack(0xFF9A8A), Ui.Elide(error, size.X - 20));
        if (view.HasPicture && !view.IsExact)
        {
            // A stand-in is said to be one: a start must not be set on a picture that is not there.
            draw.AddRectFilled(origin + new Vector2(8, 8), origin + new Vector2(94, 30), Ui.Pack(0x000000, 0.6f), 4);
            draw.AddText(origin + new Vector2(16, 11), Ui.Pack(0xFFD37A), "seeking...");
        }

        if (view.Place >= view.Timeline!.End) Note(draw, origin, size, "End of video", 0x9FD0FF);
        else if (IsEndFrame(view)) Note(draw, origin, size, "End frame: the time stops here", 0x9FD0FF);
        else if (!view.Timeline.IsKept(view.Place)) Note(draw, origin, size, "Cut away", 0xFFB3A0);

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

        string time = view.Timing is { } timing ? TimeText.Format(timing.Duration) : "-";
        ImGui.PushFont(ImGuiController.BigFont);
        float timeWidth = ImGui.CalcTextSize(time).X;
        ImGui.SetCursorPos(start + new Vector2(width - timeWidth, 0));
        Ui.Text(Ui.Neutral, time);
        ImGui.PopFont();
        Ui.Tooltip("This lane's retime. The start frame is the first one shown; the end frame is the one on which the time stops. "
                   + "The time is what lies between them: frames / fps, or the difference of their timestamps when the frame rate is variable. Cut fractions of a millisecond are dropped, never rounded up.");

        // Two small lines on the left: where the playhead is, and what the lane holds.
        string place = frame >= piece.Source.FrameCount ? $"end of video ({piece.Source.FrameCount} frames)" : $"frame {frame} of {piece.Source.FrameCount}";
        ImGui.SetCursorPos(start);
        float room = width - timeWidth - Ui.IconWidth - 16;
        ImGui.TextUnformatted(Ui.Elide($"{TimeText.Format(piece.Source.TimeOf(frame))}   {place}", room));
        ImGui.SetCursorPos(start + new Vector2(0, 16));
        string inLane = timeline.TimeAt(view.Place) is { } at ? $"timer {TimeText.Format(at)}   " : string.Empty;
        string holds = view.Timing is { } t ? $"{t.Frames} frames kept{(t.Segments.Count > 1 ? $" in {t.Segments.Count} pieces" : string.Empty)}" : string.Empty;
        Ui.Text(Ui.Grey, Ui.Elide(inLane + holds, room));

        ImGui.SetCursorPos(start + new Vector2(width - timeWidth - Ui.IconWidth - 8, 3));
        if (Ui.IconButton("copy", Icons.Copy, "Copy", "Copy retime: name, start, end, frames, fps and time (Ctrl+C)")) Copy(state, view);
        ImGui.SetCursorPos(start + new Vector2(0, 34));
        ImGui.Dummy(new Vector2(0, 0));
        ImGui.SetCursorPos(start + new Vector2(0, 34 + ImGui.GetStyle().ItemSpacing.Y));
    }

    private static void DrawButtons(LaneView view, AppState state)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(3, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(5, 4));
        float width = ImGui.GetContentRegionAvail().X;
        
        // What does not fit is still on the keyboard and the wheel.
        bool wide = width > 640, roomy = width > 560, tens = width > 510;
        float gap = tens ? 10 : 6;

        if (Ui.IconButton("in", Icons.First, "|<", "To the start (Home)")) view.GoToStart();
        ImGui.SameLine();
        if (roomy)
        {
            if (Small("-1s", "Back one second (Ctrl+Left)")) view.StepSeconds(-1);
            ImGui.SameLine();
        }

        if (tens)
        {
            if (Small("-10", "Back ten frames (Shift+Left)")) view.Step(-10);
            ImGui.SameLine();
        }

        if (Small("-1", "Back one frame (Left)")) view.Step(-1);
        ImGui.SameLine();
        if (Ui.IconButton("play", view.IsPlaying ? Icons.Pause : Icons.Play, view.IsPlaying ? "Pause" : "Play", "Play or pause (Space)", on: view.IsPlaying)) view.TogglePlay();
        ImGui.SameLine();
        if (Small("+1", "On one frame (Right)")) view.Step(1);
        ImGui.SameLine();
        if (tens)
        {
            if (Small("+10", "On ten frames (Shift+Right)")) view.Step(10);
            ImGui.SameLine();
        }

        if (roomy)
        {
            if (Small("+1s", "On one second (Ctrl+Right)")) view.StepSeconds(1);
            ImGui.SameLine();
        }

        if (Ui.IconButton("out", Icons.Last, ">|", "To the end (End)")) view.GoToEnd();

        ImGui.SameLine(0, gap);
        if (Ui.MainButton(wide ? "Set start" : "Start")) view.SetStart();
        Ui.Tooltip("The frame on the screen becomes the first one shown (I or [)");
        ImGui.SameLine();
        if (Ui.MainButton(wide ? "Set end" : "End")) view.SetEnd();
        Ui.Tooltip("The frame on the screen becomes the end: the time stops the instant it appears (O or ]). "
                   + "To time up to the very end of the video, step past its last frame first.");

        ImGui.SameLine(0, gap);
        if (Small("A", "Mark the beginning of a cut: the first frame to go (A). Or Shift+drag on the timeline.")) view.Mark(end: false);
        ImGui.SameLine();
        if (Small("B", "Mark the end of a cut: the first frame that stays (B)")) view.Mark(end: true);
        ImGui.SameLine();
        if (Ui.IconButton("cut", Icons.Cut, "Cut", "Take the marked range out, to remove a load for example (X)", view.Selection is not null)) view.CutSelection();
        ImGui.SameLine(0, 1);
        ImGui.BeginDisabled(view.Selection is null);
        if (ImGui.Button((ImGuiController.HasIcons ? Icons.Down : "v") + "##send", new Vector2(18, 0))) ImGui.OpenPopup("##sendmenu");
        ImGui.EndDisabled();
        Ui.Tooltip("Move or copy the marked range to a new panel");
        if (ImGui.BeginPopup("##sendmenu"))
        {
            SendItems(state, view);
            ImGui.EndPopup();
        }

        ImGui.SameLine(0, gap);
        if (Ui.IconButton("undo", Icons.Undo, "Undo", "Undo the last change to this video (Ctrl+Z)", state.Session.CanUndo(view.Index))) state.Undo(view.Index);
        ImGui.SameLine();
        if (Ui.IconButton("mute", view.Lane.Muted ? Icons.Mute : Icons.Volume, view.Lane.Muted ? "Unmute" : "Mute", "Sound on or off (M); the volume is in the menu", on: view.Lane.Muted)) ToggleMute(state, view);
        if (width > 700)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(Math.Min(110, ImGui.GetContentRegionAvail().X));
            DrawVolume(state, view);
        }

        ImGui.PopStyleVar(2);
    }

    public static void ToggleMute(AppState state, LaneView view) => state.Session.Apply(view.Index, view.Lane with { Muted = !view.Lane.Muted });

    private static bool Small(string text, string tooltip)
    {
        bool pressed = ImGui.Button(text, new Vector2(Math.Max(Ui.IconWidth, ImGui.CalcTextSize(text).X + 8), 0));
        Ui.Tooltip(tooltip);
        return pressed;
    }
}
