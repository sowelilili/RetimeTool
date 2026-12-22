using System.Numerics;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using RetimeTool.App.Panels;
using RetimeTool.Core;

namespace RetimeTool.App;

/// <summary>The one window: draws the frames, takes dropped files, and remembers where it stood.</summary>
public sealed class AppWindow : GameWindow
{
    private readonly AppState _state;
    private readonly HeadlessRun _headless;
    private readonly MainPanel _panel = new();

    private ImGuiController? _controller;
    private double _elapsed;
    private long _touched;
    private volatile bool _closing;

    public AppWindow(AppState state, HeadlessRun headless)
        : base(new GameWindowSettings { UpdateFrequency = 0 }, WindowSettings(state.Settings, headless))
    {
        _state = state;
        _headless = headless;
        unsafe
        {
            WindowIcons.Apply(GLFW.GetWin32Window(WindowPtr));
        }
    }

    /// <summary>Set when a frame threw, so the caller can report a non-zero exit code.</summary>
    public Exception? Failure { get; private set; }

    private static NativeWindowSettings WindowSettings(AppSettings settings, HeadlessRun headless)
    {
        var monitors = MonitorAreas();
        var (width, height, x, y) = WindowGeometry.Restore(
            settings.WindowWidth, settings.WindowHeight, settings.WindowX, settings.WindowY, monitors);
        var (leastWidth, leastHeight) = WindowGeometry.Minimum(WindowGeometry.HomeMonitor(settings.WindowX, settings.WindowY, monitors));

        // A run nobody sits in front of is the same on every display.
        if (headless.IsHeadless) (leastWidth, leastHeight) = (WindowGeometry.MinimumWidth, WindowGeometry.MinimumHeight);
        if (headless.Size is { } size) (width, height) = size;

        return new NativeWindowSettings
        {
            ClientSize = new OpenTK.Mathematics.Vector2i(width, height),
            Location = x is { } left && y is { } top ? new OpenTK.Mathematics.Vector2i(left, top) : null,
            MinimumClientSize = new OpenTK.Mathematics.Vector2i(leastWidth, leastHeight),
            Title = AppVersion.Name,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
            Flags = ContextFlags.ForwardCompatible,
            Vsync = VSyncMode.On,
            WindowState = settings.WindowMaximized && !headless.IsHeadless ? WindowState.Maximized : WindowState.Normal,

            // A run nobody is watching does not take the keyboard from whoever is at the machine.
            StartFocused = !headless.IsHeadless,
        };
    }

    /// <summary>The desktop's monitors, primary first, as their work areas.</summary>
    private static IReadOnlyList<WindowGeometry.Area> MonitorAreas()
    {
        var areas = new List<WindowGeometry.Area>();
        try
        {
            // The base constructor would be the first thing to bring GLFW up, and this runs in front of it.
            GLFWProvider.EnsureInitialized();
            Add(Monitors.GetPrimaryMonitor());
            foreach (var monitor in Monitors.GetMonitors()) Add(monitor);
        }
        catch (Exception ex) when (ex is GLFWException or PlatformNotSupportedException or InvalidOperationException)
        {
            // Not knowing where the screens are is not a reason to fail to open a window.
        }

        return areas;

        void Add(MonitorInfo monitor)
        {
            var box = monitor.WorkArea;
            if (box.Size.X <= 0 || box.Size.Y <= 0) box = monitor.ClientArea;
            if (box.Size.X <= 0 || box.Size.Y <= 0) return;
            var area = new WindowGeometry.Area(box.Min.X, box.Min.Y, box.Size.X, box.Size.Y, UiScale.For(monitor.HorizontalScale, box.Size.X, box.Size.Y));
            if (!areas.Contains(area)) areas.Add(area);
        }
    }

    protected override void OnLoad()
    {
        base.OnLoad();
        _controller = new ImGuiController(this, _headless.IsHeadless ? _headless.Scale : null) { IgnoreInput = _headless.IsHeadless, Script = _headless.Script };
        GL.ClearColor(0.94f, 0.94f, 0.95f, 1f);
        _state.Wake = Wake;

        // It has a millisecond's work a screen and has to be on time with it, whatever else the
        // machine is busy with: the decoders, an export, another program.
        Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
    }

