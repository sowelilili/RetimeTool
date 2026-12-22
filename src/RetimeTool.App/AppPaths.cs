using System.Runtime.InteropServices;

namespace RetimeTool.App;

/// <summary>
/// The data folder: settings, the autosaved session, yt-dlp when the app fetched it, and work files. It is the
/// platform's usual place for such a thing (<c>%APPDATA%\RetimeTool</c> on Windows), and either
/// the <c>--data-dir</c> flag or the <c>RETIMETOOL_DATA_DIR</c> environment variable moves it, which
/// is what a test run and a portable copy both use. Nothing is ever written beside the executable.
/// </summary>
public static class AppPaths
{
    public const string Flag = "--data-dir";

    public const string EnvironmentVariable = "RETIMETOOL_DATA_DIR";

    /// <summary>The folder name where the platform spells things out (Windows, macOS).</summary>
    public const string DisplayName = "RetimeTool";

    /// <summary>The folder name where the platform expects a lower-case one (Linux).</summary>
    public const string UnixName = "retime-tool";

    private static string? _root;

    /// <summary>Where the platform keeps an application's own files, or null when the environment does not say.</summary>
    public static string? PlatformRoot(OSPlatform platform, Func<string, string?> environment)
    {
        if (platform == OSPlatform.Windows)
        {
            return Value(environment, "APPDATA") is { } appData ? Path.Combine(appData, DisplayName) : null;
        }

        if (platform == OSPlatform.OSX)
        {
            return Value(environment, "HOME") is { } macHome
                ? Path.Combine(macHome, "Library", "Application Support", DisplayName)
                : null;
        }

        if (Value(environment, "XDG_CONFIG_HOME") is { } config) return Path.Combine(config, UnixName);
        return Value(environment, "HOME") is { } home ? Path.Combine(home, ".config", UnixName) : null;
    }

    /// <summary>The flag if it was given, else the environment variable, else the platform's place, else <paramref name="fallback"/>.</summary>
    public static string Resolve(string? flag, OSPlatform platform, Func<string, string?> environment, string fallback)
    {
        if (Clean(flag) is { } fromFlag) return fromFlag;
        if (Clean(environment(EnvironmentVariable)) is { } fromEnvironment) return fromEnvironment;
        return PlatformRoot(platform, environment) ?? fallback;
    }

    public static string Root => _root ??= Full(Resolve(null, Current, Environment.GetEnvironmentVariable, Application));

    /// <summary>Points the data folder somewhere else for this run: the <c>--data-dir</c> flag.</summary>
    public static void Use(string root)
    {
        if (Clean(root) is not { } cleaned) return;
        _root = Full(cleaned);
    }

    /// <summary>Creates the data folder. Best effort: an app that cannot write still starts.</summary>
    public static void EnsureRoot()
    {
        try
        {
            Directory.CreateDirectory(Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Saving reports what it cannot write when it tries.
        }
    }

    public static string Application => AppContext.BaseDirectory;

    private static OSPlatform Current =>
        OperatingSystem.IsWindows() ? OSPlatform.Windows
        : OperatingSystem.IsMacOS() ? OSPlatform.OSX
        : OSPlatform.Linux;

    /// <summary>A path a person typed: quoted by a file manager's "copy as path", or nothing at all.</summary>
    private static string? Clean(string? path)
    {
        var trimmed = (path ?? string.Empty).Trim().Trim('"').Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string Full(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static string? Value(Func<string, string?> environment, string name)
    {
        var value = environment(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
