using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using RetimeTool.Core.Model;

namespace RetimeTool.Tests;

/// <summary>The real window at the sizes and display scalings it has to fit into.</summary>
[Collection(OnItsOwn.Name)]
public sealed partial class WindowRunTests(SharedMedia shared) : IClassFixture<SharedMedia>, IDisposable
{
    private readonly TestMedia media = shared.Media;

    private readonly string _folder = Directory.CreateTempSubdirectory("retimetool-window-").FullName;

    private string Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Built.Find("src/RetimeTool.App", "RetimeTool.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in (string[])["--data-dir", Path.Combine(_folder, "data"), .. arguments]) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(150_000))
        {
            process.Kill();
            throw new TimeoutException("The program did not end");
        }

        string all = output.Result + errors.Result;
        Assert.True(process.ExitCode == 0, all);
        return all;
    }

    private string Project(int lanes)
    {
        string file = Path.Combine(_folder, $"{lanes}.retime");
        ProjectFile.Save(Grid.Project(Grid.Settings, [.. Enumerable.Repeat(Grid.Lane("Bob", new Grid.Cut(media.H264At60, 100, 300)), lanes)]), file);
        return file;
    }

    [GeneratedRegex(@"buttons=(\S+) room=(-?\d+)")]
    private static partial Regex Buttons();

    [WindowTheory]
    [InlineData("1280x800", 1, "seconds+tens+set+ends+rest")]
    [InlineData("1280x800", 2, "tens+set+ends+rest")]
    [InlineData("1280x800", 4, "seconds+tens+set+ends+rest")]
    [InlineData("1000x650", 2, "rest")]
    [InlineData("1000x650", 4, "set+ends+rest")]
    [InlineData("900x600", 1, "seconds+tens+set+ends+rest")]
    [InlineData("900x600", 2, "rest")]
    [InlineData("900x600", 4, "ends+rest")]
    public void No_button_under_a_video_is_cut_off(string size, int lanes, string buttons)
    {
        var rows = Buttons().Matches(Run("--exit-after", "2.5", "--size", size, "--open", Project(lanes)));
        Assert.Equal(lanes, rows.Count);
        foreach (Match row in rows)
        {
            Assert.Equal(buttons, row.Groups[1].Value);
            Assert.True(int.Parse(row.Groups[2].Value, CultureInfo.InvariantCulture) >= 0, row.Value);
        }
    }

    /// <summary>A window of 1350x900 pixels at 150% has the same 900x600 points as one of that size at 100%.</summary>
    [WindowFact]
    public void Display_scaling_makes_everything_larger_and_moves_nothing()
    {
        string shot = Path.Combine(_folder, "scaled.png");
        string[] actions = ["--exit-after", "2.5", "--do", "drag 200 500 400 500 shift; click 300 500", "--open", Project(1)];
        string plain = Run(["--size", "900x600", .. actions]);
        string scaled = Run(["--size", "1350x900", "--scale", "1.5", "--screenshot", shot, .. actions]);
        Assert.DoesNotContain("marked=none", plain);

        // All of the summary but the room left at the end of the row, which hinges on how the letters round.
        static string Lane(string output) => Buttons().Replace(output[output.IndexOf("[1 ", StringComparison.Ordinal)..output.IndexOf(" notices=", StringComparison.Ordinal)], "$1");
        Assert.Equal(Lane(plain), Lane(scaled));

        // Width and height stand at a fixed place at the head of a PNG.
        byte[] png = File.ReadAllBytes(shot);
        Assert.Equal((1350, 900), (png[18] << 8 | png[19], png[22] << 8 | png[23]));
    }

    [WindowFact]
    public void Esc_closes_a_dialog_and_nothing_behind_it()
    {
        string marked = "drag 200 700 400 700 shift; key F1; wait 5; key Escape";
        Assert.DoesNotContain("marked=none", Run("--exit-after", "2.5", "--size", "1280x800", "--do", marked, "--open", Project(1)));
        Assert.Contains("marked=none", Run("--exit-after", "2.5", "--size", "1280x800", "--do", marked + "; wait 5; key Escape", "--open", Project(1)));
    }

    [Theory]
    [InlineData(null, "slow: 1.16 +0.16", "fast: 1.00 ")]
    [InlineData(1, "slow: 1.1 +0.1", "fast: 1.0 ")]
    [InlineData(3, "slow: 1.166 +0.166", "fast: 1.000 ")]
    public void An_export_without_a_window_follows_the_setting_of_its_data_folder(int? decimals, string slow, string fast)
    {
        string file = Path.Combine(_folder, "p.retime"), data = Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName;
        ProjectFile.Save(Grid.Project(Grid.Settings, Grid.Lane("slow", new Grid.Cut(media.H264At60, 0, 70)), Grid.Lane("fast", new Grid.Cut(media.H264At60, 0, 60))), file);
        if (decimals is not null) File.WriteAllText(Path.Combine(data, "settings.json"), $"{{\"Decimals\": {decimals}}}");
        string output = Run("--open", file, "--export", Path.Combine(_folder, "out.mp4"));
        Assert.True(output.Contains(slow), output);
        Assert.True(output.Contains(fast), output);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
