using System.Numerics;
using ImGuiNET;

namespace RetimeTool.App.Panels;

/// <summary>The bar at the top, the lanes below it, and the keyboard.</summary>
public sealed class MainPanel : IDisposable
{
    private const float AddStripWidth = 118;

    private readonly ComparisonPanel _comparison = new();

    /// <summary>Where each lane was drawn last, for telling what a file was dropped on.</summary>
    private readonly (int Lane, Vector2 Min, Vector2 Max)[] _places = new (int, Vector2, Vector2)[Core.Model.Lane.Count];
    private int _placeCount;

    public int? LaneAt(Vector2 point)
    {
        for (int i = 0; i < _placeCount; i++)
        {
            var (lane, min, max) = _places[i];
            if (point.X >= min.X && point.X < max.X && point.Y >= min.Y && point.Y < max.Y) return lane;
        }

        return null;
    }

    public void Draw(AppState state)
    {
        // Asked before they are drawn: the Esc that closes a dialog is not one for what is behind it.
        bool dialog = ExportDialog.IsOpen || ImportDialog.IsOpen || SettingsDialog.IsOpen || GoToDialog.IsOpen || ShortcutsDialog.IsOpen || Questions.IsOpen(state);
        DrawToolbar(state);
        _placeCount = 0;
        if (state.Comparison is { } player) _comparison.Draw(state, player);
        else DrawLanes(state);

        ImportDialog.Draw(state);
        SettingsDialog.Draw(state);
        ExportDialog.Draw(state);
        GoToDialog.Draw(state);
        ShortcutsDialog.Draw();
        Questions.Draw(state);
        if (!dialog) Keyboard(state);
    }

    // ------------------------------------------------------------------ the bar

