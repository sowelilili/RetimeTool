using System.Security.Cryptography;
using RetimeTool.Core.Media;

namespace RetimeTool.Core.Import;

/// <summary>Finds yt-dlp, and fetches the official one when the user asks for it.</summary>
public sealed class YtDlpInstaller(HttpClient http, string dataFolder)
{
    /// <summary>The project's own release page; nothing else is ever fetched from anywhere else.</summary>
    public const string ReleaseUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";

    private const string FileName = "yt-dlp.exe";

    /// <summary>More than any release has been, and less than would fill a disk.</summary>
    private const long LargestSensible = 200_000_000;

    public string Installed => Path.Combine(dataFolder, FileName);

    /// <summary>The setting when there is one, else our own copy, beside the app, the PATH, and where pip puts it.</summary>
    public static string? Find(string? setting, string dataFolder)
    {
        string own = Path.Combine(dataFolder, FileName);
        if (string.IsNullOrWhiteSpace(setting) && File.Exists(own)) return own;

        var scripts = new List<string>();
        try
        {
            string python = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python");
            if (Directory.Exists(python))
            {
                scripts.AddRange(Directory.GetDirectories(python, "Python3*").OrderDescending().Select(d => Path.Combine(d, "Scripts", FileName)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be looked into has nothing to offer.
        }

        return ToolProcess.Find("yt-dlp", setting, [.. scripts]);
    }

    /// <summary>
    /// Downloads the latest release into the data folder, checks it against the list of SHA-256 sums
    /// published with it, and only then puts it in place of the old one.
    /// </summary>
    public async Task<string> InstallAsync(Action<double>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(dataFolder);
        string temporary = Installed + ".download";
        try
        {
            string sums = await http.GetStringAsync(ReleaseUrl + "SHA2-256SUMS", cancel).ConfigureAwait(false);
            string expected = SumOf(sums, FileName) ?? throw new MediaException("This yt-dlp release has no checksum, so it wasn't installed");

            string actual;
            using (var response = await http.GetAsync(ReleaseUrl + FileName, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long? length = response.Content.Headers.ContentLength;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var from = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                await using var to = File.Create(temporary);
                var buffer = new byte[1 << 16];
                long done = 0;
                while (await from.ReadAsync(buffer, cancel).ConfigureAwait(false) is > 0 and var count)
                {
                    done += count;
                    if (done > LargestSensible) throw new MediaException("The download was much bigger than yt-dlp should be, so it was stopped");
                    hash.AppendData(buffer, 0, count);
                    await to.WriteAsync(buffer.AsMemory(0, count), cancel).ConfigureAwait(false);
                    if (length > 0) progress?.Invoke((double)done / length.Value);
                }

                actual = Convert.ToHexString(hash.GetHashAndReset());
            }

            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new MediaException("The yt-dlp download didn't match its checksum, so it was deleted. If a new version just came out, try again in a few minutes.");
            }

            File.Move(temporary, Installed, overwrite: true);
            return Installed;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            throw new MediaException($"Couldn't download yt-dlp: {ex.Message}", ex);
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The next install writes over it.
            }
        }
    }

    /// <summary>One file's line of a sums file: the sum, spaces, and the name, with a star before it for binary.</summary>
    internal static string? SumOf(string sums, string name)
    {
        foreach (string line in sums.Split('\n'))
        {
            string[] fields = line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 2 && fields[1].TrimStart('*') == name && fields[0].Length == 64 && fields[0].All(char.IsAsciiHexDigit)) return fields[0];
        }

        return null;
    }
}
