using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Простейший шейдер для цветной геометрии: pos3 + color4.
/// Используется JumpscareOverlay для динамических квадов (фон, виньетка, глитч).
/// </summary>
internal sealed class FlatColorShader
{
    private int _program;
    private bool _ready;

    private int _uProj;
    private int _uView;

    private const string VertSrc = """
                                   #version 460 core
                                   layout(location = 0) in vec3 aPos;
                                   layout(location = 1) in vec4 aColor;

                                   uniform mat4 uProj;
                                   uniform mat4 uView;

                                   out vec4 vColor;

                                   void main()
                                   {
                                   	vColor = aColor;
                                   	gl_Position = uProj * uView * vec4(aPos, 1.0);
                                   }
                                   """;

    private const string FragSrc = """
                                   #version 460 core

                                   in vec4 vColor;
                                   out vec4 FragColor;

                                   void main()
                                   {
                                   	FragColor = vColor;
                                   }
                                   """;

    public void Initialize()
    {
        if (_ready) return;

        _program = GlslUtils.BuildProgram(VertSrc, FragSrc);

        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        if (linkedInt == 0)
        {
            Console.WriteLine("[FlatColorShader] FAILED");
            return;
        }

        _uProj = GL.GetUniformLocation(_program, "uProj");
        _uView = GL.GetUniformLocation(_program, "uView");

        Console.WriteLine($"[FlatColorShader] OK prog={_program}");
        _ready = true;
    }

    public void Begin(ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
    {
        if (!_ready) return;
        GL.UseProgram(_program);
        GlslUtils.UniformMatrix4(_uProj, ref projMatrix);
        GlslUtils.UniformMatrix4(_uView, ref viewMatrix);
    }

    public void End()
    {
        if (!_ready) return;
        GL.UseProgram(0);
    }

    public bool Ready => _ready;
}