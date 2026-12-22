using System.Numerics;
using ImGuiNET;
using RetimeTool.Core.Playback;
using RetimeTool.Core.Timing;

namespace RetimeTool.App.Panels;

/// <summary>
/// A lane's timeline: its files end to end, kept ranges in the lane's colour, cuts hatched, the
/// marked range, and the playhead. Left button seeks, Shift+left marks, wheel zooms, middle button
/// or Shift+wheel scrolls, right button opens the menu.
/// </summary>
public static class TimelineBar
{
    private const float RulerHeight = 15;

    private static readonly double[] TickSteps = [1 / 60.0, 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];

    /// <summary>The place a drag or the menu began at; one mouse, so one of each is enough.</summary>
    private static int _markedFrom;
    private static bool _marking;
    private static int _menuPlace;

    public static void Draw(AppState state, LaneView view, float height)
    {
        if (view.Timeline is not { } timeline) return;

        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(Math.Max(60, ImGui.GetContentRegionAvail().X), height);
        ImGui.InvisibleButton("##timeline", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonMiddle | ImGuiButtonFlags.MouseButtonRight);
        bool hovered = ImGui.IsItemHovered(), active = ImGui.IsItemActive();

        float X(double seconds) => origin.X + (float)((seconds - view.ViewStart) / view.ViewSpan * size.X);
        double SecondsAt(float x) => view.ViewStart + (x - origin.X) / size.X * view.ViewSpan;

        Input(state, view, hovered, active, size.X, SecondsAt);

        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(origin, origin + size, true);
        float top = origin.Y + RulerHeight, bottom = origin.Y + size.Y;
        draw.AddRectFilled(origin, origin + size, Ui.Pack(0xE4E6EC), 3);
        DrawRuler(draw, view, origin, size, X);

        // Everything first as cut away, then the kept ranges over it.
        float end = X(timeline.Seconds);
        draw.AddRectFilled(new Vector2(X(0), top), new Vector2(end, bottom), Ui.Pack(0xC9CCD6));
        for (float x = X(0) - (X(0) - origin.X) % 9 - 18; x < Math.Min(end, origin.X + size.X) + 9; x += 9)
        {
            if (x > X(0) - 18) draw.AddLine(new Vector2(x, bottom), new Vector2(x + 14, top), Ui.Pack(0xB4B8C4), 1);
        }

        int colour = view.Lane.Colour;
        foreach (var (_, from, until) in timeline.Kept())
        {
            float x0 = X(timeline.SecondsAt(from)), x1 = Math.Max(X(timeline.SecondsAt(until)), x0 + 1);
            if (x1 < origin.X || x0 > origin.X + size.X) continue;
            draw.AddRectFilled(new Vector2(x0, top), new Vector2(x1, bottom), Ui.Pack(colour, 0.72f));
            draw.AddRectFilled(new Vector2(x0, top), new Vector2(Math.Min(x1, x0 + 3), bottom), Ui.Pack(Dark(colour)));
            draw.AddRectFilled(new Vector2(Math.Max(x0, x1 - 3), top), new Vector2(x1, bottom), Ui.Pack(Dark(colour)));
        }

        // Names of the files, where there is more than one, at each one's beginning.
        if (timeline.Pieces.Count > 1)
        {
            foreach (var piece in timeline.Pieces)
            {
                float x0 = X(piece.Start), x1 = X(piece.Start + piece.Length);
                if (piece.Part > 0) draw.AddLine(new Vector2(x0, origin.Y), new Vector2(x0, bottom), Ui.Pack(0x3A3D46), 2);
                float room = Math.Min(x1, origin.X + size.X) - Math.Max(x0, origin.X) - 12;
                if (room > 40) draw.AddText(new Vector2(Math.Max(x0, origin.X) + 7, top + 2), Ui.Pack(0xFFFFFF), Ui.Elide($"{piece.Part + 1}. {piece.Source.Name}", room));
            }
        }

        Vector2[]? flag = null;
        if (view.Selection is { } range)
        {
            float x0 = X(timeline.SecondsAt(range.From)), x1 = X(timeline.SecondsAt(range.Until));
            draw.AddRectFilled(new Vector2(x0, top), new Vector2(x1, bottom), Ui.Pack(0xD02F2F, 0.45f));
            draw.AddRect(new Vector2(x0, top), new Vector2(x1, bottom), Ui.Pack(0xB01818), 0, 0, 1.5f);
        }
        else if (view.MarkFrom is { } mark)
        {
            float x = X(timeline.SecondsAt(mark));
            draw.AddLine(new Vector2(x, top), new Vector2(x, bottom), Ui.Pack(0xB01818), 2);
        }

        // A flag in the ruler, since the playhead stands on the mark that was just set and hides it.
        if ((view.MarkFrom ?? view.Selection?.From) is { } marked)
        {
            float x = X(timeline.SecondsAt(marked));
            flag = [new Vector2(x, top - 8), new Vector2(x + 7, top - 4), new Vector2(x, top)];
        }

        float at = X(timeline.SecondsAt(view.Place));
        draw.AddLine(new Vector2(at, origin.Y), new Vector2(at, bottom), Ui.Pack(0x14161C), 2);
        draw.AddTriangleFilled(new Vector2(at - 6, origin.Y), new Vector2(at + 6, origin.Y), new Vector2(at, origin.Y + 8), Ui.Pack(0x14161C));

        if (flag is not null) draw.AddTriangleFilled(flag[0], flag[1], flag[2], Ui.Pack(0xB01818));

        // A bar along the bottom says how much of the whole is in view.
        if (view.ViewSpan < timeline.Seconds * 0.999)
        {
            float x0 = origin.X + (float)(view.ViewStart / timeline.Seconds * size.X);
            float width = Math.Max(8, (float)(view.ViewSpan / timeline.Seconds * size.X));
            draw.AddRectFilled(new Vector2(x0, bottom - 3), new Vector2(x0 + width, bottom), Ui.Pack(0x14161C, 0.55f), 1.5f);
        }

        draw.PopClipRect();
        Menu(state, view);
    }

