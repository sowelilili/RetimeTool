using System.Numerics;
using ImGuiNET;
using RetimeGrid.Core.Export;
using RetimeGrid.Core.Model;

namespace RetimeGrid.App.Panels;

/// <summary>
/// The crop mode of a lane: a frame of the export cell's shape stands still in the middle, and the
/// picture is moved and zoomed under it. What is inside the frame is what the cell will show.
/// </summary>
public static class CropView
{
    /// <summary>How much of the picture area the frame takes, so that what is cut off can be seen around it.</summary>
    private const float FrameShare = 0.72f;

    private static double _lastTurn;

    public static void Draw(AppState state, LaneView view, Vector2 size)
    {
        var origin = ImGui.GetCursorScreenPos();
        var after = ImGui.GetCursorPos() + new Vector2(0, size.Y + ImGui.GetStyle().ItemSpacing.Y);
        ImGui.SetNextItemAllowOverlap();
        ImGui.InvisibleButton("##crop", size);
        bool hovered = ImGui.IsItemHovered(), active = ImGui.IsItemActive(), pressed = ImGui.IsItemActivated();

        var frame = LanePanel.FitCell(state, view, size * FrameShare);
        var corner = origin + (size - frame) / 2 - new Vector2(0, size.Y * 0.04f);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(origin, origin + size, true);
        draw.AddRectFilled(origin, origin + size, Ui.Pack(0x15171C));

        if (view.HasPicture)
        {
            var source = view.Timeline!.Locate(view.Place).Piece.Source;
            double height = view.Texture.Height, width = view.Texture.Width * source.PixelAspect;
            var picture = PicturePlacement.Clamp(width, height, frame.X, frame.Y, view.Lane.Picture);

            // The whole picture at the size it has in the frame, with its middle point in the middle.
            double scale = Math.Min(frame.X / width, frame.Y / height) * picture.Zoom;
            var shown = new Vector2((float)(width * scale), (float)(height * scale));
            var at = corner + frame / 2 - new Vector2((float)picture.CenterX * shown.X, (float)picture.CenterY * shown.Y);
            draw.AddImage(view.Texture.Texture, at, at + shown);

            if (active && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0) && ImGui.GetIO().MouseDelta != Vector2.Zero)
            {
                var moved = ImGui.GetIO().MouseDelta;
                Apply(picture with { CenterX = picture.CenterX - moved.X / shown.X, CenterY = picture.CenterY - moved.Y / shown.Y });
            }

            float wheel = ImGui.GetIO().MouseWheel;
            if (hovered && wheel != 0)
            {
                // The point of the picture under the cursor stays under it.
                double zoom = Math.Clamp(picture.Zoom * Math.Pow(1.1, wheel), 1, PictureTransform.MaxZoom);
                var cursor = ImGui.GetIO().MousePos;
                double x = (cursor.X - at.X) / shown.X, y = (cursor.Y - at.Y) / shown.Y, ratio = picture.Zoom / zoom;
                Apply(new PictureTransform(zoom, x + (picture.CenterX - x) * ratio, y + (picture.CenterY - y) * ratio));
            }

            void Apply(PictureTransform next)
            {
                next = PicturePlacement.Clamp(width, height, frame.X, frame.Y, next);
                state.Session.Apply(view.Index, view.Lane with { Picture = next }, "crop");
            }
        }

        // What falls outside is dimmed, not hidden.
        uint shade = Ui.Pack(0x0B0C10, 0.68f);
        draw.AddRectFilled(origin, new Vector2(origin.X + size.X, corner.Y), shade);
        draw.AddRectFilled(new Vector2(origin.X, corner.Y + frame.Y), origin + size, shade);
        draw.AddRectFilled(new Vector2(origin.X, corner.Y), new Vector2(corner.X, corner.Y + frame.Y), shade);
        draw.AddRectFilled(new Vector2(corner.X + frame.X, corner.Y), new Vector2(origin.X + size.X, corner.Y + frame.Y), shade);
        draw.AddRect(corner - Vector2.One, corner + frame + Vector2.One, Ui.Pack(0xFFFFFF), 0, 0, 2);
        for (int i = 1; i < 3; i++)
        {
            draw.AddLine(corner + new Vector2(frame.X * i / 3, 0), corner + new Vector2(frame.X * i / 3, frame.Y), Ui.Pack(0xFFFFFF, 0.25f));
            draw.AddLine(corner + new Vector2(0, frame.Y * i / 3), corner + new Vector2(frame.X, frame.Y * i / 3), Ui.Pack(0xFFFFFF, 0.25f));
        }

        draw.PopClipRect();
        if (active || hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);

        // One drag is one step of undo, and so is one run of wheel turns.
        if (hovered && ImGui.GetIO().MouseWheel != 0) _lastTurn = ImGui.GetTime();
        if (pressed || (!active && ImGui.GetTime() - _lastTurn > 0.8)) state.Session.EndMerge(view.Index);

        string hint = $"Drag to move, wheel to zoom ({view.Lane.Picture.Zoom:0.0}x)";
        float hintWidth = ImGui.CalcTextSize(hint).X, row = ImGui.GetFrameHeight();
        float total = hintWidth + 12 + 60 + 6 + 60;
        var bar = origin + new Vector2((size.X - total) / 2, size.Y - row - 5);
        draw.AddText(bar + new Vector2(0, 4), Ui.Pack(0xE8EAF0), hint);
        ImGui.SetCursorScreenPos(bar + new Vector2(hintWidth + 12, 0));
        if (ImGui.Button("Reset", new Vector2(60, 0))) state.Session.Apply(view.Index, view.Lane with { Picture = PictureTransform.Whole });
        ImGui.SameLine(0, 6);
        if (Ui.MainButton("Done", new Vector2(60, 0))) view.Cropping = false;
        Ui.Tooltip("Enter or Esc");
        ImGui.SetCursorPos(after);
    }
}
