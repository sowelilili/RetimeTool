using System.Numerics;
using ImGuiNET;
using RetimeTool.Core.Playback;
using RetimeTool.Core.Timing;

namespace RetimeTool.App.Panels;

/// <summary>The comparison as it will be exported, put together by the export's own composer.</summary>
public sealed class ComparisonPanel : IDisposable
{
    private readonly YuvTexture _texture = new();

    /// <summary>Where in the window the picture was drawn last, for whoever looks at a screenshot.</summary>
    public static (Vector2 At, Vector2 Size) Picture { get; private set; }

    public void Draw(AppState state, ComparisonPlayer player)
    {
        player.Tick(_texture.Upload);

        var plan = player.Plan;
        float row = ImGui.GetFrameHeight();
        var room = ImGui.GetContentRegionAvail() - new Vector2(0, 2 * row + 2 * ImGui.GetStyle().ItemSpacing.Y);
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + room, Ui.Pack(0x15171C), 3);
        if (player.ShownFrame >= 0)
        {
            float scale = Math.Min(room.X / plan.Layout.Width, room.Y / plan.Layout.Height);
            var size = new Vector2(plan.Layout.Width, plan.Layout.Height) * scale;
            var at = origin + (room - size) / 2;
            Picture = (at, size);
            draw.AddImage(_texture.Texture, at, at + size);
            draw.AddRect(at - Vector2.One, at + size + Vector2.One, Ui.Pack(0x4A4E58));
            if (!player.IsExact)
            {
                // As in the lanes: a stand-in is said to be one.
                draw.AddRectFilled(at + new Vector2(8, 8), at + new Vector2(94, 30), Ui.Pack(0x000000, 0.6f), 4);
                draw.AddText(at + new Vector2(16, 11), Ui.Pack(0xFFD37A), "seeking...");
            }
        }

        if (player.Error is { } error) draw.AddText(origin + new Vector2(12, 12), Ui.Pack(0xFF9A8A), error);
        else if (player.ShownFrame < 0) draw.AddText(origin + room / 2 - new Vector2(30, 8), Ui.Pack(0x9AA0AC), "Drawing");
        if (ImGui.InvisibleButton("##grid", room)) Toggle(player);

        // The whole length, with a mark where each video finishes.
        var bar = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        ImGui.InvisibleButton("##bar", new Vector2(width, row));
        if (ImGui.IsItemActive())
        {
            long to = (long)((ImGui.GetIO().MousePos.X - bar.X) / width * (plan.TotalFrames - 1));
            to = Math.Clamp(to, 0, plan.TotalFrames - 1);
            if (to != player.Position) player.Seek(to);
        }

        float X(long frame) => bar.X + (float)((double)frame / Math.Max(1, plan.TotalFrames - 1) * width);
        draw.AddRectFilled(bar + new Vector2(0, row / 2 - 4), bar + new Vector2(width, row / 2 + 4), Ui.Pack(0xD5D8E0), 3);
        draw.AddRectFilled(bar + new Vector2(0, row / 2 - 4), new Vector2(X(player.Position), bar.Y + row / 2 + 4), Ui.Pack(0x7FA3DC), 3);
        foreach (var lane in plan.Lanes)
        {
            float x = Math.Min(X(lane.Schedule.EndFrame), bar.X + width - 2);
            draw.AddRectFilled(new Vector2(x - 2, bar.Y + 3), new Vector2(x + 2, bar.Y + row - 3), Ui.Pack(lane.Colour), 1);
        }

        draw.AddCircleFilled(new Vector2(X(player.Position), bar.Y + row / 2), 7, Ui.Pack(0x2E66B8));

        if (Ui.IconButton("start", Icons.First, "|<", "To the start (Home)")) player.Seek(0);
        ImGui.SameLine();
        if (ImGui.Button("-1")) Step(player, -1);
        ImGui.SameLine();
        if (Ui.IconButton("play", player.IsPlaying ? Icons.Pause : Icons.Play, player.IsPlaying ? "Pause" : "Play", "Play or pause (Space)")) Toggle(player);
        ImGui.SameLine();
        if (ImGui.Button("+1")) Step(player, 1);
        ImGui.SameLine(0, 14);
        ImGui.AlignTextToFramePadding();
        Ui.Text(Ui.Neutral, $"{TimeText.Format(player.Position / plan.Rate)} / {TimeText.Format(plan.Duration)}");
        ImGui.SameLine(0, 14);
        Ui.Text(Ui.Grey, $"frame {player.Position} of {plan.TotalFrames}, {TimeText.Rate(plan.Rate)} fps");

        ImGui.SameLine(ImGui.GetWindowWidth() - 262);
        if (ImGui.Button("Export options...", new Vector2(140, 0))) ExportDialog.Open(state);
        ImGui.SameLine();
        if (Ui.MainButton("Back (Esc)", new Vector2(-1, 0))) state.CloseComparison();
    }

    public static void Toggle(ComparisonPlayer player)
    {
        if (player.IsPlaying) player.Pause();
        else player.Play();
    }

    public static void Step(ComparisonPlayer player, long frames)
    {
        player.Pause();
        player.Seek(player.Position + frames);
    }

    public void Dispose() => _texture.Dispose();
}
