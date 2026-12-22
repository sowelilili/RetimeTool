using System.Numerics;
using ImGuiNET;
using RetimeTool.Core.Model;

namespace RetimeTool.App.Panels;

/// <summary>What the crop box is held to: nothing, the shape of the lane's cell, or a usual ratio.</summary>
public enum CropShape { Free, Cell, Wide, Classic, Square }

/// <summary>
/// The crop mode of a lane: the whole picture stands still and a box is drawn on it. What is inside
/// the box is what the cell will show. The arithmetic is <see cref="CropEdit"/>'s.
/// </summary>
public static class CropView
{
    /// <summary>Room around the picture, so that a handle on its border can still be taken hold of.</summary>
    private const float Margin = 13;

    /// <summary>How near to a corner or an edge a press takes hold of it, in points of the screen.</summary>
    private const float Reach = 13;

    /// <summary>How near to the picture's border an edge jumps onto it.</summary>
    private const float SnapReach = 6;

    /// <summary>A pause this long between wheel turns or nudges begins a new step of undo.</summary>
    private const double Pause = 0.8;

    private static readonly (CropShape, string)[] Shapes =
    [
        (CropShape.Free, "Free"), (CropShape.Cell, "Fill"), (CropShape.Wide, "16:9"), (CropShape.Classic, "4:3"), (CropShape.Square, "1:1"),
    ];

    private readonly record struct Grip(int X, int Y);

    // One mouse, so one drag: the handle ((0, 0) is the inside), the box it began with, and where in
    // source pixels the pointer was against what it took hold of.
    private static Grip? _grip;
    private static CropBox _start = CropBox.Whole;
    private static Vector2 _offset;
    private static double _lastChange;

    public static void Draw(AppState state, LaneView view, Vector2 size)
    {
        var origin = ImGui.GetCursorScreenPos();
        var after = ImGui.GetCursorPos() + new Vector2(0, size.Y + ImGui.GetStyle().ItemSpacing.Y);
        float row = ImGui.GetFrameHeight();
        var room = new Vector2(size.X, size.Y - row - 6);
        ImGui.InvisibleButton("##crop", room);
        bool hovered = ImGui.IsItemHovered(), active = ImGui.IsItemActive(), pressed = ImGui.IsItemActivated();

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, Ui.Pack(0x15171C), 3);
        string measure = string.Empty;
        if (view.HasPicture)
        {
            var source = view.Timeline!.Locate(view.Place).Piece.Source;
            double aspect = view.Texture.Width * source.PixelAspect / view.Texture.Height;
            var space = room - new Vector2(2 * Margin, 2 * Margin);
            float height = (float)Math.Min(space.Y, space.X / aspect);
            var shown = new Vector2((float)(height * aspect), height);
            var at = origin + (room - shown) / 2;
            draw.AddImage(view.Texture.Texture, at, at + shown);

            var scale = shown / new Vector2(view.Texture.Width, view.Texture.Height);
            Gestures(state, view, at, scale, hovered, active, pressed);
            DrawBox(draw, view.Lane.Crop, at, shown);
            var (w, h) = view.Lane.Crop.SizeIn(view.Texture.Width, view.Texture.Height);
            measure = $"{w} x {h}";
        }