    private static int Dark(int rgb) => ((rgb >> 16 & 255) * 6 / 10 << 16) | ((rgb >> 8 & 255) * 6 / 10 << 8) | (rgb & 255) * 6 / 10;

    private static void Input(AppState state, LaneView view, bool hovered, bool active, float width, Func<float, double> secondsAt)
    {
        var io = ImGui.GetIO();
        var timeline = view.Timeline!;
        int under = timeline.PlaceAt(secondsAt(Math.Clamp(io.MousePos.X, ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().X)));

        if (ImGui.IsItemActivated()) state.Focus = view.Index;
        if (ImGui.IsItemActivated() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _marking = io.KeyShift;
            _markedFrom = under;
        }

        if (active && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (_marking) view.Select(_markedFrom, under);

            // The view stays put under a drag, or it would run away from the cursor.
            else if (view.Place != under || view.IsPlaying) view.Go(under, follow: false);
        }

        if (active && ImGui.IsMouseDown(ImGuiMouseButton.Middle)) view.Pan(-io.MouseDelta.X / width * view.ViewSpan);
        if (!hovered) return;

        float wheel = io.MouseWheel != 0 ? io.MouseWheel : io.MouseWheelH;
        if (wheel != 0 && io.KeyShift) view.Pan(-wheel * view.ViewSpan * 0.12);
        else if (wheel != 0) view.Zoom(Math.Pow(0.8, wheel), secondsAt(io.MousePos.X));

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            state.Focus = view.Index;
            _menuPlace = under;
            ImGui.OpenPopup("##timelinemenu");
        }

