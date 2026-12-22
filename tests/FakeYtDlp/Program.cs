// Stands in for yt-dlp in the tests: takes the same arguments, reaches no network, and acts
// according to the video's id. "good" ids give a file, "slow" ones never finish, "gone" ones fail.
string url = args[^1];
string folder = args[Array.IndexOf(args, "-P") + 1];
string name = args[Array.IndexOf(args, "-o") + 1].Replace("%(title).80B", "Tëst – 100% rún").Replace("%(ext)s", "mp4");
string path = Path.Combine(folder, name);
File.WriteAllLines(Path.Combine(folder, "arguments.txt"), args);

if (url.Contains("gone"))
{
    Console.Error.WriteLine("WARNING: something else");
    Console.Error.WriteLine("ERROR: [youtube] gone: Private video. Sign in if you've been granted access. Use --cookies-from-browser for it");
    return 1;
}

Console.WriteLine("[info] not a progress line");
File.WriteAllText(path + ".part", "half");
for (int i = 1; i <= 4 || url.Contains("slow"); i++)
{
    Console.WriteLine($"RTOOL|downloading|{Math.Min(i, 3) * 250}|NA|1000.0|2048.5|{4 - Math.Min(i, 3)}");
    Thread.Sleep(url.Contains("slow") ? 50 : 1);
}

Console.WriteLine("RTOOL|finished|1000|1000|NA|NA|NA");
File.Move(path + ".part", path, true);
File.WriteAllText(path, "whole");
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
Console.WriteLine($"RTOOL-FILE|{path}");
return 0;
