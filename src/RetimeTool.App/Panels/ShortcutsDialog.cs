using ImGuiNET;

namespace RetimeTool.App.Panels;

/// <summary>The keys and the mouse, as the README lists them: none of it can be found out by looking.</summary>
public static class ShortcutsDialog
{
    private static readonly (string, string)[] Keys =
    [
        ("1 to 4", "Pick a panel"),
        ("Space", "Play or pause"),
        ("Left, Right", "1 frame (Shift: 10 frames, Ctrl: 1 second)"),
        ("Home, End", "Go to start, go to end"),
        ("I or [", "Set start"),
        ("O or ]", "Set end"),
        ("A, B", "Selection start, selection end"),
        ("X", "Cut the selection"),
        ("Shift+X", "Move the selection to a new panel"),
        ("Esc", "Clear the selection"),
        ("G", "Go to a time or frame"),
        ("M", "Mute"),
        ("Ctrl+C", "Copy the retime"),
        ("Ctrl+Z, Ctrl+Y", "Undo, redo (each panel has its own)"),
        ("P", "Preview the comparison"),
        ("Ctrl+V", "Import a copied link"),
        ("Ctrl+O, Ctrl+S, Ctrl+E", "Open videos, save project, export"),
    ];

    private static readonly (string, string)[] Mouse =
    [
        ("Wheel on the video", "1 frame (Shift: 10 frames, Ctrl: 1 second)"),
        ("Drag on the video", "Scrub"),
        ("Click or drag on the timeline", "Seek"),
        ("Shift+drag on the timeline", "Select"),
        ("Wheel on the timeline", "Zoom"),
        ("Shift+wheel or middle-drag there", "Scroll"),
    ];

    private static bool _open;

    public static bool IsOpen => _open;

    public static void Open() => _open = true;

    public static void Draw()
    {
        if (!_open) return;
        if (!Ui.BeginModal("Shortcuts", 860))
        {
            _open = false;
            return;
        }

        if (ImGui.BeginTable("##columns", 2))
        {
            ImGui.TableSetupColumn("keys", ImGuiTableColumnFlags.WidthFixed, 450);
            ImGui.TableSetupColumn("mouse", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextColumn();
            Ui.Heading("Keys");
            List(Keys, 165);
            ImGui.TableNextColumn();
            Ui.Heading("Mouse");
            foreach (var (what, does) in Mouse)
            {
                ImGui.TextUnformatted(what);
                Ui.Hint(does);
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        Ui.Hint("Keys work on the panel with the blue outline.");
        ImGui.Spacing();
        if (ImGui.Button("Close", new(110, 0)))
        {
            _open = false;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private static void List((string, string)[] rows, float column)
    {
        float left = ImGui.GetCursorPosX();
        foreach (var (key, does) in rows)
        {
            ImGui.TextUnformatted(key);
            ImGui.SameLine(left + column);
            Ui.Text(Ui.Grey, does);
        }
    }
}
