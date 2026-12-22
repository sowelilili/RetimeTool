using ImGuiNET;
using RetimeTool.Core.Import;
using RetimeTool.Core.Timing;

namespace RetimeTool.App.Panels;

/// <summary>A pasted link, the lane it is for, and optionally only a stretch of it.</summary>
public static class ImportDialog
{
    private static bool _open;
    private static int _lane;
    private static bool _append;
    private static string _link = string.Empty;
    private static bool _range;
    private static string _from = string.Empty;
    private static string _until = string.Empty;
    private static bool _confirmInstall;

    public static bool IsOpen => _open;

    public static void Open(int lane, bool append, string? link = null)
    {
        _open = true;
        _lane = lane;
        _append = append;
        _range = _confirmInstall = false;
        _from = _until = string.Empty;
        _link = link ?? string.Empty;
        if (link is null && ClipboardLink() is { } copied) _link = copied;
    }

    /// <summary>What is on the clipboard, if it is a link that can be imported.</summary>
    public static string? ClipboardLink()
    {
        string text = ImGui.GetClipboardText()?.Trim() ?? string.Empty;
        return text.Length < 2000 && VideoLink.Parse(text, out _) is null ? text : null;
    }

    public static void Draw(AppState state)
    {
        if (!_open) return;
        if (!Ui.BeginModal("Import from a link", 560))
        {
            _open = false;
            return;
        }

        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##link", "https://www.youtube.com/watch?v=...  or  https://clips.twitch.tv/...", ref _link, 2000);
        string? refusal = VideoLink.Parse(_link, out var link);
        if (link is null) Ui.Hint(_link.Trim().Length == 0 ? "YouTube videos and Shorts, Twitch videos, highlights and clips." : refusal!);
        else Ui.Text(Ui.Green, (link.Site == VideoSite.YouTube ? "YouTube video" : link.Site == VideoSite.TwitchClip ? "Twitch clip" : "Twitch video") + (link.Start is { } t ? $", opening at {TimeText.Format(t, 0)}" : string.Empty));

        ImGui.Spacing();
        ImGui.Checkbox("Only a part of it", ref _range);
        Ui.Tooltip("A long stream does not have to be fetched whole. Five seconds more are fetched on either side, so that the frames you cut on are whole ones.");
        Rational? from = null, until = null;
        bool rangeOk = true;
        if (_range)
        {
            ImGui.SameLine(170);
            ImGui.SetNextItemWidth(120);
            ImGui.InputTextWithHint("##from", "from 1:02:00", ref _from, 30);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120);
            ImGui.InputTextWithHint("##until", "to 1:04:30", ref _until, 30);
            rangeOk = Read(_from, ref from) & Read(_until, ref until) && (from is not null || until is not null) && (until is null || until > (from ?? Rational.Zero));
            if (!rangeOk) Ui.Hint("Times like 90, 1:30 or 1:02:03; one of them may be left empty.");
        }

        var lanes = Enumerable.Range(0, Core.Model.Lane.Count)
            .Select(i => (i, $"Place {i + 1}" + (state.Lanes[i].IsUsed ? $" ({Core.Export.RenderPlan.Name(state.Session[i], i)})" : string.Empty))).ToList();
        Ui.Row("Into", 170, 240);
        Ui.Combo("lane", ref _lane, lanes);
        bool filled = !state.Session[_lane].IsEmpty;
        if (filled)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton("Append", _append)) _append = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("Replace", !_append)) _append = false;
        }

        ImGui.Spacing();
        string? ytDlp = state.FindYtDlp();
        if (ytDlp is null) DrawInstall(state);
        else Ui.Hint($"Saved to {state.Settings.Downloads}");

        ImGui.Spacing();
        ImGui.BeginDisabled(link is null || !rangeOk || ytDlp is null);
        if (Ui.MainButton("Import", new(110, 0)))
        {
            state.StartImport(_lane, new DownloadRequest(link!, from, until), _append && filled);
            state.Focus = _lane;
            _open = false;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new(110, 0))) _open = false;
        if (!_open) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    /// <summary>Asks before anything is fetched, says what and from where, and shows how far it is.</summary>
    public static void DrawInstall(AppState state)
    {
        if (state.InstallProgress is { } progress)
        {
            ImGui.ProgressBar((float)progress, new(-1, 0), "Downloading yt-dlp");
            return;
        }

        Ui.Warning("yt-dlp, the program that fetches videos, was not found.");
        if (!_confirmInstall)
        {
            if (ImGui.Button("Download yt-dlp...")) _confirmInstall = true;
            return;
        }

        Ui.Hint($"This downloads yt-dlp.exe (about 20 MB) from {YtDlpInstaller.ReleaseUrl} into {state.DataFolder}, and keeps it only if it matches the checksum published with it.");
        if (Ui.MainButton("Download it"))
        {
            _confirmInstall = false;
            state.InstallYtDlp();
        }

        ImGui.SameLine();
        if (ImGui.Button("Not now")) _confirmInstall = false;
    }

    private static bool Read(string text, ref Rational? value)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeText.TryParse(text, out var time)) return false;
        value = time;
        return true;
    }
}
