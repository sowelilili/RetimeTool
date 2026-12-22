using System.ComponentModel;
using System.Diagnostics;

namespace RetimeTool.App;

/// <summary>Hands finished exports to the system: the default player, or their folder.</summary>
public static class Shell
{
    /// <summary>Null when it opened, else why not.</summary>
    public static string? OpenVideo(string path)
    {
        if (!File.Exists(path) || !Core.Model.DropPlan.IsVideo(path)) return "The file isn't there any more";
        return Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static string? ShowInFolder(string path)
    {
        if (!File.Exists(path)) return "The file isn't there any more";

        // Explorer takes its own kind of command line: one argument with quotes inside it.
        return Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
    }

    /// <summary>A folder that downloads go to; it is only made with the first of them.</summary>
    public static string? OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return "This folder doesn't exist yet. The first download creates it.";
        return Start(new ProcessStartInfo(path) { UseShellExecute = true });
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
            return $"Couldn't open it: {ex.Message}";
        }
    }
}
