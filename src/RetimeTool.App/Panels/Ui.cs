using System.Numerics;
using ImGuiNET;

namespace RetimeTool.App.Panels;

/// <summary>
/// Small shared helpers so the panels stay about what they show, not about ImGui plumbing.
/// <para>
/// ImGui.NET hands the string of Text, TextColored, TextWrapped and SetTooltip to the native side as
/// a printf format, and names may have per cent signs in them ("Any%", "100%"): everything here draws
/// its string as it is, and the panels draw no text through those.
/// </para>
/// </summary>
public static class Ui
{
    // Colours for the light theme: each dark enough to read on the near-white background.
    public static Vector4 Green => new(0.10f, 0.52f, 0.18f, 1f);

    public static Vector4 Red => new(0.78f, 0.14f, 0.14f, 1f);

    public static Vector4 Yellow => new(0.66f, 0.42f, 0.00f, 1f);

    public static Vector4 Grey => new(0.42f, 0.42f, 0.46f, 1f);

    public static Vector4 Neutral => new(0.10f, 0.10f, 0.13f, 1f);

    /// <summary>Behind a button whose thing is on, with ordinary dark text on it.</summary>
    public static Vector4 On => new(0.62f, 0.73f, 0.90f, 1f);

    public static Vector4 Accent => new(0.18f, 0.40f, 0.72f, 1f);

    /// <summary>0xRRGGBB as ImGui's packed colour.</summary>
    public static uint Pack(int rgb, float alpha = 1) =>
        ImGui.ColorConvertFloat4ToU32(new Vector4((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, alpha));

    public static uint Pack(Vector4 colour) => ImGui.ColorConvertFloat4ToU32(colour);

    public static void Heading(string text)
    {
        Text(Accent, text);
        ImGui.Separator();
    }

    public static void Plain(string text) => Wrapped(Neutral, text);

    public static void Hint(string text) => Wrapped(Grey, text);

    public static void Warning(string text) => Wrapped(Yellow, text);

    public static void Error(string text) => Wrapped(Red, text);

    /// <summary>The explanation behind the thing just drawn, shown on hover.</summary>
    public static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled | ImGuiHoveredFlags.DelayShort)) SetTooltip(text);
    }

    public static void SetTooltip(string text)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 26f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    public static void Text(Vector4 colour, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private static void Wrapped(Vector4 colour, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>Text in the middle of the available width.</summary>
    public static void Centred(Vector4 colour, string text)
    {
        float free = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        if (free > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + free / 2);
        Text(colour, text);
    }

    /// <summary>The text cut to fit a width, with "..." where it was cut.</summary>
    public static string Elide(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        const string dots = "...";
        int length = text.Length;
        while (length > 0 && ImGui.CalcTextSize(text[..length] + dots).X > width) length--;
        return text[..length].TrimEnd() + dots;
    }

    /// <summary>
    /// A button with a picture from the system's icon font, or its word where there is no such font.
    /// The label is only its id, and tells it from the same button in another lane.
    /// </summary>
    public static bool IconButton(string id, string icon, string word, string tooltip, bool enabled = true, bool on = false)
    {
        if (on) ImGui.PushStyleColor(ImGuiCol.Button, On);
        ImGui.BeginDisabled(!enabled);
        bool pressed = ImGuiController.HasIcons
            ? ImGui.Button($"{icon}##{id}", new Vector2(IconWidth, 0))
            : ImGui.Button($"{word}##{id}");
        ImGui.EndDisabled();
        if (on) ImGui.PopStyleColor();
        Tooltip(tooltip);
        return pressed;
    }

    public const float IconWidth = 29f;

    /// <summary>
    /// A button that stands for the main thing to do. Switched off it is as grey as any other:
    /// pale letters on a pale blue could not be read.
    /// </summary>
    public static bool MainButton(string label, Vector2 size = default, bool enabled = true)
    {
        if (!enabled)
        {
            ImGui.BeginDisabled();
            ImGui.Button(label, size);
            ImGui.EndDisabled();
            return false;
        }

        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.20f, 0.44f, 0.78f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.26f, 0.52f, 0.88f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.16f, 0.37f, 0.68f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, 1, 1, 1));
        bool pressed = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return pressed;
    }

    /// <summary>
    /// Opens a modal in the middle of the window. True while it is open; the caller ends it with
    /// EndPopup. Esc closes it, but in a list or a text field it leaves that first.
    /// </summary>
    /// <param name="typing">For a dialog that begins in its text field: Esc closes it from there too.</param>
    public static bool BeginModal(string title, float width, bool typing = false)
    {
        if (!ImGui.IsPopupOpen(title)) ImGui.OpenPopup(title);
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.GetCenter(), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, viewport.WorkSize.Y - 20));
        bool open = true;
        if (!ImGui.BeginPopupModal(title, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings)) return false;
        bool list = ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId);
        if (list || (ImGui.GetIO().WantTextInput && !typing) || !ImGui.IsKeyPressed(ImGuiKey.Escape, false)) return true;
        ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
        return false;
    }

    /// <summary>A label in the left column of a form, with the control beside it as wide as there is room.</summary>
    public static void Row(string label, float labelWidth = 130, float? controlWidth = null)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine(labelWidth);
        ImGui.SetNextItemWidth(controlWidth ?? -1);
    }

    /// <summary>A drop-down over the values of an enum, or over any list.</summary>
    public static bool Combo<T>(string id, ref T value, IReadOnlyList<(T Value, string Text)> choices)
    {
        T current = value;
        string shown = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, current)).Text ?? "?";
        bool changed = false;
        if (ImGui.BeginCombo("##" + id, shown))
        {
            if (ImGui.IsKeyPressed(ImGuiKey.Escape, false)) ImGui.CloseCurrentPopup();
            foreach (var (choice, text) in choices)
            {
                bool selected = EqualityComparer<T>.Default.Equals(choice, value);
                if (ImGui.Selectable(text, selected))
                {
                    changed = !selected;
                    value = choice;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }
}

/// <summary>Characters of the system's icon font.</summary>
public static class Icons
{
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string First = "\uE892";
    public const string Last = "\uE893";
    public const string Back = "\uE76B";
    public const string Forward = "\uE76C";
    public const string Volume = "\uE767";
    public const string Mute = "\uE74F";
    public const string More = "\uE712";
    public const string Undo = "\uE7A7";
    public const string Redo = "\uE7A6";
    public const string Crop = "\uE7A8";
    public const string Cut = "\uE8C6";
    public const string Copy = "\uE8C8";
    public const string Down = "\uE70D";
    public const string Close = "\uE711";
}
