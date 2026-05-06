using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Шейдер для хоррор-партиклов: режим 0 = billboarded quads (туман),
/// режим 1 = point sprites (искры).
/// Vertex format: pos3 + color4 + size1 = 8 floats.
/// </summary>
internal sealed class ParticleShader
{
    private int _program;
    private bool _ready;

    private int _uProj;
    private int _uView;
    private int _uMode;

    private const string VertSrc = """
                                   #version 460 core
                                   layout(location = 0) in vec3 aPos;
                                   layout(location = 1) in vec4 aColor;
                                   layout(location = 2) in float aSize;

                                   uniform mat4 uProj;
                                   uniform mat4 uView;
                                   uniform int uMode; // 0 = quad, 1 = point

                                   out vec4 vColor;

                                   void main()
                                   {
                                       vColor = aColor;
                                       gl_Position = uProj * uView * vec4(aPos, 1.0);
                                       if (uMode == 1)
                                           gl_PointSize = aSize;
                                   }
                                   """;

    private const string FragSrc = """
                                   #version 460 core
                                   in vec4 vColor;
                                   uniform int uMode;
                                   out vec4 FragColor;

                                   void main()
                                   {
                                       if (uMode == 1)
                                       {
                                           float d = length(gl_PointCoord - 0.5);
                                           if (d > 0.5) discard;
                                           float alpha = 1.0 - smoothstep(0.35, 0.5, d);
                                           FragColor = vec4(vColor.rgb, vColor.a * alpha);
                                       }
                                       else
                                       {
                                           FragColor = vColor;
                                       }
                                   }
                                   """;

    public void Initialize()
    {
        if (_ready) return;

        _program = GlslUtils.BuildProgram(VertSrc, FragSrc);

        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        if (linkedInt == 0)
        {
            Console.WriteLine("[ParticleShader] FAILED");
            return;
        }

        _uProj = GL.GetUniformLocation(_program, "uProj");
        _uView = GL.GetUniformLocation(_program, "uView");
        _uMode = GL.GetUniformLocation(_program, "uMode");

        Console.WriteLine($"[ParticleShader] OK prog={_program}");
        _ready = true;
    }

    public void Begin(ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
    {
        if (!_ready) return;
        GL.UseProgram(_program);
        GlslUtils.UniformMatrix4(_uProj, ref projMatrix);
        GlslUtils.UniformMatrix4(_uView, ref viewMatrix);
    }

    public void SetQuadMode() => GL.Uniform1(_uMode, 0);
    public void SetPointMode() => GL.Uniform1(_uMode, 1);

    public void End()
    {
        if (!_ready) return;
        GL.UseProgram(0);
    }

    public bool Ready => _ready;
}