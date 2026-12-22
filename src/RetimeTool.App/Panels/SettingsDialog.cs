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
    private static int _decimals;
    private static bool _confirmUpdate;

    private const float BrowseWidth = 80, OpenWidth = 100;

    /// <summary>The choices for the decimals of times, here and in the export dialog.</summary>
    public static readonly (int, string)[] Decimals = [(1, "0.0"), (2, "0.00"), (3, "0.000")];

    public static bool IsOpen => _open;

    public static void Open(AppState state)
    {
        _open = true;
        _confirmUpdate = false;
        _ffmpeg = state.Settings.FfmpegPath;
        _ytDlp = state.Settings.YtDlpPath;
        _downloads = state.Settings.DownloadFolder;
        _hardware = state.Settings.HardwareDecoding;
        _decimals = state.Settings.Decimals;
    }

    public static void Draw(AppState state)
    {
        if (!_open) return;
        if (!Ui.BeginModal("Settings", 640))
        {
            _open = false;
            return;
        }

        Ui.Heading("Times");
        Ui.Row("Decimals", 130, 100);
        Ui.Combo("decimals", ref _decimals, Decimals);
        Ui.Hint("Times are cut off, not rounded. A copied retime always has milliseconds.");

        ImGui.Spacing();
        Ui.Heading("Folders");
        Ui.Row("Downloads", 130, -Beside(OpenWidth));
        ImGui.InputTextWithHint("##downloads", AppSettings.DefaultDownloadFolder, ref _downloads, 1000);
        ImGui.SameLine();
        string downloads = Clean(_downloads) is { Length: > 0 } typed ? typed : AppSettings.DefaultDownloadFolder;
        if (ImGui.Button("Open folder", new(OpenWidth, 0)) && Shell.OpenFolder(downloads) is { } problem) state.Toast(NoticeKind.Error, problem);

        ImGui.Spacing();
        Ui.Heading("Video decoding");
        ImGui.Checkbox("Use the GPU", ref _hardware);
        Ui.Hint("Turn this off if videos look wrong or stay black. It doesn't change any times.");

        ImGui.Spacing();
        Ui.Heading("Programs");
        Program(state, "ffmpeg.exe", _ffmpeg, chosen => _ffmpeg = chosen);
        Found(Encoders.FindFfmpeg(Clean(_ffmpeg)), "Not found. Exporting needs it.");
        Program(state, "yt-dlp.exe", _ytDlp, chosen => _ytDlp = chosen);
        string? found = Core.Import.YtDlpInstaller.Find(Clean(_ytDlp), state.DataFolder);
        if (found is null) ImportDialog.DrawInstall(state);
        else
        {
            Found(found, string.Empty);
            DrawUpdate(state);
        }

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

            state.SetDecimals(_decimals);
            if (settings.Save(state.DataFolder) is { } error) state.Toast(NoticeKind.Error, $"Couldn't save the settings: {error}");
            _open = false;
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new(110, 0))) _open = false;
        if (!_open) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    /// <summary>The room a button beside a field takes from it.</summary>
    private static float Beside(float button) => button + ImGui.GetStyle().ItemSpacing.X;

    /// <summary>The path of a program: typed, or picked from its folder.</summary>
    private static void Program(AppState state, string name, string path, Action<string> chosen)
    {
        ImGui.PushID(name);
        Ui.Row(name, 130, -Beside(BrowseWidth));
        if (ImGui.InputTextWithHint("##path", "Auto", ref path, 1000)) chosen(path);
        ImGui.SameLine();
        if (ImGui.Button("Browse...", new(BrowseWidth, 0)))
        {
            state.Ask(FileDialog.OpenAsync($"Locate {name}", FileDialog.Programs, Path.GetDirectoryName(Clean(path)), several: false), files => chosen(files[0]));
        }

        ImGui.PopID();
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
            Ui.Tooltip("If links stop working, an update usually fixes it");
        }
        else
        {
            if (Ui.MainButton("Download latest version"))
            {
                _confirmUpdate = false;
                _ytDlp = string.Empty;
                state.InstallYtDlp();
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel")) _confirmUpdate = false;
            Ui.Hint($"From {Core.Import.YtDlpInstaller.ReleaseUrl} to {state.DataFolder}, checked against the published checksum. A yt-dlp you installed yourself isn't changed.");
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