    private static void DrawToolbar(AppState state)
    {
        if (ImGui.Button("New")) state.Unsaved(state.NewProject);
        ImGui.SameLine();
        if (ImGui.Button("Open...")) ImGui.OpenPopup("##open");
        if (ImGui.BeginPopup("##open"))
        {
            if (ImGui.MenuItem("Videos...", "Ctrl+O")) state.OpenDialog(null);
            if (ImGui.MenuItem("Project...")) state.OpenProjectDialog();
            ImGui.EndPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Save")) state.Save();
        Ui.Tooltip("Save the project (Ctrl+S). Ctrl+Shift+S saves it under a new name.\nWhat you have open also comes back the next time you start the app.");
        ImGui.SameLine();
        if (ImGui.Button("Import link...")) ImportDialog.Open(state.FirstEmpty?.Index ?? state.Focus, append: state.FirstEmpty is null);
        Ui.Tooltip("Download a video from YouTube or Twitch. You can also copy a link and press Ctrl+V.");

        ImGui.SameLine(0, 20);
        ImGui.BeginDisabled(state.NotReady is not null);
        if (state.Comparison is null)
        {
            if (ImGui.Button("Preview comparison")) state.OpenComparison();
            Ui.Tooltip(state.NotReady ?? "Play the videos together, as they'll look in the export (P)");
        }
        else
        {
            if (ImGui.Button("Back to editing")) state.CloseComparison();
            Ui.Tooltip("Esc or P");
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        var job = state.Export;
        string export = Labels.Export(job is { IsRunning: true } ? job.Progress.Fraction : null, job is { IsRunning: false }, job?.Error);
        if (Ui.MainButton(export + "###export", enabled: job is not null || state.NotReady is null)) ExportDialog.Open(state);
        if (job is null) Ui.Tooltip(state.NotReady ?? "Save the comparison as a video (Ctrl+E)");

        // The project's name in what is left of the middle, Shortcuts and Settings at the end.
        static float Wide(string text) => ImGui.CalcTextSize(text).X + 2 * ImGui.GetStyle().FramePadding.X;
        float end = ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X - Wide("Settings") - ImGui.GetStyle().ItemSpacing.X - Wide("Shortcuts");
        ImGui.SameLine(0, 20);
        float room = end - ImGui.GetCursorPosX() - 16;
        if (room > 60)
        {
            string name = Ui.Elide(state.Title + (state.Session.IsDirty ? " *" : string.Empty), room);
            ImGui.SetCursorPosX(end - 16 - ImGui.CalcTextSize(name).X);
            ImGui.AlignTextToFramePadding();
            Ui.Text(Ui.Grey, name);
            if (state.Session.IsDirty) Ui.Tooltip("Not saved to a project file yet. It will still be here the next time you start the app.");
        }

        ImGui.SameLine(end);
        if (ImGui.Button("Shortcuts")) ShortcutsDialog.Open();
        Ui.Tooltip("Keys and mouse (F1)");
        ImGui.SameLine();
        if (ImGui.Button("Settings")) SettingsDialog.Open(state);
    }

    // ------------------------------------------------------------------ the lanes

    private void DrawLanes(AppState state)
    {
        var room = ImGui.GetContentRegionAvail();
        float gap = ImGui.GetStyle().ItemSpacing.X;
        var used = state.Used.ToList();
        if (used.Count > 0 && !state.Focused.IsUsed) state.Focus = used[0].Index;

        // A picture in a quarter of the window is too small to crop on, so it gets all of it meanwhile.
        if (used.Count > 1 && (state.Focused.Cropping ? state.Focused : used.FirstOrDefault(v => v.Cropping)) is { } cropping)
        {
            state.Focus = cropping.Index;
            foreach (var other in used.Where(v => v != cropping && v.IsPlaying)) other.Stop();
            used = [cropping];
        }

        var origin = ImGui.GetCursorPos();
        void Place(LaneView view, float x, float y, float width, float height, bool narrow = false)
        {
            ImGui.SetCursorPos(origin + new Vector2(x, y));
            var at = ImGui.GetCursorScreenPos();
            var size = new Vector2(width, height);
            _places[_placeCount++] = (view.Index, at, at + size);
            if (view.IsUsed) LanePanel.Draw(state, view, size);
            else if (used.Count == 0) LanePanel.DrawWelcome(state, view, size);
            else LanePanel.DrawEmpty(state, view, size, narrow);
        }

        switch (used.Count)
        {
            case 1 when used[0].Cropping && state.Used.Skip(1).Any():
                Place(used[0], 0, 0, room.X, room.Y);
                break;
            case 0:
                Place(state.Lanes[0], 0, 0, room.X, room.Y);
                break;
            case 1:
            case 2:
            {
                // One video fills the window and two share it, with a strip left to drop the next on.
                var next = state.FirstEmpty!;
                float width = (room.X - AddStripWidth - used.Count * gap) / used.Count;
                for (int i = 0; i < used.Count; i++) Place(used[i], i * (width + gap), 0, width, room.Y);
                Place(next, room.X - AddStripWidth, 0, AddStripWidth, room.Y, narrow: true);
                break;
            }

            default:
            {
                if (used.Count == 3) used.Add(state.FirstEmpty!);
                float width = (room.X - gap) / 2, height = (room.Y - gap) / 2;
                for (int i = 0; i < 4; i++) Place(used[i], i % 2 * (width + gap), i / 2 * (height + gap), width, height);
                break;
            }
        }
    }

    // ------------------------------------------------------------------ the keyboard

    private static void Keyboard(AppState state)
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput || io.KeyAlt || ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)) return;

        static bool Key(ImGuiKey key, bool repeat = false) => ImGui.IsKeyPressed(key, repeat);
        bool ctrl = io.KeyCtrl, shift = io.KeyShift;

        if (Key(ImGuiKey.F1)) ShortcutsDialog.Open();
        if (ctrl && Key(ImGuiKey.S))
        {
            if (shift) state.SaveAs();
            else state.Save();
        }

        if (ctrl && Key(ImGuiKey.O)) state.OpenDialog(null);
        if (ctrl && Key(ImGuiKey.N)) state.Unsaved(state.NewProject);
        if (ctrl && Key(ImGuiKey.E)) ExportDialog.Open(state);