    // ------------------------------------------------------------------ resting

    /// <summary>
    /// How long the window goes on drawing after the last touch: longer than a tooltip waits, or a
    /// button takes to change.
    /// </summary>
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(1);

    /// <summary>For any thread.</summary>
    private void Wake()
    {
        if (!_closing) GLFW.PostEmptyEvent();
    }

    /// <summary>
    /// With nothing moving there is nothing to draw: sleeps until there is input, or something woke
    /// the window. It draws twice a second all the same, for whatever only the time changes.
    /// </summary>
    private void RestUntilNeeded()
    {
        bool held = KeyboardState.IsAnyKeyDown || MouseState.IsAnyButtonDown;
        if (_headless.AlwaysDraws || _state.IsMoving || held || System.Diagnostics.Stopwatch.GetElapsedTime(_touched) < Settling) return;
        GLFW.WaitEventsTimeout(_state.IsWorking || ImGui.GetIO().WantTextInput ? 0.1 : 0.5);
    }

    private void Touch() => _touched = System.Diagnostics.Stopwatch.GetTimestamp();

    protected override void OnKeyDown(KeyboardKeyEventArgs args)
    {
        Touch();
        base.OnKeyDown(args);
    }

    protected override void OnKeyUp(KeyboardKeyEventArgs args)
    {
        Touch();
        base.OnKeyUp(args);
    }

    protected override void OnTextInput(TextInputEventArgs args)
    {
        Touch();
        base.OnTextInput(args);
    }

    protected override void OnMouseMove(MouseMoveEventArgs args)
    {
        Touch();
        base.OnMouseMove(args);
    }

    protected override void OnMouseDown(MouseButtonEventArgs args)
    {
        Touch();
        base.OnMouseDown(args);
    }

    protected override void OnMouseUp(MouseButtonEventArgs args)
    {
        Touch();
        base.OnMouseUp(args);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs args)
    {
        Touch();
        base.OnMouseWheel(args);
    }

    protected override void OnResize(ResizeEventArgs args)
    {
        Touch();
        base.OnResize(args);
    }

    protected override void OnFocusedChanged(FocusedChangedEventArgs args)
    {
        Touch();
        base.OnFocusedChanged(args);
    }

    protected override void OnFileDrop(FileDropEventArgs args)
    {
        base.OnFileDrop(args);
        string[] files = args.FileNames;

        // GLFW moves the cursor to the place of the drop before it tells of it.
        var mouse = new Vector2(MouseState.X, MouseState.Y) / (_controller?.Scale ?? 1);
        _state.Post(() => _state.Drop(files, _panel.LaneAt(mouse)));
        Focus();
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        if (_controller is not { } controller) return;

        // The display paces the loop. When it does not, because the window is minimised or the driver
        // ignores vertical sync, an idle editor must not keep a whole core busy.
        if (WindowState == WindowState.Minimized) Thread.Sleep(30);
        else if (args.Time < 0.002) Thread.Sleep(2);

        if (_headless.IsHeadless && _headless.FrameDelay > 0) Thread.Sleep(_headless.FrameDelay);

        _elapsed += args.Time;
        bool last = false;

        // Made-up input goes by frames, and so does everything it meets: a slow machine must not turn
        // a tap into a held key, or let a message run out before it is read.
        double time = _headless.Script is null ? args.Time : 1 / 60.0;
        try
        {
            last = _headless.IsHeadless && _headless.IsOver(_elapsed);
            long begun = System.Diagnostics.Stopwatch.GetTimestamp();
            _headless.EachFrame?.Invoke(_state);
            _state.Tick(time);
            _headless.Tick(_state, _elapsed);

            // After a rest the time since the last frame is no measure of how long the mouse has been still.
            float before = controller.Scale;
            controller.Update((float)Math.Min(time, 0.05));
            if (controller.Scale != before && !_headless.IsHeadless)
            {
                MinimumSize = new OpenTK.Mathematics.Vector2i(UiScale.Pixels(WindowGeometry.MinimumWidth, controller.Scale), UiScale.Pixels(WindowGeometry.MinimumHeight, controller.Scale));
            }

            DrawUi();

            GL.Viewport(0, 0, FramebufferSize.X, FramebufferSize.Y);
            GL.Clear(ClearBufferMask.ColorBufferBit);
            controller.Render();
            if (last && _headless.Screenshot is { } path) SaveScreenshot(path);
            _headless.FrameMade?.Invoke(System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalMilliseconds);
            SwapBuffers();
        }
        catch (Exception ex)
        {
            Failure = ex;
            Console.Error.WriteLine(ex);
            Close();
            return;
        }

        string title = $"{_state.Title}{(_state.Session.IsDirty ? "*" : string.Empty)} - {AppVersion.Name}";
        if (Title != title) Title = title;
        if (last) Close();
        else RestUntilNeeded();
    }

