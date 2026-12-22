using ImGuiNET;
using RetimeTool.Core;
using RetimeTool.Core.Export;

namespace RetimeTool.App.Panels;

public static class SettingsDialog
{
    private static bool _open;
    private static string _ffmpeg = string.Empty;
    private static string _ytDlp = string.Empty;
    private static string _downloads = string.Empty;
    private static bool _hardware;
    private static bool _confirmUpdate;

    public static bool IsOpen => _open;

    public static void Open(AppState state)
    {
        _open = true;
        _confirmUpdate = false;
        _ffmpeg = state.Settings.FfmpegPath;
        _ytDlp = state.Settings.YtDlpPath;
        _downloads = state.Settings.DownloadFolder;
        _hardware = state.Settings.HardwareDecoding;
    }

    public static void Draw(AppState state)
    {
        if (!_open) return;
        if (!Ui.BeginModal("Settings", 640))
        {
            _open = false;
            return;
        }

        Ui.Heading("Programs");
        Ui.Row("ffmpeg.exe");
        ImGui.InputTextWithHint("##ffmpeg", "found by itself", ref _ffmpeg, 1000);
        Found(Encoders.FindFfmpeg(Clean(_ffmpeg)), "Not found. Exports need it.");
        Ui.Row("yt-dlp.exe");
        ImGui.InputTextWithHint("##ytdlp", "found by itself", ref _ytDlp, 1000);
        string? found = Core.Import.YtDlpInstaller.Find(Clean(_ytDlp), state.DataFolder);
        if (found is null) ImportDialog.DrawInstall(state);
        else
        {
            Found(found, string.Empty);
            DrawUpdate(state);
        }

        ImGui.Spacing();
        Ui.Heading("Folders");
        Ui.Row("Downloads");
        ImGui.InputTextWithHint("##downloads", AppSettings.DefaultDownloadFolder, ref _downloads, 1000);

        ImGui.Spacing();
        Ui.Heading("Decoding");
        ImGui.Checkbox("Use the graphics card", ref _hardware);
        Ui.Hint("Turn this off if pictures are wrong or missing; the processor decodes the same frames.");

        ImGui.Spacing();
        ImGui.Spacing();
        if (Ui.MainButton("Save", new(110, 0)))
        {
            var settings = state.Settings;
            settings.FfmpegPath = Clean(_ffmpeg);
            settings.YtDlpPath = Clean(_ytDlp);
            settings.DownloadFolder = Clean(_downloads);
            if (settings.HardwareDecoding != _hardware)
            {
                settings.HardwareDecoding = _hardware;
                foreach (var lane in state.Lanes) lane.ResetDecoders();
            }

            if (settings.Save(state.DataFolder) is { } error) state.Toast(NoticeKind.Error, $"The settings could not be saved: {error}");
            _open = false;
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new(110, 0))) _open = false;
        if (!_open) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private static void DrawUpdate(AppState state)
    {
        ImGui.SetCursorPosX(130);
        if (state.InstallProgress is { } progress)
        {
            ImGui.ProgressBar((float)progress, new(-1, 0), "Downloading yt-dlp");
        }
        else if (!_confirmUpdate)
        {
            if (ImGui.Button("Update yt-dlp...")) _confirmUpdate = true;
            Ui.Tooltip("Sites change, and an old yt-dlp stops working with them");
        }
        else
        {
            if (Ui.MainButton("Download the latest"))
            {
                _confirmUpdate = false;
                _ytDlp = string.Empty;
                state.InstallYtDlp();
            }

            ImGui.SameLine();
            if (ImGui.Button("Not now")) _confirmUpdate = false;
            Ui.Hint($"From {Core.Import.YtDlpInstaller.ReleaseUrl} into {state.DataFolder}, checked against its published checksum. A copy installed another way is left as it is.");
        }
    }

    private static void Found(string? path, string missing)
    {
        ImGui.SetCursorPosX(130);
        if (path is null) Ui.Error(missing);
        else Ui.Hint(path);
    }

    /// <summary>A path as Explorer's "Copy as path" gives it, without its quotes.</summary>
    private static string Clean(string path) => path.Trim().Trim('"').Trim();
}
