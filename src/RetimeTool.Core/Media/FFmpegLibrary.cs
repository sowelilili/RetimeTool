using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace RetimeTool.Core.Media;

/// <summary>
/// Loads the FFmpeg libraries that came with the app, once, and turns their error numbers into words.
/// </summary>
public static unsafe class FFmpegLibrary
{
    private static readonly Lazy<string> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    // Held for as long as the process lives: the library keeps the raw pointer.
    private static av_log_set_callback_callback? _quiet;

    /// <summary>Throws <see cref="MediaException"/> when the libraries are missing or of another release.</summary>
    public static string EnsureLoaded() => Loaded.Value;

    private static string Load()
    {
        string root = AppContext.BaseDirectory;
        string packaged = Path.Combine(root, "runtimes", "win-x64", "native");
        string folder = File.Exists(Path.Combine(root, "avcodec-61.dll")) ? root : packaged;

        try
        {
            // The full path, and nothing else: an ffmpeg of another release on the PATH must not be picked up.
            ffmpeg.RootPath = folder;
            DynamicallyLoadedBindings.ThrowErrorIfFunctionNotFound = true;
            DynamicallyLoadedBindings.FunctionResolver = new Resolver();
            DynamicallyLoadedBindings.Initialize();

            uint codec = ffmpeg.avcodec_version() >> 16;
            uint format = ffmpeg.avformat_version() >> 16;
            if (codec != 61 || format != 61)
            {
                throw new MediaException($"The FFmpeg libraries beside the app are the wrong release (avcodec {codec}, avformat {format}; 61 and 61 wanted)");
            }

            // Its running commentary goes to stderr by default, one line per odd packet.
            _quiet = (_, _, _, _) => { };
            ffmpeg.av_log_set_callback(_quiet);
            return ffmpeg.av_version_info();
        }
        catch (Exception ex) when (ex is DllNotFoundException or NotSupportedException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new MediaException($"The FFmpeg libraries could not be loaded from {folder}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The bindings' own way of loading goes through the system's code page, and does not find a
    /// folder that has letters from outside it in its name. This one takes any path.
    /// </summary>
    private sealed class Resolver : FunctionResolverBase
    {
        protected override string GetNativeLibraryName(string libraryName, int version) => $"{libraryName}-{version}.dll";

        protected override IntPtr LoadNativeLibrary(string libraryName) => NativeLibrary.TryLoad(libraryName, out var library) ? library : IntPtr.Zero;

        protected override IntPtr FindFunctionPointer(IntPtr nativeLibraryHandle, string functionName) =>
            NativeLibrary.TryGetExport(nativeLibraryHandle, functionName, out var function) ? function : IntPtr.Zero;
    }

    public static string Describe(int error)
    {
        const int size = 256;
        byte* buffer = stackalloc byte[size];
        ffmpeg.av_strerror(error, buffer, size);
        return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"error {error}";
    }

    public static int Check(int result, string doing)
    {
        if (result < 0) throw new MediaException($"{doing}: {Describe(result)}");
        return result;
    }

    internal static Timing.Rational ToRational(AVRational value) =>
        value.den == 0 ? Timing.Rational.Zero : new(value.num, value.den);
}
