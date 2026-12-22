using System.Runtime.InteropServices;

namespace RetimeTool.App;

/// <summary>
/// Windows' own open and save dialogs (comdlg32), without carrying a package for them. A modal
/// dialog owns the thread it runs on until the user is finished, so each gets a thread of its own
/// and hands the answer back through a Task.
/// </summary>
public static class FileDialog
{
    public static readonly (string, string)[] Videos =
    [
        ("Videos", "*.mp4;*.mkv;*.mov;*.webm;*.avi;*.ts;*.m2ts;*.mts;*.flv;*.m4v;*.wmv;*.mpg;*.mpeg"), ("All files", "*.*"),
    ];

    public static readonly (string, string)[] Projects = [("Retime Tool projects", "*.retime;*.rgrid"), ("All files", "*.*")];

    public static readonly (string, string)[] Exports = [("MP4 video", "*.mp4")];

    public static readonly (string, string)[] Programs = [("Programs", "*.exe"), ("All files", "*.*")];

    private const int OverwritePrompt = 0x2;
    private const int NoChangeDir = 0x8;
    private const int AllowMultiSelect = 0x200;
    private const int PathMustExist = 0x800;
    private const int FileMustExist = 0x1000;
    private const int Explorer = 0x80000;

    /// <summary>Room for a few hundred paths, in UTF-16.</summary>
    private const int BufferChars = 1 << 16;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public string? Filter;
        public string? CustomFilter;
        public int MaxCustomFilter;
        public int FilterIndex;
        public IntPtr File;
        public int MaxFile;
        public string? FileTitle;
        public int MaxFileTitle;
        public string? InitialDir;
        public string? Title;
        public int Flags;
        public short FileOffset;
        public short FileExtension;
        public string? DefaultExtension;
        public IntPtr CustomData;
        public IntPtr Hook;
        public string? TemplateName;
        public IntPtr Reserved;
        public int ReservedInt;
        public int FlagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileName(ref OpenFileName parameters);

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetSaveFileNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSaveFileName(ref OpenFileName parameters);

    /// <summary>Zero after a cancel, an error code after a failure; the two look the same otherwise.</summary>
    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    /// <summary>The chosen files; none when the user cancelled.</summary>
    public static Task<string[]> OpenAsync(string title, (string, string)[] filter, string? folder, bool several) =>
        OnThread(() => Show(title, filter, folder, null, null, FileMustExist | PathMustExist | (several ? AllowMultiSelect : 0), save: false));

    /// <summary>The chosen name; Windows has already asked about an existing file.</summary>
    public static Task<string[]> SaveAsync(string title, (string, string)[] filter, string? folder, string name, string extension) =>
        OnThread(() => Show(title, filter, folder, name, extension, OverwritePrompt | PathMustExist, save: true));

    /// <summary>The common dialog is a COM host, so it needs a single-threaded apartment.</summary>
    private static Task<string[]> OnThread(Func<string[]> show)
    {
        var completion = new TaskCompletionSource<string[]>();
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(show());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "file-dialog",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static string[] Show(string title, (string Name, string Pattern)[] filter, string? folder, string? name, string? extension, int flags, bool save)
    {
        IntPtr buffer = Marshal.AllocHGlobal(BufferChars * sizeof(char));
        try
        {
            var start = (name ?? string.Empty) + '\0';
            Marshal.Copy(start.ToCharArray(), 0, buffer, start.Length);

            var parameters = new OpenFileName
            {
                StructSize = Marshal.SizeOf<OpenFileName>(),

                // No owner window: it would tie our window's input to the dialog's thread.
                Owner = IntPtr.Zero,

                // A run of NUL-separated pairs ended by an empty one, not a normal string.
                Filter = string.Concat(filter.Select(f => $"{f.Name}\0{f.Pattern}\0")) + "\0",
                FilterIndex = 1,
                File = buffer,
                MaxFile = BufferChars,
                InitialDir = Directory.Exists(folder) ? folder : null,
                Title = title,
                DefaultExtension = extension,
                Flags = Explorer | NoChangeDir | flags,
            };

            if (!(save ? GetSaveFileName(ref parameters) : GetOpenFileName(ref parameters)))
            {
                int error = CommDlgExtendedError();
                if (error != 0) throw new InvalidOperationException($"Couldn't open the file dialog (0x{error:X4})");
                return [];
            }

            // Several files come as the folder and then the names, one file as one path.
            var fields = new List<string>();
            for (int at = 0; at < BufferChars;)
            {
                string field = Marshal.PtrToStringUni(buffer + at * sizeof(char)) ?? string.Empty;
                if (field.Length == 0) break;
                fields.Add(field);
                at += field.Length + 1;
                if ((flags & AllowMultiSelect) == 0) break;
            }

            return fields.Count <= 1 ? [.. fields] : [.. fields.Skip(1).Select(f => Path.Combine(fields[0], f))];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
