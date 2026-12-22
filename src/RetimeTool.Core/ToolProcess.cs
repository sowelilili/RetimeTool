using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using RetimeTool.Core.Media;

namespace RetimeTool.Core;

/// <summary>
/// A command-line tool run by the app: always with a list of arguments, never through a shell, so
/// no name and no link can turn into a command. Cancelling ends this process and what it started,
/// and nothing else.
/// </summary>
public sealed class ToolProcess : IDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _errors = new();
    private readonly CancellationTokenRegistration _cancel;
    private readonly Task _reading;

    /// <param name="output">Gets each line of standard output, on another thread.</param>
    /// <param name="error">Gets each line of standard error as well; the last of them are kept either way.</param>
    public ToolProcess(string program, IEnumerable<string> arguments, bool input = false,
        Action<string>? output = null, Action<string>? error = null, CancellationToken cancel = default)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);

        // yt-dlp is Python, which otherwise writes names in the code page of the console.
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        start.Environment["PYTHONUTF8"] = "1";

        try
        {
            _process = Process.Start(start) ?? throw new MediaException($"{program} did not start");
        }
        catch (Win32Exception ex)
        {
            throw new MediaException($"{Path.GetFileName(program)} could not be started: {ex.Message}", ex);
        }

        if (!input) _process.StandardInput.Close();
        _reading = Task.WhenAll(
            Pump(_process.StandardOutput, output ?? (_ => { })),
            Pump(_process.StandardError, line =>
            {
                lock (_errors)
                {
                    _errors.AppendLine(line);
                    if (_errors.Length > 8000) _errors.Remove(0, _errors.Length - 6000);
                }

                error?.Invoke(line);
            }));
        _cancel = cancel.Register(Kill);
    }

    public int Id => _process.Id;

    public Stream Input => _process.StandardInput.BaseStream;

    /// <summary>The last things it said on standard error.</summary>
    public string Errors
    {
        get
        {
            lock (_errors) return _errors.ToString().Trim();
        }
    }

    /// <summary>The cause, for a message: ffmpeg says what is wrong first and then what that made it give up on.</summary>
    public string LastError
    {
        get
        {
            var lines = Errors.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(4).ToList();
            return lines.Count == 0 ? "no message" : string.Join("; ", lines.Select(l => l.StartsWith('[') && l.IndexOf("] ", StringComparison.Ordinal) is > 0 and var end ? l[(end + 2)..] : l));
        }
    }

    public void CloseInput()
    {
        try
        {
            _process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It has already gone; its exit code says why.
        }
    }

    /// <summary>Waits for the end and for the last of its output. Returns the exit code.</summary>
    public int Wait()
    {
        _process.WaitForExit();

        // Something it started may hold the pipes open a while longer.
        _reading.Wait(TimeSpan.FromSeconds(5));
        return _process.ExitCode;
    }

    public void Kill()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // Already over.
        }
    }

    private static async Task Pump(StreamReader reader, Action<string> line)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } text) line(text);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        _cancel.Dispose();
        if (!_process.HasExited)
        {
            Kill();
            _process.WaitForExit(5000);
        }

        _process.Dispose();
    }

    /// <summary>Finds a program: the given setting and nothing else when there is one, then beside the app, on the PATH, and elsewhere.</summary>
    public static string? Find(string name, string? setting, params string[] elsewhere)
    {
        if (!string.IsNullOrWhiteSpace(setting)) return File.Exists(setting) ? Path.GetFullPath(setting) : null;

        string file = name + ".exe";
        var folders = new List<string> { AppContext.BaseDirectory };
        folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.Trim('"')));

        // File.Exists is false, not an exception, for a PATH entry that is no path at all.
        return folders.Select(f => Path.Combine(f, file)).Concat(elsewhere).FirstOrDefault(File.Exists);
    }
}
