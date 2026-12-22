using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace RetimeTool.App;

/// <summary>
/// The in-repo Dear ImGui backend: font atlas upload, an OpenGL 3.3 core shader, streamed
/// VAO/VBO/EBO, scissor, keyboard/mouse/text/scroll input, clipboard and DPI-aware scaling.
/// </summary>
public sealed class ImGuiController : IDisposable
{
    private const string VertexShaderSource = """
        #version 330 core
        layout (location = 0) in vec2 Position;
        layout (location = 1) in vec2 UV;
        layout (location = 2) in vec4 Color;
        uniform mat4 ProjMtx;
        uniform float Rows;
        uniform vec2 Solid;
        out vec2 Frag_UV;
        out vec4 Frag_Color;
        void main()
        {
            Frag_UV = UV;
            Frag_Color = Color;
            // ImGui puts letters on whole points. Where those are not whole pixels, they are moved to
            // the nearest row, or every other line of text would be blurred.
            bool letter = Rows > 0 && UV != Solid;
            float y = letter ? floor(Position.y * Rows + 0.5) / Rows : Position.y;
            gl_Position = ProjMtx * vec4(Position.x, y, 0, 1);
        }
        """;

    private const string FragmentShaderSource = """
        #version 330 core
        in vec2 Frag_UV;
        in vec4 Frag_Color;
        uniform sampler2D Texture;
        layout (location = 0) out vec4 Out_Color;
        void main()
        {
            Out_Color = Frag_Color * texture(Texture, Frag_UV.st);
        }
        """;

    private static readonly (Keys Key, ImGuiKey Mapped)[] KeyMap = BuildKeyMap();

    // Kept alive for the lifetime of the controller: cimgui holds raw pointers to them.
    private static GetClipboardDelegate? _getClipboard;
    private static SetClipboardDelegate? _setClipboard;
    private static IntPtr _clipboardBuffer;
    private static NativeWindow? _clipboardWindow;

    /// <summary>Glyph ranges handed to ImGui, which reads them until the atlas is built.</summary>
    private static readonly List<GCHandle> Ranges = [];

    private readonly NativeWindow _window;

    private int _vertexArray;
    private int _vertexBuffer;
    private int _indexBuffer;
    private int _vertexBufferSize;
    private int _indexBufferSize;
    private int _shader;
    private int _fontTexture;
    private int _uniformProjection;
    private int _uniformTexture;
    private int _uniformRows;
    private int _uniformSolid;
    private float _scrollX;
    private float _scrollY;
    private ImGuiMouseCursor _cursor = ImGuiMouseCursor.Arrow;
    private bool _disposed;
    private readonly float? _displayScale;

    /// <param name="window">The window this controller draws into. Its GL context must be current.</param>
    /// <param name="displayScale">Display scaling to go by instead of the display's own.</param>
    public ImGuiController(NativeWindow window, float? displayScale = null)
    {
        _window = window;
        _displayScale = displayScale;
        Scale = WantedScale();

        Context = ImGui.CreateContext();
        ImGui.SetCurrentContext(Context);

        var io = ImGui.GetIO();

        // The layout is fixed in code, so there is nothing worth writing to imgui.ini.
        unsafe
        {
            io.NativePtr->IniFilename = null;
        }

        LoadFonts(io, Scale);
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        // No keyboard navigation: the arrow keys and the space bar belong to the videos.
        io.KeyRepeatDelay = 0.25f;
        io.KeyRepeatRate = 1f / 30f;

        InstallClipboard(window);
        CreateDeviceResources();
        ApplyStyle();

        window.TextInput += OnTextInput;
        window.MouseWheel += OnMouseWheel;
    }

    public IntPtr Context { get; }

    /// <summary>
    /// Pixels to a point. ImGui and the panels count in points throughout; only the fonts are made at
    /// their size in pixels, and the picture is stretched on its way to the screen.
    /// </summary>
    public float Scale { get; private set; }

    private unsafe float WantedScale()
    {
        var client = _window.ClientSize;
        if (client.X <= 0 || client.Y <= 0) return Scale > 0 ? Scale : 1;
        float display;
        if (_displayScale is { } given) display = given;
        else GLFW.GetWindowContentScale(_window.WindowPtr, out display, out _);
        return UiScale.For(display, client.X, client.Y);
    }

