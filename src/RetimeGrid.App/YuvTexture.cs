using OpenTK.Graphics.OpenGL4;
using RetimeGrid.Core.Export;
using RetimeGrid.Core.Media;

namespace RetimeGrid.App;

/// <summary>
/// A video picture as a texture ImGui can draw: the planes go up as they are and a shader turns
/// them into RGB once, by the matrix and range the source was written with. Render thread only.
/// </summary>
public sealed unsafe class YuvTexture : IDisposable
{
    private const string VertexSource = """
        #version 330 core
        out vec2 uv;
        void main()
        {
            uv = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            gl_Position = vec4(uv * 2.0 - 1.0, 0, 1);
        }
        """;

    private const string FragmentSource = """
        #version 330 core
        in vec2 uv;
        uniform sampler2D planeY;
        uniform sampler2D planeU;
        uniform sampler2D planeV;
        uniform bool interleaved;
        uniform vec4 range;    // luma offset and scale, chroma offset and scale
        uniform vec4 matrix;   // Cr to red, Cb to green, Cr to green, Cb to blue
        out vec4 colour;
        void main()
        {
            float y = (texture(planeY, uv).r - range.x) * range.y;
            vec2 c = interleaved ? texture(planeU, uv).rg : vec2(texture(planeU, uv).r, texture(planeV, uv).r);
            c = (c - range.z) * range.w;
            colour = vec4(clamp(vec3(y + matrix.x * c.y, y + matrix.y * c.x + matrix.z * c.y, y + matrix.w * c.x), 0.0, 1.0), 1.0);
        }
        """;

    private static int _program;
    private static int _vertexArray;
    private static int _uniformInterleaved;
    private static int _uniformRange;
    private static int _uniformMatrix;

    private readonly int[] _planes = new int[3];
    private int _texture;
    private int _framebuffer;
    private (int Width, int Height, bool Interleaved) _shape;

    /// <summary>The RGB texture, or 0 before the first picture.</summary>
    public int Texture => _texture;

    public int Width => _shape.Width;

    public int Height => _shape.Height;

    public void Upload(VideoFrame frame)
    {
        bool interleaved = frame.Layout == PixelLayout.Nv12;
        Prepare(frame.Width, frame.Height, interleaved);
        int halfWidth = (frame.Width + 1) / 2, halfHeight = (frame.Height + 1) / 2;
        Plane(0, frame.Width, frame.Height, PixelFormat.Red, frame.StrideOf(0), frame.Plane(0));
        if (interleaved)
        {
            Plane(1, halfWidth, halfHeight, PixelFormat.Rg, frame.StrideOf(1) / 2, frame.Plane(1));
        }
        else
        {
            Plane(1, halfWidth, halfHeight, PixelFormat.Red, frame.StrideOf(1), frame.Plane(1));
            Plane(2, halfWidth, halfHeight, PixelFormat.Red, frame.StrideOf(2), frame.Plane(2));
        }

        Convert(frame.Source.Matrix, frame.FullRange);
    }

    public void Upload(Canvas canvas)
    {
        Prepare(canvas.Width, canvas.Height, false);
        for (int plane = 0; plane < 3; plane++)
        {
            Plane(plane, canvas.StrideOf(plane), plane == 0 ? canvas.Height : canvas.Height / 2, PixelFormat.Red, canvas.StrideOf(plane), canvas.Plane(plane));
        }

        Convert(ColourMatrix.Bt709, false);
    }

    private void Prepare(int width, int height, bool interleaved)
    {
        if (_program == 0) CreateProgram();
        if (_shape == (width, height, interleaved) && _texture != 0) return;

        Free();
        _shape = (width, height, interleaved);
        int halfWidth = (width + 1) / 2, halfHeight = (height + 1) / 2;
        _planes[0] = Create(width, height, PixelInternalFormat.R8, PixelFormat.Red);
        _planes[1] = Create(halfWidth, halfHeight, interleaved ? PixelInternalFormat.Rg8 : PixelInternalFormat.R8, interleaved ? PixelFormat.Rg : PixelFormat.Red);
        if (!interleaved) _planes[2] = Create(halfWidth, halfHeight, PixelInternalFormat.R8, PixelFormat.Red);

        _texture = Create(width, height, PixelInternalFormat.Rgba8, PixelFormat.Rgba);

        // Four videos on one screen are each drawn far smaller than they are: without mipmaps the
        // small letters of a game's timer fall between the pixels.
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
        GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
        _framebuffer = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _texture, 0);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private static int Create(int width, int height, PixelInternalFormat format, PixelFormat pixels)
    {
        int texture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, format, width, height, 0, pixels, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return texture;
    }

    private void Plane(int index, int width, int height, PixelFormat format, int stride, byte* data)
    {
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        GL.PixelStore(PixelStoreParameter.UnpackRowLength, stride);
        GL.BindTexture(TextureTarget.Texture2D, _planes[index]);
        GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, width, height, format, PixelType.UnsignedByte, (IntPtr)data);
        GL.PixelStore(PixelStoreParameter.UnpackRowLength, 0);
    }

    private void Convert(ColourMatrix matrix, bool fullRange)
    {
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        GL.Viewport(0, 0, _shape.Width, _shape.Height);
        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.ScissorTest);
        GL.UseProgram(_program);
        GL.Uniform1(_uniformInterleaved, _shape.Interleaved ? 1 : 0);
        if (fullRange) GL.Uniform4(_uniformRange, 0f, 1f, 128f / 255, 1f);
        else GL.Uniform4(_uniformRange, 16f / 255, 255f / 219, 128f / 255, 255f / 224);

        var (r, gu, gv, b) = matrix switch
        {
            ColourMatrix.Bt601 => (1.402f, -0.344136f, -0.714136f, 1.772f),
            ColourMatrix.Bt2020 => (1.4746f, -0.164553f, -0.571353f, 1.8814f),
            _ => (1.5748f, -0.187324f, -0.468124f, 1.8556f),
        };
        GL.Uniform4(_uniformMatrix, r, gu, gv, b);

        for (int i = 0; i < 3; i++)
        {
            GL.ActiveTexture(TextureUnit.Texture0 + i);
            GL.BindTexture(TextureTarget.Texture2D, _planes[i]);
        }

        GL.BindVertexArray(_vertexArray);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        GL.BindVertexArray(0);
        GL.UseProgram(0);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

        GL.BindTexture(TextureTarget.Texture2D, _texture);
        GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
        GL.BindTexture(TextureTarget.Texture2D, 0);
    }

    private static void CreateProgram()
    {
        _program = ImGuiController.CompileProgram(VertexSource, FragmentSource);
        _vertexArray = GL.GenVertexArray();
        _uniformInterleaved = GL.GetUniformLocation(_program, "interleaved");
        _uniformRange = GL.GetUniformLocation(_program, "range");
        _uniformMatrix = GL.GetUniformLocation(_program, "matrix");
        GL.UseProgram(_program);
        GL.Uniform1(GL.GetUniformLocation(_program, "planeY"), 0);
        GL.Uniform1(GL.GetUniformLocation(_program, "planeU"), 1);
        GL.Uniform1(GL.GetUniformLocation(_program, "planeV"), 2);
        GL.UseProgram(0);
    }

    private void Free()
    {
        if (_texture != 0) GL.DeleteTexture(_texture);
        if (_framebuffer != 0) GL.DeleteFramebuffer(_framebuffer);
        _texture = _framebuffer = 0;
        for (int i = 0; i < 3; i++)
        {
            if (_planes[i] != 0) GL.DeleteTexture(_planes[i]);
            _planes[i] = 0;
        }
    }

    public void Dispose() => Free();
}
