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

/// <summary>
/// Tests in which a window or a clock is part of what is looked at. They run one after another when
/// all the others are done, so that they do not have to share the machine with the encoders.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OnItsOwn
{
    public const string Name = "on its own";
}