    /// <summary>Follows the window to a display of another scaling.</summary>
    private void FollowScale(ImGuiIOPtr io)
    {
        float wanted = WantedScale();
        if (wanted == Scale) return;
        Scale = wanted;
        io.Fonts.Clear();
        foreach (var range in Ranges) range.Free();
        Ranges.Clear();
        LoadFonts(io, Scale);
        RecreateFontTexture();
    }

    private void OnTextInput(OpenTK.Windowing.Common.TextInputEventArgs args)
    {
        ImGui.SetCurrentContext(Context);
        ImGui.GetIO().AddInputCharacter((uint)args.Unicode);
    }

    private void OnMouseWheel(OpenTK.Windowing.Common.MouseWheelEventArgs args)
    {
        _scrollX += args.OffsetX;
        _scrollY += args.OffsetY;
    }

    /// <summary>The size of ordinary text, and of the times that are the point of the app.</summary>
    public const float TextSize = 16f;

    public const float TimeSize = 27f;

    /// <summary>For the lane times. The ordinary font when the system has no other.</summary>
    public static ImFontPtr BigFont { get; private set; }

    /// <summary>True when the system's icon font is there; without it buttons fall back to words.</summary>
    public static bool HasIcons { get; private set; }

    /// <summary>
    /// The system's own fonts: Segoe UI for text, its icon font for the buttons, and a Japanese font
    /// for the names that need one. Whatever is missing is left out; ImGui's built-in font is the
    /// last resort.
    /// </summary>
    private static unsafe void LoadFonts(ImGuiIOPtr io, float scale)
    {
        io.FontGlobalScale = 1 / scale;
        string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        string text = Path.Combine(fonts, "segoeui.ttf");
        if (!File.Exists(text))
        {
            io.Fonts.AddFontDefault();
            BigFont = io.Fonts.Fonts[0];
            return;
        }

        io.Fonts.AddFontFromFileTTF(text, TextSize * scale, null, Pin(
        [
            0x0020, 0x00FF, 0x0100, 0x024F, // Latin and its extensions
            0x0370, 0x052F, // Greek and Cyrillic
            0x1E00, 0x1EFF, // Vietnamese and the rest of Latin
            0x2010, 0x205E, 0x20AC, 0x20AC, 0x2100, 0x214F, 0x2190, 0x21FF, 0x2212, 0x2212,
            0,
        ]));

        string japanese = Path.Combine(fonts, "YuGothM.ttc");
        if (File.Exists(japanese)) Merge(io, japanese, TextSize * scale, 0, io.Fonts.GetGlyphRangesJapanese());

        string icons = Path.Combine(fonts, "segmdl2.ttf");
        HasIcons = File.Exists(icons);
        if (HasIcons) Merge(io, icons, 15f * scale, 2f * scale, Pin([0xE700, 0xE900, 0]));

        string heavy = Path.Combine(fonts, "seguisb.ttf");
        BigFont = io.Fonts.AddFontFromFileTTF(File.Exists(heavy) ? heavy : text, TimeSize * scale, null, Pin([0x0020, 0x007E, 0]));
    }

    private static IntPtr Pin(ushort[] ranges)
    {
        var handle = GCHandle.Alloc(ranges, GCHandleType.Pinned);
        Ranges.Add(handle);
        return handle.AddrOfPinnedObject();
    }

    private static unsafe void Merge(ImGuiIOPtr io, string path, float size, float drop, IntPtr ranges)
    {
        ImFontConfig* config = ImGuiNative.ImFontConfig_ImFontConfig();
        config->MergeMode = 1;
        config->PixelSnapH = 1;
        config->GlyphOffset = new Vector2(0, drop);
        io.Fonts.AddFontFromFileTTF(path, size, config, ranges);
        ImGuiNative.ImFontConfig_destroy(config);
    }

