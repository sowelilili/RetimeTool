namespace RetimeTool.Tests;

/// <summary>Programs of this repository, built with the tests.</summary>
internal static class Built
{
    public static string Find(string project, string name)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, project))) folder = folder.Parent;
        return Directory.GetFiles(Path.Combine(folder!.FullName, project, "bin"), name, SearchOption.AllDirectories).MaxBy(File.GetLastWriteTimeUtc)!;
    }
}
