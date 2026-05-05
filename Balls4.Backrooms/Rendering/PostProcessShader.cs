using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// GLSL 460 core: vignette, film grain, chromatic aberration, cold/green tint, barrel distortion, VHS tracking.
/// </summary>
internal sealed class PostProcessShader
{
    private int _program;
    private bool _ready;

    private int _uTransform;
    private int _uTexture;
    private int _uResolution;
    private int _uTime;
    private int _uEntityProximity;
    private int _uRedTint;

    private const string VertSrc = """
#version 460 core
layout(location = 0) in vec2 aPos;
layout(location = 1) in vec2 aTexCoord;

uniform mat4 uTransform;

out vec2 vTexCoord;

void main()
{
    vTexCoord = aTexCoord;
    // Transform from [0,1] to [-1,1] NDC
    vec2 ndc = aPos * 2.0 - 1.0;
    gl_Position = uTransform * vec4(ndc, 0.0, 1.0);
}
""";

    private const string FragSrc = """
#version 460 core
uniform sampler2D uTexture;
uniform vec2 uResolution;
uniform float uTime;
uniform float uEntityProximity;
uniform float uRedTint;

in vec2 vTexCoord;
out vec4 FragColor;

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

    float barrelK = 0.05 + uEntityProximity * 0.15;
    uv = barrelDistort(uv, barrelK);

    if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
    {
        FragColor = vec4(0.0, 0.0, 0.0, 1.0);
        return;
    }

    float vhsStr = smoothstep(0.3, 0.8, uEntityProximity);
    float lineHash = hash(vec2(floor(uv.y * uResolution.y / 2.0), floor(uTime * 15.0)));
    uv.x += (lineHash - 0.5) * 0.02 * vhsStr;
    float bigStripe = step(0.97, hash(vec2(floor(uv.y * 8.0), floor(uTime * 3.0))));
    uv.x += (hash(vec2(floor(uTime * 7.0), 0.0)) - 0.5) * 0.08 * vhsStr * bigStripe;

    float caStr = 0.001 + uEntityProximity * 0.005;
    vec2 dir = uv - vec2(0.5);
    float r = texture(uTexture, uv + dir * caStr).r;
    float g = texture(uTexture, uv).g;
    float b = texture(uTexture, uv - dir * caStr).b;
    vec3 color = vec3(r, g, b);

    float grainStr = 0.04 + uEntityProximity * 0.12;
    float grain = hash(uv + fract(uTime)) * 2.0 - 1.0;
    color += grain * grainStr;

    color.r *= 0.96;
    color.g *= 0.98;
    color.b *= 0.92;

    float vigRadius = 0.78 - uEntityProximity * 0.12;
    float vigSoft = 0.45;
    float dist = distance(vTexCoord, vec2(0.5));
    float vig = smoothstep(vigRadius - vigSoft, vigRadius, dist);
    color *= 1.0 - vig;

    color.r = mix(color.r, 1.0, uRedTint);
    color.g *= 1.0 - uRedTint * 0.7;
    color.b *= 1.0 - uRedTint * 0.7;

    FragColor = vec4(color, 1.0);
}
""";

    public void Initialize()
    {
        if (_ready) return;

        _program = GlslUtils.BuildProgram(VertSrc, FragSrc);

        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        bool linked = linkedInt != 0;
        if (!linked)
        {
            Console.WriteLine($"[PostProcess] FAILED — no postprocess");
            return;
        }

        _uTransform = GL.GetUniformLocation(_program, "uTransform");
        _uTexture = GL.GetUniformLocation(_program, "uTexture");
        _uResolution = GL.GetUniformLocation(_program, "uResolution");
        _uTime = GL.GetUniformLocation(_program, "uTime");
        _uEntityProximity = GL.GetUniformLocation(_program, "uEntityProximity");
        _uRedTint = GL.GetUniformLocation(_program, "uRedTint");

        Console.WriteLine($"[PostProcess] OK prog={_program}");
        _ready = true;
    }

    public void Begin(float time, float entityProximity, float redTint, int width, int height)
    {
        if (!_ready) return;

        GL.UseProgram(_program);

        Matrix4 identity = Matrix4.Identity;
        GlslUtils.UniformMatrix4(_uTransform, ref identity);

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