    private static void InstallClipboard(NativeWindow window)
    {
        _clipboardWindow = window;
        _getClipboard = _ =>
        {
            // GLFW throws when the clipboard holds something that is not text, and this runs inside
            // a native callback, where an exception takes the process down.
            string text;
            try
            {
                text = _clipboardWindow?.ClipboardString ?? string.Empty;
            }
            catch (GLFWException)
            {
                text = string.Empty;
            }

            if (_clipboardBuffer != IntPtr.Zero) Marshal.FreeCoTaskMem(_clipboardBuffer);
            _clipboardBuffer = Marshal.StringToCoTaskMemUTF8(text);
            return _clipboardBuffer;
        };

        _setClipboard = (_, text) =>
        {
            if (_clipboardWindow is null) return;
            try
            {
                _clipboardWindow.ClipboardString = Marshal.PtrToStringUTF8(text) ?? string.Empty;
            }
            catch (GLFWException)
            {
            }
        };

        var platform = ImGui.GetPlatformIO();
        platform.Platform_GetClipboardTextFn = Marshal.GetFunctionPointerForDelegate(_getClipboard);
        platform.Platform_SetClipboardTextFn = Marshal.GetFunctionPointerForDelegate(_setClipboard);
    }

    /// <summary>
    /// A light theme: ImGui's light palette with the greys pulled towards white and the accents
    /// towards a muted blue.
    /// </summary>
    private static void ApplyStyle()
    {
        ImGui.StyleColorsLight();
        var style = ImGui.GetStyle();
        style.WindowRounding = 4f;
        style.FrameRounding = 3f;
        style.GrabRounding = 3f;
        style.ScrollbarRounding = 3f;
        style.WindowPadding = new Vector2(10, 10);
        style.FramePadding = new Vector2(6, 4);
        style.ItemSpacing = new Vector2(8, 6);
        style.WindowBorderSize = 0f;

        var colours = style.Colors;
        colours[(int)ImGuiCol.Text] = new Vector4(0.10f, 0.10f, 0.13f, 1f);
        colours[(int)ImGuiCol.TextDisabled] = new Vector4(0.43f, 0.43f, 0.47f, 1f);
        colours[(int)ImGuiCol.WindowBg] = new Vector4(0.97f, 0.97f, 0.98f, 1f);
        colours[(int)ImGuiCol.ChildBg] = new Vector4(0.96f, 0.96f, 0.97f, 1f);
        colours[(int)ImGuiCol.PopupBg] = new Vector4(0.98f, 0.98f, 0.99f, 1f);
        colours[(int)ImGuiCol.Border] = new Vector4(0.80f, 0.80f, 0.84f, 1f);
        colours[(int)ImGuiCol.BorderShadow] = new Vector4(0f, 0f, 0f, 0f);

        colours[(int)ImGuiCol.FrameBg] = new Vector4(0.91f, 0.91f, 0.94f, 1f);
        colours[(int)ImGuiCol.FrameBgHovered] = new Vector4(0.86f, 0.88f, 0.95f, 1f);
        colours[(int)ImGuiCol.FrameBgActive] = new Vector4(0.79f, 0.84f, 0.93f, 1f);

        colours[(int)ImGuiCol.TitleBg] = new Vector4(0.90f, 0.90f, 0.93f, 1f);
        colours[(int)ImGuiCol.TitleBgActive] = new Vector4(0.80f, 0.85f, 0.93f, 1f);
        colours[(int)ImGuiCol.MenuBarBg] = new Vector4(0.93f, 0.93f, 0.95f, 1f);

        colours[(int)ImGuiCol.ScrollbarBg] = new Vector4(0.94f, 0.94f, 0.96f, 1f);
        colours[(int)ImGuiCol.ScrollbarGrab] = new Vector4(0.78f, 0.78f, 0.82f, 1f);
        colours[(int)ImGuiCol.ScrollbarGrabHovered] = new Vector4(0.70f, 0.70f, 0.75f, 1f);
        colours[(int)ImGuiCol.ScrollbarGrabActive] = new Vector4(0.62f, 0.62f, 0.68f, 1f);

        colours[(int)ImGuiCol.CheckMark] = new Vector4(0.18f, 0.40f, 0.72f, 1f);
        colours[(int)ImGuiCol.SliderGrab] = new Vector4(0.45f, 0.60f, 0.85f, 1f);
        colours[(int)ImGuiCol.SliderGrabActive] = new Vector4(0.32f, 0.49f, 0.78f, 1f);

        colours[(int)ImGuiCol.Button] = new Vector4(0.82f, 0.86f, 0.94f, 1f);
        colours[(int)ImGuiCol.ButtonHovered] = new Vector4(0.71f, 0.80f, 0.92f, 1f);
        colours[(int)ImGuiCol.ButtonActive] = new Vector4(0.58f, 0.71f, 0.88f, 1f);

        colours[(int)ImGuiCol.Header] = new Vector4(0.62f, 0.73f, 0.90f, 0.60f);
        colours[(int)ImGuiCol.HeaderHovered] = new Vector4(0.55f, 0.68f, 0.89f, 0.75f);
        colours[(int)ImGuiCol.HeaderActive] = new Vector4(0.45f, 0.60f, 0.86f, 0.90f);

        colours[(int)ImGuiCol.Separator] = new Vector4(0.80f, 0.80f, 0.84f, 1f);
        colours[(int)ImGuiCol.SeparatorHovered] = new Vector4(0.60f, 0.70f, 0.86f, 1f);
        colours[(int)ImGuiCol.SeparatorActive] = new Vector4(0.45f, 0.60f, 0.86f, 1f);

        colours[(int)ImGuiCol.Tab] = new Vector4(0.88f, 0.90f, 0.94f, 1f);
        colours[(int)ImGuiCol.TabHovered] = new Vector4(0.71f, 0.80f, 0.92f, 1f);
        colours[(int)ImGuiCol.TabSelected] = new Vector4(0.62f, 0.73f, 0.90f, 1f);
        colours[(int)ImGuiCol.TabSelectedOverline] = new Vector4(0.18f, 0.40f, 0.72f, 1f);

        colours[(int)ImGuiCol.TableHeaderBg] = new Vector4(0.88f, 0.89f, 0.92f, 1f);
        colours[(int)ImGuiCol.TableBorderStrong] = new Vector4(0.76f, 0.76f, 0.80f, 1f);
        colours[(int)ImGuiCol.TableBorderLight] = new Vector4(0.86f, 0.86f, 0.90f, 1f);
        colours[(int)ImGuiCol.TableRowBg] = new Vector4(0f, 0f, 0f, 0f);
        colours[(int)ImGuiCol.TableRowBgAlt] = new Vector4(0f, 0f, 0f, 0.035f);
    }

