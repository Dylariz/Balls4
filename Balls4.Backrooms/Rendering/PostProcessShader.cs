using System.Diagnostics;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// GLSL-postprocess: vignette, film grain, chromatic aberration, cold/green tint, barrel distortion, VHS tracking.
/// </summary>
internal sealed class PostProcessShader
{
    private int _program;
    private bool _ready;

    private int _uTexture;
    private int _uResolution;
    private int _uTime;
    private int _uEntityProximity;
    private int _uRedTint;

    private const string VertSrc = """
#version 120
varying vec2 vTexCoord;
void main()
{
    vTexCoord = gl_MultiTexCoord0.xy;
    gl_Position = gl_ModelViewProjectionMatrix * gl_Vertex;
}
""";

    private const string FragSrc = """
#version 120
uniform sampler2D uTexture;
uniform vec2 uResolution;
uniform float uTime;
uniform float uEntityProximity;
uniform float uRedTint;

varying vec2 vTexCoord;

float hash(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

vec2 barrelDistort(vec2 uv, float k)
{
    vec2 cc = uv - vec2(0.5);
    float r2 = dot(cc, cc);
    float distort = 1.0 + k * r2;
    return vec2(0.5) + cc * distort;
}

void main()
{
    vec2 uv = vTexCoord;

    // -- Barrel distortion
    float barrelK = 0.05 + uEntityProximity * 0.15;
    uv = barrelDistort(uv, barrelK);

    if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
    {
        gl_FragColor = vec4(0.0, 0.0, 0.0, 1.0);
        return;
    }

    // -- VHS tracking
    float vhsStr = smoothstep(0.3, 0.8, uEntityProximity);
    float lineHash = hash(vec2(floor(uv.y * uResolution.y / 2.0), floor(uTime * 15.0)));
    uv.x += (lineHash - 0.5) * 0.02 * vhsStr;
    float bigStripe = step(0.97, hash(vec2(floor(uv.y * 8.0), floor(uTime * 3.0))));
    uv.x += (hash(vec2(floor(uTime * 7.0), 0.0)) - 0.5) * 0.08 * vhsStr * bigStripe;

    // -- Chromatic aberration
    float caStr = 0.001 + uEntityProximity * 0.005;
    vec2 dir = uv - vec2(0.5);
    float r = texture2D(uTexture, uv + dir * caStr).r;
    float g = texture2D(uTexture, uv).g;
    float b = texture2D(uTexture, uv - dir * caStr).b;
    vec3 color = vec3(r, g, b);

    // -- Film grain
    float grainStr = 0.04 + uEntityProximity * 0.12;
    float grain = hash(uv + fract(uTime)) * 2.0 - 1.0;
    color += grain * grainStr;

    // -- Cold/green tint
    color.r *= 0.96;
    color.g *= 0.98;
    color.b *= 0.92;

    // -- Vignette
    float vigRadius = 0.78 - uEntityProximity * 0.12;
    float vigSoft = 0.45;
    float dist = distance(vTexCoord, vec2(0.5));
    float vig = smoothstep(vigRadius - vigSoft, vigRadius, dist);
    color *= 1.0 - vig;

    // -- Red tint
    color.r = mix(color.r, 1.0, uRedTint);
    color.g *= 1.0 - uRedTint * 0.7;
    color.b *= 1.0 - uRedTint * 0.7;

    gl_FragColor = vec4(color, 1.0);
}
""";

    public void Initialize()
    {
        if (_ready) return;

        int vs = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(vs, VertSrc);
        GL.CompileShader(vs);
        CheckShader(vs, "vertex");

        int fs = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(fs, FragSrc);
        GL.CompileShader(fs);
        CheckShader(fs, "fragment");

        _program = GL.CreateProgram();
        GL.AttachShader(_program, vs);
        GL.AttachShader(_program, fs);
        GL.LinkProgram(_program);
        CheckProgram(_program);

        GL.GetShader(vs, ShaderParameter.CompileStatus, out int vsOkInt);
        GL.GetShader(fs, ShaderParameter.CompileStatus, out int fsOkInt);
        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        bool vsOk = vsOkInt != 0;
        bool fsOk = fsOkInt != 0;
        bool linked = linkedInt != 0;

        GL.DeleteShader(vs);
        GL.DeleteShader(fs);

        if (!vsOk || !fsOk || !linked)
        {
            Console.WriteLine($"[PostProcess] FAILED (vs={vsOk} fs={fsOk} link={linked}) -- no postprocess");
            return;
        }

        _uTexture = GL.GetUniformLocation(_program, "uTexture");
        _uResolution = GL.GetUniformLocation(_program, "uResolution");
        _uTime = GL.GetUniformLocation(_program, "uTime");
        _uEntityProximity = GL.GetUniformLocation(_program, "uEntityProximity");
        _uRedTint = GL.GetUniformLocation(_program, "uRedTint");

        Console.WriteLine($"[PostProcess] linked={_program} tex={_uTexture} res={_uResolution} time={_uTime} prox={_uEntityProximity} red={_uRedTint}");

        _ready = true;
    }

    private static void CheckShader(int shader, string label)
    {
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int ok);
        string log = GL.GetShaderInfoLog(shader);
        if (ok == 0)
            Debug.Fail($"PostProcess {label} compile failed:\n{log}");
        else
            Console.WriteLine($"[PostProcess] {label} OK{(string.IsNullOrEmpty(log) ? "" : $" warn: {log}")}");
    }

    private static void CheckProgram(int program)
    {
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int ok);
        string log = GL.GetProgramInfoLog(program);
        if (ok == 0)
            Debug.Fail($"PostProcess link failed:\n{log}");
        else
            Console.WriteLine($"[PostProcess] program OK (id={program}){(string.IsNullOrEmpty(log) ? "" : $" warn: {log}")}");
    }

    public void Begin(float time, float entityProximity, float redTint, int width, int height)
    {
        if (!_ready) return;

        GL.UseProgram(_program);

        GL.Uniform1(_uTexture, 0);
        GL.Uniform2(_uResolution, (float)width, (float)height);
        GL.Uniform1(_uTime, time);
        GL.Uniform1(_uEntityProximity, entityProximity);
        GL.Uniform1(_uRedTint, redTint);
    }

    public void End()
    {
        if (!_ready) return;
        GL.UseProgram(0);
    }

    public bool Ready => _ready;
}
