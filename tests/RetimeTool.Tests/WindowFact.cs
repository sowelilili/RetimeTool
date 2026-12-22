namespace RetimeTool.Tests;

/// <summary>
/// A test that opens the window, for which there has to be OpenGL 3.3 and a screen of its size. CI
/// tries the window first (packaging/test.ps1) and names what is missing. Everywhere else these
/// tests run whatever the machine is like, so that a window that does not open is a failure.
/// </summary>
public sealed class WindowFactAttribute : FactAttribute
{
    public WindowFactAttribute() => Skip = Reason;

    internal static string? Reason =>
        Environment.GetEnvironmentVariable("CI") == "true" && Environment.GetEnvironmentVariable("RETIMETOOL_SKIP_WINDOW_TESTS") is { Length: > 0 } reason ? reason : null;
}

/// <summary>The same with data.</summary>
public sealed class WindowTheoryAttribute : TheoryAttribute
{
    public WindowTheoryAttribute() => Skip = WindowFactAttribute.Reason;
}