    // ---------------------------------------------------------------- device resources

    private void CreateDeviceResources()
    {
        _vertexBufferSize = 20000;
        _indexBufferSize = 4000;

        _vertexArray = GL.GenVertexArray();
        _vertexBuffer = GL.GenBuffer();
        _indexBuffer = GL.GenBuffer();

        GL.BindVertexArray(_vertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vertexBuffer);
        GL.BufferData(BufferTarget.ArrayBuffer, _vertexBufferSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _indexBuffer);
        GL.BufferData(BufferTarget.ElementArrayBuffer, _indexBufferSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);

        _shader = CompileProgram(VertexShaderSource, FragmentShaderSource);
        _uniformProjection = GL.GetUniformLocation(_shader, "ProjMtx");
        _uniformTexture = GL.GetUniformLocation(_shader, "Texture");
        _uniformRows = GL.GetUniformLocation(_shader, "Rows");
        _uniformSolid = GL.GetUniformLocation(_shader, "Solid");

        int stride = Unsafe.SizeOf<ImDrawVert>();
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 8);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, 16);

        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, 0);

        RecreateFontTexture();
    }

    private void RecreateFontTexture()
    {
        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int width, out int height, out _);

        if (_fontTexture != 0) GL.DeleteTexture(_fontTexture);
        _fontTexture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _fontTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, width, height, 0,
            PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.BindTexture(TextureTarget.Texture2D, 0);

        io.Fonts.SetTexID(_fontTexture);
        io.Fonts.ClearTexData();
    }

    internal static int CompileProgram(string vertexSource, string fragmentSource)
    {
        int vertex = CompileShader(ShaderType.VertexShader, vertexSource);
        int fragment = CompileShader(ShaderType.FragmentShader, fragmentSource);

        int program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linked);
        if (linked == 0) throw new InvalidOperationException($"Shader link failed: {GL.GetProgramInfoLog(program)}");

        GL.DetachShader(program, vertex);
        GL.DetachShader(program, fragment);
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int compiled);
        if (compiled == 0) throw new InvalidOperationException($"{type} failed: {GL.GetShaderInfoLog(shader)}");
        return shader;
    }

    // ---------------------------------------------------------------- per-frame

    public void Update(float deltaSeconds)
    {
        ImGui.SetCurrentContext(Context);
        var io = ImGui.GetIO();

        FollowScale(io);
        var client = _window.ClientSize;
        var framebuffer = _window.FramebufferSize;

        // A minimised window has no size. What is in it stays where it was, or a gesture that is under
        // way, a made-up one too, would end up somewhere else.
        if (client.X > 0 && client.Y > 0) io.DisplaySize = new Vector2(client.X, client.Y) / Scale;
        else if (io.DisplaySize.X < 0) io.DisplaySize = Vector2.Zero;
        io.DisplayFramebufferScale = client.X > 0 && client.Y > 0
            ? new Vector2((float)framebuffer.X / client.X, (float)framebuffer.Y / client.Y) * Scale
            : new Vector2(Scale);
        io.DeltaTime = deltaSeconds > 0 ? deltaSeconds : 1f / 60f;

        UpdateInput(io);
        ImGui.NewFrame();
    }

    /// <summary>Leaves the real mouse and keyboard to whoever is using them: for runs nobody sits in front of.</summary>
    public bool IgnoreInput { get; init; }

    public InputScript? Script { get; init; }

    private void UpdateInput(ImGuiIOPtr io)
    {
        Script?.Play(io);
        if (IgnoreInput) return;

        var mouse = _window.MouseState;
        io.AddMousePosEvent(mouse.X / Scale, mouse.Y / Scale);
        io.AddMouseButtonEvent(0, mouse[MouseButton.Left]);
        io.AddMouseButtonEvent(1, mouse[MouseButton.Right]);
        io.AddMouseButtonEvent(2, mouse[MouseButton.Middle]);

        if (_scrollX != 0 || _scrollY != 0)
        {
            io.AddMouseWheelEvent(_scrollX, _scrollY);
            _scrollX = 0;
            _scrollY = 0;
        }

        var keyboard = _window.KeyboardState;
        foreach (var (key, mapped) in KeyMap)
        {
            io.AddKeyEvent(mapped, keyboard.IsKeyDown(key));
        }

        io.AddKeyEvent(ImGuiKey.ModCtrl, keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl));
        io.AddKeyEvent(ImGuiKey.ModShift, keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift));
        io.AddKeyEvent(ImGuiKey.ModAlt, keyboard.IsKeyDown(Keys.LeftAlt) || keyboard.IsKeyDown(Keys.RightAlt));
        io.AddKeyEvent(ImGuiKey.ModSuper, keyboard.IsKeyDown(Keys.LeftSuper) || keyboard.IsKeyDown(Keys.RightSuper));
    }

    public void Render()
    {
        ImGui.SetCurrentContext(Context);
        ImGui.Render();
        UpdateCursor();
        RenderDrawData(ImGui.GetDrawData());
    }

    /// <summary>The OS cursor ImGui asked for this frame: the hand over a link, the I-beam over a box.</summary>
    private void UpdateCursor()
    {
        var wanted = ImGui.GetMouseCursor();
        if (wanted == _cursor) return;
        _cursor = wanted;

        try
        {
            _window.Cursor = wanted switch
            {
                ImGuiMouseCursor.Hand => OpenTK.Windowing.Common.Input.MouseCursor.PointingHand,
                ImGuiMouseCursor.ResizeNS => OpenTK.Windowing.Common.Input.MouseCursor.ResizeNS,
                ImGuiMouseCursor.ResizeNWSE => OpenTK.Windowing.Common.Input.MouseCursor.ResizeNWSE,
                ImGuiMouseCursor.ResizeNESW => OpenTK.Windowing.Common.Input.MouseCursor.ResizeNESW,
                ImGuiMouseCursor.ResizeEW => OpenTK.Windowing.Common.Input.MouseCursor.ResizeEW,
                ImGuiMouseCursor.ResizeAll => OpenTK.Windowing.Common.Input.MouseCursor.ResizeAll,
                ImGuiMouseCursor.TextInput => OpenTK.Windowing.Common.Input.MouseCursor.IBeam,
                _ => OpenTK.Windowing.Common.Input.MouseCursor.Default,
            };
        }
        catch (GLFWException)
        {
            // A cursor the platform cannot show is not worth a failed frame.
        }
    }

    private void RenderDrawData(ImDrawDataPtr drawData)
    {
        if (drawData.CmdListsCount == 0) return;

        var framebuffer = _window.FramebufferSize;
        if (framebuffer.X <= 0 || framebuffer.Y <= 0) return;

        int vertexStride = Unsafe.SizeOf<ImDrawVert>();

        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha,
            BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.StencilTest);
        GL.Enable(EnableCap.ScissorTest);

        GL.Viewport(0, 0, framebuffer.X, framebuffer.Y);

        var position = drawData.DisplayPos;
        var size = drawData.DisplaySize;
        var projection = Matrix4x4.CreateOrthographicOffCenter(
            position.X, position.X + size.X, position.Y + size.Y, position.Y, -1f, 1f);

        GL.UseProgram(_shader);
        GL.UniformMatrix4(_uniformProjection, 1, false, ref projection.M11);
        GL.Uniform1(_uniformTexture, 0);
        var solid = ImGui.GetIO().Fonts.TexUvWhitePixel;
        GL.Uniform2(_uniformSolid, solid.X, solid.Y);
        GL.ActiveTexture(TextureUnit.Texture0);

        GL.BindVertexArray(_vertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vertexBuffer);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _indexBuffer);

        var scale = drawData.FramebufferScale;
        bool uneven = Scale != MathF.Floor(Scale);

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            int vertexBytes = cmdList.VtxBuffer.Size * vertexStride;
            if (vertexBytes > _vertexBufferSize)
            {
                _vertexBufferSize = Math.Max(_vertexBufferSize * 2, vertexBytes);
                GL.BufferData(BufferTarget.ArrayBuffer, _vertexBufferSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
            }

            int indexBytes = cmdList.IdxBuffer.Size * sizeof(ushort);
            if (indexBytes > _indexBufferSize)
            {
                _indexBufferSize = Math.Max(_indexBufferSize * 2, indexBytes);
                GL.BufferData(BufferTarget.ElementArrayBuffer, _indexBufferSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
            }

            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, vertexBytes, cmdList.VtxBuffer.Data);
            GL.BufferSubData(BufferTarget.ElementArrayBuffer, IntPtr.Zero, indexBytes, cmdList.IdxBuffer.Data);

            for (int i = 0; i < cmdList.CmdBuffer.Size; i++)
            {
                var command = cmdList.CmdBuffer[i];
                if (command.UserCallback != IntPtr.Zero) continue;

                var clip = command.ClipRect;
                float x0 = (clip.X - position.X) * scale.X;
                float y0 = (clip.Y - position.Y) * scale.Y;
                float x1 = (clip.Z - position.X) * scale.X;
                float y1 = (clip.W - position.Y) * scale.Y;
                if (x1 <= x0 || y1 <= y0) continue;

                GL.Scissor((int)x0, framebuffer.Y - (int)y1, (int)(x1 - x0), (int)(y1 - y0));
                GL.BindTexture(TextureTarget.Texture2D, (int)command.TextureId);
                GL.Uniform1(_uniformRows, uneven && command.TextureId == _fontTexture ? scale.Y : 0f);
                GL.DrawElementsBaseVertex(
                    PrimitiveType.Triangles,
                    (int)command.ElemCount,
                    DrawElementsType.UnsignedShort,
                    (IntPtr)(command.IdxOffset * sizeof(ushort)),
                    (int)command.VtxOffset);
            }
        }

        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        GL.UseProgram(0);
        GL.Disable(EnableCap.ScissorTest);
    }

    // ---------------------------------------------------------------- keys

    private static (Keys, ImGuiKey)[] BuildKeyMap()
    {
        var map = new List<(Keys, ImGuiKey)>
        {
            (Keys.Tab, ImGuiKey.Tab),
            (Keys.Left, ImGuiKey.LeftArrow),
            (Keys.Right, ImGuiKey.RightArrow),
            (Keys.Up, ImGuiKey.UpArrow),
            (Keys.Down, ImGuiKey.DownArrow),
            (Keys.PageUp, ImGuiKey.PageUp),
            (Keys.PageDown, ImGuiKey.PageDown),
            (Keys.Home, ImGuiKey.Home),
            (Keys.End, ImGuiKey.End),
            (Keys.Insert, ImGuiKey.Insert),
            (Keys.Delete, ImGuiKey.Delete),
            (Keys.Backspace, ImGuiKey.Backspace),
            (Keys.Space, ImGuiKey.Space),
            (Keys.Enter, ImGuiKey.Enter),
            (Keys.Escape, ImGuiKey.Escape),
            (Keys.KeyPadEnter, ImGuiKey.KeypadEnter),
            (Keys.Apostrophe, ImGuiKey.Apostrophe),
            (Keys.Comma, ImGuiKey.Comma),
            (Keys.Minus, ImGuiKey.Minus),
            (Keys.Period, ImGuiKey.Period),
            (Keys.Slash, ImGuiKey.Slash),
            (Keys.Semicolon, ImGuiKey.Semicolon),
            (Keys.Equal, ImGuiKey.Equal),
            (Keys.LeftBracket, ImGuiKey.LeftBracket),
            (Keys.Backslash, ImGuiKey.Backslash),
            (Keys.RightBracket, ImGuiKey.RightBracket),
            (Keys.GraveAccent, ImGuiKey.GraveAccent),
            (Keys.CapsLock, ImGuiKey.CapsLock),
            (Keys.ScrollLock, ImGuiKey.ScrollLock),
            (Keys.NumLock, ImGuiKey.NumLock),
            (Keys.PrintScreen, ImGuiKey.PrintScreen),
            (Keys.Pause, ImGuiKey.Pause),
            (Keys.LeftControl, ImGuiKey.LeftCtrl),
            (Keys.LeftShift, ImGuiKey.LeftShift),
            (Keys.LeftAlt, ImGuiKey.LeftAlt),
            (Keys.LeftSuper, ImGuiKey.LeftSuper),
            (Keys.RightControl, ImGuiKey.RightCtrl),
            (Keys.RightShift, ImGuiKey.RightShift),
            (Keys.RightAlt, ImGuiKey.RightAlt),
            (Keys.RightSuper, ImGuiKey.RightSuper),
            (Keys.Menu, ImGuiKey.Menu),
        };

        for (int i = 0; i <= 9; i++) map.Add((Keys.D0 + i, ImGuiKey._0 + i));
        for (int i = 0; i <= 9; i++) map.Add((Keys.KeyPad0 + i, ImGuiKey.Keypad0 + i));
        for (int i = 0; i < 26; i++) map.Add((Keys.A + i, ImGuiKey.A + i));
        for (int i = 0; i < 12; i++) map.Add((Keys.F1 + i, ImGuiKey.F1 + i));

        map.Add((Keys.KeyPadDecimal, ImGuiKey.KeypadDecimal));
        map.Add((Keys.KeyPadDivide, ImGuiKey.KeypadDivide));
        map.Add((Keys.KeyPadMultiply, ImGuiKey.KeypadMultiply));
        map.Add((Keys.KeyPadSubtract, ImGuiKey.KeypadSubtract));
        map.Add((Keys.KeyPadAdd, ImGuiKey.KeypadAdd));
        map.Add((Keys.KeyPadEqual, ImGuiKey.KeypadEqual));

        return map.ToArray();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _window.TextInput -= OnTextInput;
        _window.MouseWheel -= OnMouseWheel;

        if (_fontTexture != 0) GL.DeleteTexture(_fontTexture);
        if (_vertexBuffer != 0) GL.DeleteBuffer(_vertexBuffer);
        if (_indexBuffer != 0) GL.DeleteBuffer(_indexBuffer);
        if (_vertexArray != 0) GL.DeleteVertexArray(_vertexArray);
        if (_shader != 0) GL.DeleteProgram(_shader);

        ImGui.DestroyContext(Context);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetClipboardDelegate(IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetClipboardDelegate(IntPtr context, IntPtr text);
}