    private void DrawUi()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.WorkPos);
        ImGui.SetNextWindowSize(viewport.WorkSize);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
                                       | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNavFocus
                                       | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        bool open = ImGui.Begin("##root", flags);
        ImGui.PopStyleVar();
        if (open) _panel.Draw(_state);
        ImGui.End();
        DrawNotices();
    }

    private void DrawNotices()
    {
        if (_state.Notices.Count == 0) return;
        var viewport = ImGui.GetMainViewport();

        // Over the picture: below the toolbar and the names, and clear of the buttons they are about.
        ImGui.SetNextWindowPos(viewport.WorkPos + new Vector2(viewport.WorkSize.X / 2, 82), ImGuiCond.Always, new Vector2(0.5f, 0));
        ImGui.SetNextWindowBgAlpha(0.95f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
                                       | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
                                       | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.Tooltip;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        if (ImGui.Begin("##notices", flags))
        {
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 34f);
            foreach (var notice in _state.Notices)
            {
                Ui.Text(notice.Kind switch
                {
                    NoticeKind.Error => Ui.Red,
                    NoticeKind.Warning => Ui.Yellow,
                    NoticeKind.Success => Ui.Green,
                    _ => Ui.Neutral,
                }, notice.Text);
            }

            ImGui.PopTextWrapPos();
        }

        ImGui.End();
        ImGui.PopStyleVar();
    }

    /// <summary><c>--screenshot</c>: the frame just drawn, as a PNG, read back before the swap.</summary>
    private void SaveScreenshot(string path)
    {
        int width = FramebufferSize.X, height = FramebufferSize.Y;
        if (width <= 0 || height <= 0) return;

        var pixels = new byte[width * height * 4];
        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        GL.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);

        // GL's rows run bottom-up.
        var flipped = new byte[pixels.Length];
        int stride = width * 4;
        for (int y = 0; y < height; y++) System.Buffer.BlockCopy(pixels, y * stride, flipped, (height - 1 - y) * stride, stride);
        for (int i = 3; i < flipped.Length; i += 4) flipped[i] = 255;

        try
        {
            PngWriter.Write(path, width, height, flipped);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"--screenshot: {ex.Message}");
        }
    }

    /// <summary>The size and corner the window is being left at; a minimised or maximised one's are not a size anybody chose.</summary>
    private void RememberGeometry()
    {
        if (_headless.IsHeadless || WindowState == WindowState.Minimized) return;
        var settings = _state.Settings;
        settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (settings.WindowMaximized || ClientSize.X <= 0 || ClientSize.Y <= 0) return;
        settings.WindowWidth = ClientSize.X;
        settings.WindowHeight = ClientSize.Y;
        settings.WindowX = Location.X;
        settings.WindowY = Location.Y;
    }

    protected override void OnUnload()
    {
        _closing = true;
        RememberGeometry();
        _state.Dispose();
        if (!_headless.IsHeadless) _state.Settings.Save(_state.DataFolder);
        _panel.Dispose();
        _controller?.Dispose();
        _controller = null;
        base.OnUnload();
    }
}
