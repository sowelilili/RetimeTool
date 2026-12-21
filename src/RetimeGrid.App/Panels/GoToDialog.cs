using ImGuiNET;
using RetimeGrid.Core.Timing;

namespace RetimeGrid.App.Panels;

/// <summary>Moves the playhead to a typed time or frame number of the file it is in.</summary>
public static class GoToDialog
{
    private static int? _lane;
    private static string _text = string.Empty;
    private static bool _frame;

    public static bool IsOpen => _lane is not null;

    public static void Open(int lane)
    {
        _lane = lane;
        _text = string.Empty;
    }

    public static void Draw(AppState state)
    {
        if (_lane is not { } lane) return;
        if (!Ui.BeginModal("Go to", 330))
        {
            _lane = null;
            return;
        }

        if (ImGui.RadioButton("Time", !_frame)) _frame = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("Frame", _frame)) _frame = true;
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        bool entered = ImGui.InputTextWithHint("##where", _frame ? "3192" : "1:23.456", ref _text, 40, ImGuiInputTextFlags.EnterReturnsTrue);

        var view = state.Lanes[lane];
        var piece = view.Timeline?.Locate(view.Place).Piece;
        int? to = null;
        if (piece is not null)
        {
            if (_frame && int.TryParse(_text, out int number) && number >= 0) to = piece.FirstFrame + Math.Min(number, piece.Source.FrameCount);
            else if (!_frame && TimeText.TryParse(_text, out var time)) to = piece.FirstFrame + (time >= piece.Source.Duration ? piece.Source.FrameCount : piece.Source.FrameAtTime(time));
        }

        ImGui.BeginDisabled(to is null);
        if ((Ui.MainButton("Go", new(90, 0)) || entered) && to is { } place)
        {
            view.Go(place);
            _lane = null;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new(90, 0))) _lane = null;
        if (_lane is null) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
}
