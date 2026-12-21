using System.ComponentModel;
using System.Diagnostics;

namespace RetimeGrid.App;

/// <summary>Hands finished exports to the system: the default player, or their folder.</summary>
public static class Shell
{
    /// <summary>Null when it opened, else why not.</summary>
    public static string? OpenVideo(string path)
    {
        if (!File.Exists(path) || !Core.Model.DropPlan.IsVideo(path)) return "The file is not there any more";
        return Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static string? ShowInFolder(string path)
    {
        if (!File.Exists(path)) return "The file is not there any more";

        // Explorer takes its own kind of command line: one argument with quotes inside it.
        return Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
    }

    private static string? Start(ProcessStartInfo start)
    {
        try
        {
            using var process = Process.Start(start);
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return $"Could not open it: {ex.Message}";
        }
    }
}
