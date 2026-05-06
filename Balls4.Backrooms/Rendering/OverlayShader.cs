using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Шейдер для JumpscareOverlay: fullscreen quad + uniform (эмиссия, цвет, текстура, трансформ).
/// </summary>
internal sealed class OverlayShader
{
    private int _program;
    private bool _ready;

    private int _uProj;
    private int _uView;
    private int _uModel;
    private int _uColor;
    private int _uEmissive;
    private int _uTexture;
    private int _uAtlasUv;

    private const string VertSrc = """
                                   #version 460 core
                                   layout(location = 0) in vec2 aPos;
                                   layout(location = 1) in vec2 aTexCoord;

                                   uniform mat4 uProj;
                                   uniform mat4 uView;
                                   uniform mat4 uModel;

                                   out vec2 vTexCoord;

                                   void main()
                                   {
                                       vTexCoord = aTexCoord;
                                       gl_Position = uProj * uView * uModel * vec4(aPos, 0.0, 1.0);
                                   }
                                   """;

    private const string FragSrc = """
                                   #version 460 core
                                   uniform vec4 uColor;
                                   uniform vec3 uEmissive;
                                   uniform sampler2D uTexture;
                                   uniform vec4 uAtlasUv; // (u0, v0, u1, v1), use (-1,-1,-1,-1) = no atlas

                                   in vec2 vTexCoord;
                                   out vec4 FragColor;

                                   void main()
                                   {
                                       vec4 texColor = vec4(1.0);
                                       if (uAtlasUv.x >= 0.0)
                                       {
                                           vec2 atlasTc = vec2(
                                               mix(uAtlasUv.x, uAtlasUv.z, vTexCoord.x),
                                               mix(uAtlasUv.y, uAtlasUv.w, vTexCoord.y)
                                           );
                                           texColor = texture(uTexture, atlasTc);
                                       }
                                       vec3 color = uColor.rgb * texColor.rgb + uEmissive;
                                       FragColor = vec4(color, uColor.a * texColor.a);
                                   }
                                   """;

    public void Initialize()
    {
        if (_ready) return;

        _program = GlslUtils.BuildProgram(VertSrc, FragSrc);

        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        if (linkedInt == 0)
        {
            Console.WriteLine("[OverlayShader] FAILED");
            return;
        }

        _uProj = GL.GetUniformLocation(_program, "uProj");
        _uView = GL.GetUniformLocation(_program, "uView");
        _uModel = GL.GetUniformLocation(_program, "uModel");
        _uColor = GL.GetUniformLocation(_program, "uColor");
        _uEmissive = GL.GetUniformLocation(_program, "uEmissive");
        _uTexture = GL.GetUniformLocation(_program, "uTexture");
        _uAtlasUv = GL.GetUniformLocation(_program, "uAtlasUv");

        Console.WriteLine($"[OverlayShader] OK prog={_program}");
        _ready = true;
    }

    public void Begin(ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
    {
        if (!_ready) return;
        GL.UseProgram(_program);
        GlslUtils.UniformMatrix4(_uProj, ref projMatrix);
        GlslUtils.UniformMatrix4(_uView, ref viewMatrix);
        Matrix4 identity = Matrix4.Identity;
        GlslUtils.UniformMatrix4(_uModel, ref identity);
    }

    public void SetModelMatrix(ref Matrix4 model) => GlslUtils.UniformMatrix4(_uModel, ref model);
    public void SetColor(float r, float g, float b, float a) => GL.Uniform4(_uColor, r, g, b, a);
    public void SetEmissive(float r, float g, float b) => GL.Uniform3(_uEmissive, r, g, b);
    public void SetTexture(int texUnit) => GL.Uniform1(_uTexture, texUnit);
    public void SetAtlasUv(float u0, float v0, float u1, float v1) => GL.Uniform4(_uAtlasUv, u0, v0, u1, v1);

    public void End()
    {
        if (!_ready) return;
        GL.UseProgram(0);
    }

    public bool Ready => _ready;
}