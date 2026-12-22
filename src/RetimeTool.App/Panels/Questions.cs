using System.Numerics;
using ImGuiNET;
using RetimeTool.Core.Export;

namespace RetimeTool.App.Panels;

/// <summary>The two things the app has to ask before it does what it was told.</summary>
public static class Questions
{
    public static bool IsOpen(AppState state) => state.DropQuestion is not null || state.AfterUnsaved is not null;

    public static void Draw(AppState state)
    {
        if (state.DropQuestion is { } question) DrawDrop(state, question.Lane, question.Files);
        else if (state.AfterUnsaved is { } next) DrawUnsaved(state, next);
    }

    private static void DrawDrop(AppState state, int lane, IReadOnlyList<string> files)
    {
        bool open = Ui.BeginModal("Replace or append?", 470);
        bool done = !open;
        if (open)
        {
            string what = files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} videos";
            Ui.Hint($"{RenderPlan.Name(state.Session[lane], lane)} already has a video. What should happen with {what}?");
            ImGui.Spacing();
            if (Ui.MainButton("Append", new Vector2(110, 0)))
            {
                foreach (string file in files) state.AddFile(lane, file, append: true);
                done = true;
            }

            Ui.Tooltip("Plays after what is there, as one run: for a recording in several files");
            ImGui.SameLine();
            if (ImGui.Button("Replace", new Vector2(110, 0)))
            {
                for (int i = 0; i < files.Count; i++) state.AddFile(lane, files[i], append: i > 0);
                done = true;
            }

            ImGui.SameLine();
            if (state.FirstEmpty is { } empty)
            {
                if (ImGui.Button("Beside it", new Vector2(110, 0)))
                {
                    state.AddFile(empty.Index, files[0], append: false);
                    state.Focus = empty.Index;
                    done = true;
                }

                Ui.Tooltip("Goes into the next empty place, to be compared with it");
                ImGui.SameLine();
            }

            if (ImGui.Button("Cancel", new Vector2(80, 0))) done = true;
            if (done) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        if (done) state.DropQuestion = null;
    }

    private static void DrawUnsaved(AppState state, Action next)
    {
        bool open = Ui.BeginModal("Save the changes?", 400);
        bool done = !open;
        if (open)
        {
            Ui.Hint($"{state.Title} has changes that are not saved in a project file.");
            ImGui.Spacing();
            if (Ui.MainButton("Save", new Vector2(110, 0)))
            {
                state.Save(next);
                done = true;
            }

            ImGui.SameLine();
            if (ImGui.Button("Don't save", new Vector2(110, 0)))
            {
                next();
                done = true;
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel", new Vector2(110, 0))) done = true;
            if (done) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        if (done && state.AfterUnsaved == next) state.AfterUnsaved = null;
    }
}