        DrawBar(state, view, origin + new Vector2(0, size.Y - row - 4), size.X, measure);
        ImGui.SetCursorPos(after);
    }

    private static void Gestures(AppState state, LaneView view, Vector2 at, Vector2 scale, bool hovered, bool active, bool pressed)
    {
        var io = ImGui.GetIO();
        var edit = Edit(view);
        var pointer = (io.MousePos - at) / scale;
        var (left, top, right, bottom) = edit.Pixels(view.Lane.Crop);
        var min = at + new Vector2((float)left, (float)top) * scale;
        var max = at + new Vector2((float)right, (float)bottom) * scale;

        if (pressed)
        {
            state.Focus = view.Index;
            state.Session.EndMerge(view.Index);
            _grip = Under(io.MousePos, min, max);
            _start = view.Lane.Crop;
            if (_grip is { } taken)
            {
                _offset = pointer - new Vector2((float)(taken.X < 0 ? left : right), (float)(taken.Y < 0 ? top : bottom));
                if (taken == default) _offset = pointer;
            }
        }

        if (!active) _grip = null;
        if (_grip is { } grip)
        {
            SetCursor(grip);
            double snap = SnapReach / scale.Y;
            var to = pointer - _offset;
            if (ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0) && io.MouseDelta != Vector2.Zero)
            {
                Apply(state, view, grip == default
                    ? edit.Move(_start, to.X, to.Y, snap)
                    : edit.Resize(_start, grip.X, grip.Y, to.X, to.Y, Ratio(state, view) ?? (io.KeyShift && grip.X != 0 && grip.Y != 0 ? RatioOf(edit, _start) : null), snap), "crop drag");
            }
        }
        else if (hovered && Under(io.MousePos, min, max) is { } near)
        {
            SetCursor(near);
        }

        // Shift turns the wheel sideways on some systems; both ways mean the same here.
        float wheel = io.MouseWheel != 0 ? io.MouseWheel : io.MouseWheelH;
        if (hovered && !active && wheel != 0)
        {
            Run(state, view);
            Apply(state, view, edit.Zoom(view.Lane.Crop, Math.Pow(1.1, wheel), pointer.X, pointer.Y, Ratio(state, view)), "crop wheel");
        }
    }

    /// <summary>Moves the box with the arrow keys, by pixels of the source.</summary>
    public static void Nudge(AppState state, LaneView view, int x, int y)
    {
        Run(state, view);
        Apply(state, view, Edit(view).Move(view.Lane.Crop, x, y), "crop nudge");
    }

    private static CropEdit Edit(LaneView view) => new(view.Texture.Width, view.Texture.Height);

    private static void Apply(AppState state, LaneView view, CropBox box, string gesture) =>
        state.Session.Apply(view.Index, view.Lane with { Crop = box }, gesture);

    /// <summary>One run of wheel turns or of nudges is one step of undo.</summary>
    private static void Run(AppState state, LaneView view)
    {
        if (ImGui.GetTime() - _lastChange > Pause) state.Session.EndMerge(view.Index);
        _lastChange = ImGui.GetTime();
    }

    private static double RatioOf(CropEdit edit, CropBox box)
    {
        var (left, top, right, bottom) = edit.Pixels(box);
        return (right - left) / Math.Max(1, bottom - top);
    }

    /// <summary>The chosen shape as width over height in source pixels, which need not be square ones.</summary>
    private static double? Ratio(AppState state, LaneView view)
    {
        double? seen = view.Shape switch
        {
            CropShape.Cell => state.CellOf(view.Index) is var cell ? (double)cell.Width / cell.Height : null,
            CropShape.Wide => 16.0 / 9,
            CropShape.Classic => 4.0 / 3,
            CropShape.Square => 1,
            _ => null,
        };
        return seen / view.Timeline!.Locate(view.Place).Piece.Source.PixelAspect;
    }

    /// <summary>What a press here would take hold of: a corner before a side before the inside, or nothing.</summary>
    private static Grip? Under(Vector2 point, Vector2 min, Vector2 max)
    {
        // A small box keeps a middle to move it by: inwards the handles reach a quarter of it at most.
        int x = Side(point.X, min.X, max.X), y = Side(point.Y, min.Y, max.Y);
        if (x == 2 || y == 2) return null;
        return new Grip(x, y);

        static int Side(float at, float low, float high)
        {
            float inner = Math.Min(Reach, (high - low) / 4);
            if (at < low - Reach || at > high + Reach) return 2;
            return at < low + inner ? -1 : at > high - inner ? 1 : 0;
        }
    }

    private static void SetCursor(Grip grip) => ImGui.SetMouseCursor((grip.X, grip.Y) switch
    {
        (0, 0) => ImGuiMouseCursor.ResizeAll,
        (0, _) => ImGuiMouseCursor.ResizeNS,
        (_, 0) => ImGuiMouseCursor.ResizeEW,
        var (x, y) => x == y ? ImGuiMouseCursor.ResizeNWSE : ImGuiMouseCursor.ResizeNESW,
    });

    private static void DrawBox(ImDrawListPtr draw, CropBox box, Vector2 at, Vector2 shown)
    {
        var min = at + new Vector2((float)box.Left, (float)box.Top) * shown;
        var max = at + new Vector2((float)box.Right, (float)box.Bottom) * shown;
        var end = at + shown;

        // What falls outside is dimmed, not hidden.
        uint shade = Ui.Pack(0x0B0C10, 0.68f);
        draw.AddRectFilled(at, new Vector2(end.X, min.Y), shade);
        draw.AddRectFilled(new Vector2(at.X, max.Y), end, shade);
        draw.AddRectFilled(new Vector2(at.X, min.Y), new Vector2(min.X, max.Y), shade);
        draw.AddRectFilled(new Vector2(max.X, min.Y), new Vector2(end.X, max.Y), shade);

        var size = max - min;
        for (int i = 1; i < 3; i++)
        {
            draw.AddLine(min + new Vector2(size.X * i / 3, 0), min + new Vector2(size.X * i / 3, size.Y), Ui.Pack(0xFFFFFF, 0.25f));
            draw.AddLine(min + new Vector2(0, size.Y * i / 3), min + new Vector2(size.X, size.Y * i / 3), Ui.Pack(0xFFFFFF, 0.25f));
        }

        // Dark around white, to be seen on a white picture too.
        draw.AddRect(min - new Vector2(2), max + new Vector2(2), Ui.Pack(0x000000, 0.6f));
        draw.AddRect(min - Vector2.One, max + Vector2.One, Ui.Pack(0xFFFFFF), 0, 0, 1.5f);
        for (int x = 0; x <= 2; x++)
        {
            for (int y = 0; y <= 2; y++)
            {
                if ((x == 1 && size.X < 40) || (y == 1 && size.Y < 40) || (x, y) == (1, 1)) continue;
                var middle = min + size * new Vector2(x, y) / 2;
                float half = x != 1 && y != 1 ? 5 : 4;
                draw.AddRectFilled(middle - new Vector2(half + 1), middle + new Vector2(half + 1), Ui.Pack(0x000000, 0.7f));
                draw.AddRectFilled(middle - new Vector2(half), middle + new Vector2(half), Ui.Pack(0xFFFFFF));
            }
        }
    }

    private static void DrawBar(AppState state, LaneView view, Vector2 at, float width, string measure)
    {
        const float combo = 74, button = 52, gap = 6, margin = 12;
        const string help = "Drag the box or its edges. Wheel: resize. Arrow keys: 1 pixel (Shift: 10).";
        float text = ImGui.CalcTextSize("0000 x 0000").X;
        float controls = text + 10 + combo + gap + button + gap + button;
        float x = at.X + (width - controls) / 2;

        // The help stands to the left where there is room; the controls make way for it a little.
        float words = ImGui.CalcTextSize(help).X;
        if (width > words + controls + 4 * margin)
        {
            x = Math.Max(x, at.X + words + 3 * margin);
            ImGui.GetWindowDrawList().AddText(new Vector2(at.X + margin, at.Y + 4), Ui.Pack(0x9AA0AC), help);
        }

        ImGui.GetWindowDrawList().AddText(new Vector2(x, at.Y + 4), Ui.Pack(0xE8EAF0), measure);

        ImGui.SetCursorScreenPos(new Vector2(x + text + 10, at.Y));
        ImGui.SetNextItemWidth(combo);
        var shape = view.Shape;
        if (Ui.Combo("shape", ref shape, Shapes))
        {
            view.Shape = shape;
            if (view.HasPicture && Ratio(state, view) is { } ratio)
            {
                state.Session.EndMerge(view.Index);
                state.Session.Apply(view.Index, view.Lane with { Crop = Edit(view).Reshape(view.Lane.Crop, ratio) });
            }
        }

        Ui.Tooltip("Shape of the crop box.\nFree: any shape. Hold Shift on a corner to keep the current one.\nFill: same shape as its spot in the comparison, so there are no black bars.");
        ImGui.SameLine(0, gap);
        if (ImGui.Button("Reset", new Vector2(button, 0)))
        {
            view.Shape = CropShape.Free;
            state.Session.Apply(view.Index, view.Lane with { Crop = CropBox.Whole });
        }

        ImGui.SameLine(0, gap);
        if (Ui.MainButton("Done", new Vector2(button, 0))) view.Cropping = false;
        Ui.Tooltip("Drag the box or its edges. The wheel resizes it, arrow keys move it by 1 pixel (Shift: 10).\nEnter or Esc when done.");
    }
}
