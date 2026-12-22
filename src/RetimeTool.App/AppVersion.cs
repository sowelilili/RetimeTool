using System.Reflection;

namespace RetimeTool.App;

internal static class AppVersion
{
    /// <summary>"Retime Tool 1.0.0" in a release, "Retime Tool" in a build that was given no version.</summary>
    public static string Name { get; } = Named(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    private static string Named(string? version)
    {
        // The SDK adds "+commit" behind it.
        string number = (version ?? string.Empty).Split('+')[0];
        return number is "" or "0.0.0" ? "Retime Tool" : $"Retime Tool {number}";
    }
}
