using System.Text;

namespace RetimeGrid.Core;

/// <summary>
/// Whole-file text writes that leave either the old file or the new one on disk, never a cut one:
/// the text goes to a temporary file beside the target, which is then moved over it.
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);

        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The error that got here is the one to report.
            }

            throw;
        }
    }
}