        if (state.Comparison is { } player)
        {
            if (Key(ImGuiKey.Escape) || (Key(ImGuiKey.P) && !ctrl)) state.CloseComparison();
            else if (Key(ImGuiKey.Space)) ComparisonPanel.Toggle(player);
            else if (Key(ImGuiKey.Home)) player.Seek(0);
            else if (Key(ImGuiKey.End)) player.Seek(player.Plan.SlowestEnd);
            else if (Key(ImGuiKey.LeftArrow, true)) ComparisonPanel.Step(player, -Steps());
            else if (Key(ImGuiKey.RightArrow, true)) ComparisonPanel.Step(player, Steps());

            long Steps() => ctrl ? (long)Math.Round(player.Plan.Rate.ToDouble()) : shift ? 10 : 1;
            return;
        }

        if (ctrl && Key(ImGuiKey.V))
        {
            if (ImportDialog.ClipboardLink() is { } link) ImportDialog.Open(state.FirstEmpty?.Index ?? state.Focus, append: state.FirstEmpty is null, link);
            else state.Toast(NoticeKind.Info, "No YouTube or Twitch link on the clipboard");
        }

        if (!ctrl && Key(ImGuiKey.P)) state.OpenComparison();
        if (!ctrl && !shift)
        {
            // The number keys pick a video by its place on the screen.
            int number = 0;
            foreach (var used in state.Used)
            {
                if (Key(ImGuiKey._1 + number++)) state.Focus = used.Index;
            }
        }

        var view = state.Focused;
        if (view.Lane.IsEmpty && !state.Session.CanUndo(view.Index) && !state.Session.CanRedo(view.Index)) return;
        if (ctrl && Key(ImGuiKey.Z, true))
        {
            if (shift) state.Redo(view.Index);
            else state.Undo(view.Index);
        }

        if (ctrl && Key(ImGuiKey.Y, true)) state.Redo(view.Index);
        if (ctrl && Key(ImGuiKey.C)) LanePanel.Copy(state, view);
        if (view.Cropping && (Key(ImGuiKey.Escape) || Key(ImGuiKey.Enter) || Key(ImGuiKey.KeypadEnter)))
        {
            view.Cropping = false;
            return;
        }

        // In crop mode the bare arrows are the box's; Ctrl still seeks, and so does the timeline.
        if (view.Cropping && view.HasPicture && !ctrl)
        {
            int step = shift ? 10 : 1;
            if (Key(ImGuiKey.LeftArrow, true)) CropView.Nudge(state, view, -step, 0);
            if (Key(ImGuiKey.RightArrow, true)) CropView.Nudge(state, view, step, 0);
            if (Key(ImGuiKey.UpArrow, true)) CropView.Nudge(state, view, 0, -step);
            if (Key(ImGuiKey.DownArrow, true)) CropView.Nudge(state, view, 0, step);
        }
        else
        {
            if (Key(ImGuiKey.LeftArrow, true)) Move(-1);
            if (Key(ImGuiKey.RightArrow, true)) Move(1);
        }

        if (ctrl) return;

        if (Key(ImGuiKey.Space)) view.TogglePlay();
        if (Key(ImGuiKey.Home)) view.GoToStart();
        if (Key(ImGuiKey.End)) view.GoToEnd();
        if (Key(ImGuiKey.I) || Key(ImGuiKey.LeftBracket)) view.SetStart();
        if (Key(ImGuiKey.O) || Key(ImGuiKey.RightBracket)) view.SetEnd();
        if (Key(ImGuiKey.A)) view.Mark(end: false);
        if (Key(ImGuiKey.B)) view.Mark(end: true);
        if (Key(ImGuiKey.X) && shift) state.SendSelection(view, move: true);
        else if (Key(ImGuiKey.X) || Key(ImGuiKey.Delete)) view.CutSelection();
        if (Key(ImGuiKey.G) && view.Timeline is not null) GoToDialog.Open(view.Index);
        if (Key(ImGuiKey.M)) LanePanel.ToggleMute(state, view);
        if (Key(ImGuiKey.Escape)) view.ClearSelection();

        void Move(int direction)
        {
            if (ctrl) view.StepSeconds(direction);
            else view.Step(direction * (shift ? 10 : 1));
        }
    }

    public void Dispose() => _comparison.Dispose();
}