        if (!active)
        {
            var (piece, frame) = timeline.Locate(under);
            string where = under >= timeline.End ? "end of video" : $"frame {frame}";
            Ui.SetTooltip($"{TimeText.Format(piece.Source.TimeOf(frame))}  ·  {where}{Aside(timeline, under)}");
        }
    }

    /// <summary>What the tooltip adds about a frame that is not counted. The end frame and the end of the video speak for themselves.</summary>
    private static string Aside(LaneTimeline timeline, int place) =>
        place < timeline.End && Labels.Uncounted(timeline.StateAt(place)) is { } words ? "  ·  " + words.ToLowerInvariant() : string.Empty;

    private static void Menu(AppState state, LaneView view)
    {
        if (!ImGui.BeginPopup("##timelinemenu")) return;
        if (view.Timeline is { } timeline)
        {
            if (ImGui.MenuItem("Set start here")) view.SetStart(_menuPlace);
            if (ImGui.MenuItem("Set end here")) view.SetEnd(_menuPlace);
            bool cut = _menuPlace < timeline.End && !timeline.IsKept(_menuPlace);
            if (ImGui.MenuItem(Labels.Restore(timeline.StateAt(_menuPlace)), string.Empty, false, cut)) view.Restore(_menuPlace);
            if (cut)
            {
                if (ImGui.MenuItem("Open this section in a new panel", string.Empty, false, state.NoPanel is null)) state.SendSection(view, _menuPlace);
                Ui.Tooltip(state.NoPanel ?? "This video doesn't change");
            }

            ImGui.Separator();
            if (ImGui.MenuItem("Cut selection", "X", false, view.Selection is not null)) view.CutSelection();
            LanePanel.SendItems(state, view);
            if (ImGui.MenuItem("Clear selection", "Esc", false, view.Selection is not null || view.MarkFrom is not null)) view.ClearSelection();
            ImGui.Separator();
            if (ImGui.MenuItem("Zoom out fully")) view.ShowAll();
            if (timeline.Pieces.Count > 1)
            {
                ImGui.Separator();
                int part = timeline.Locate(_menuPlace).Piece.Part;
                if (ImGui.MenuItem("Move this file earlier", string.Empty, false, part > 0)) state.Session.Apply(view.Index, Core.Model.LaneEdits.MovePart(view.Lane, part, -1));
                if (ImGui.MenuItem("Move this file later", string.Empty, false, part < timeline.Pieces.Count - 1)) state.Session.Apply(view.Index, Core.Model.LaneEdits.MovePart(view.Lane, part, 1));
                if (ImGui.MenuItem("Remove this file")) state.Session.Apply(view.Index, Core.Model.LaneEdits.RemovePart(view.Lane, part));
            }
        }

        ImGui.EndPopup();
    }

    private static void DrawRuler(ImDrawListPtr draw, LaneView view, Vector2 origin, Vector2 size, Func<double, float> x)
    {
        double step = TickSteps.FirstOrDefault(s => s / view.ViewSpan * size.X >= 74);
        if (step == 0) step = 7200;
        long first = Math.Max(0, (long)Math.Floor(view.ViewStart / step));
        for (long i = first; i * step <= view.ViewStart + view.ViewSpan && i < first + 400; i++)
        {
            double at = i * step;
            if (at > view.Timeline!.Seconds) break;
            float left = x(at);
            draw.AddLine(new Vector2(left, origin.Y + 9), new Vector2(left, origin.Y + RulerHeight), Ui.Pack(0x8A8F9C));
            var time = new Rational((long)Math.Round(at * 1000), 1000);
            string text = TimeText.Format(time, step < 0.1 ? 3 : step < 1 ? 2 : 0);
            if (left + 3 + ImGui.CalcTextSize(text).X * 12 / ImGui.GetFontSize() > origin.X + size.X) continue;
            draw.AddText(ImGui.GetFont(), 12, new Vector2(left + 3, origin.Y), Ui.Pack(0x5A5F6C), text);
        }
    }
}
