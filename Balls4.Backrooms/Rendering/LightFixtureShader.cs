using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Шейдер светильников: emissive + текстура + tint.
/// </summary>
internal sealed class LightFixtureShader
{
    private int _program;
    private bool _ready;

    private int _uProj;
    private int _uView;
    private int _uModel;
    private int _uEmissive;
    private int _uTint;

    private const string VertSrc = """
                                   #version 460 core
                                   layout(location = 0) in vec3 aPos;
                                   layout(location = 1) in vec3 aNormal;
                                   layout(location = 2) in vec2 aTexCoord;

                                   uniform mat4 uProj;
                                   uniform mat4 uView;
                                   uniform mat4 uModel;

                                   out vec3 vWorldPos;
                                   out vec3 vNormal;
                                   out vec2 vTexCoord;

                                   void main()
                                   {
                                       vec4 worldPos = uModel * vec4(aPos, 1.0);
                                       vWorldPos = worldPos.xyz;
                                       vNormal = mat3(uModel) * aNormal;
                                       vTexCoord = aTexCoord;
                                       gl_Position = uProj * uView * worldPos;
                                   }
                                   """;

    private const string FragSrc = """
                                   #version 460 core
                                   uniform sampler2D uTexture;
                                   uniform vec3 uEmissive;
                                   uniform vec4 uTint;

                                   in vec3 vWorldPos;
                                   in vec3 vNormal;
                                   in vec2 vTexCoord;

                                   out vec4 FragColor;

                                   void main()
                                   {
                                       vec4 tex = texture(uTexture, vTexCoord);
                                       vec3 color = (uTint.rgb + uEmissive) * tex.rgb;
                                       FragColor = vec4(color, uTint.a);
                                   }
                                   """;

    public void Initialize()
    {
        if (_ready) return;

        _program = GlslUtils.BuildProgram(VertSrc, FragSrc);

        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        if (linkedInt == 0)
        {
            Console.WriteLine($"[LightFixtureShader] FAILED");
            return;
        }

        _uProj = GL.GetUniformLocation(_program, "uProj");
        _uView = GL.GetUniformLocation(_program, "uView");
        _uModel = GL.GetUniformLocation(_program, "uModel");
        GL.GetUniformLocation(_program, "uTexture");
        _uEmissive = GL.GetUniformLocation(_program, "uEmissive");
        _uTint = GL.GetUniformLocation(_program, "uTint");

        Console.WriteLine($"[LightFixtureShader] OK prog={_program}");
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

    public void SetEmissive(float r, float g, float b) => GL.Uniform3(_uEmissive, r, g, b);
    public void SetTint(float r, float g, float b, float a) => GL.Uniform4(_uTint, r, g, b, a);

    public void End()
    {
        if (!_ready) return;
        GL.UseProgram(0);
    }

    public bool Ready => _ready;
}