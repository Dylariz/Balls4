using System.Diagnostics;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// GLSL-шейдер: per-pixel освещение + аналитические тени от мяча + normal mapping для пола.
/// </summary>
internal sealed class ShadowShader
{
    private int _program;
    private bool _ready;

    // Uniform locations
    private int _uLightPos;
    private int _uLightDiffuse;
    private int _uLightAmbient;
    private int _uBallPos;
    private int _uBallRadius;
    private int _uAmbient;
    private int _uTexture;
    private int _uNormalMap;
    private int _uNormalStrength;
    private int _uTint;
    private int _uBouncePos;
    private int _uBounceDiffuse;
    private int _uBounceAmbient;

    // Cached GL state (set per frame) — always 15 lights
    private readonly float[] _lightPosBuf = new float[15 * 3];
    private readonly float[] _lightDiffBuf = new float[15 * 3];
    private readonly float[] _lightAmbBuf = new float[15 * 3];

    // Sort buffers — grow only
    private int[] _sortOrder = [];
    private float[] _sortDists = [];

    // Normal map state
    private bool _normalMapActive;

    // Per-light ambient (matches LightingManager: 0.03*f, 0.028*f, 0.02*f)
    private const float PerLightAmbR = 0.03f;
    private const float PerLightAmbG = 0.028f;
    private const float PerLightAmbB = 0.02f;

    private const int MaxLights = 15;

    // ── GLSL source ──────────────────────────────────────────────────────

    private const string VertSrc = """
                                   #version 120
                                   varying vec3 vWorldPos;
                                   varying vec3 vNormal;
                                   varying vec2 vTexCoord;

                                   void main()
                                   {
                                       vWorldPos = gl_Vertex.xyz;
                                       vNormal = gl_Normal;
                                       vTexCoord = gl_MultiTexCoord0.xy;
                                       gl_Position = gl_ModelViewProjectionMatrix * gl_Vertex;
                                   }
                                   """;

    private const string FragSrc = """
                                   #version 120
                                   uniform vec3 uLightPos[15];
                                   uniform vec3 uLightDiffuse[15];
                                   uniform vec3 uLightAmbient[15];
                                   uniform vec3 uBallPos;
                                   uniform float uBallRadius;
                                   uniform vec3 uAmbient;
                                   uniform vec3 uTint;
                                   uniform sampler2D uTexture;
                                   uniform sampler2D uNormalMap;
                                   uniform float uNormalStrength;
                                   uniform vec3 uBouncePos;
                                   uniform vec3 uBounceDiffuse;
                                   uniform vec3 uBounceAmbient;

                                   varying vec3 vWorldPos;
                                   varying vec3 vNormal;
                                   varying vec2 vTexCoord;

                                   void main()
                                   {
                                       vec3 N = normalize(vNormal);

                                       // Normal mapping: perturb N by normal map if strength > 0
                                       if (uNormalStrength > 0.0)
                                       {
                                           vec3 nm = texture2D(uNormalMap, vTexCoord).rgb;
                                           nm = nm * 2.0 - 1.0; // decode from [0,1] to [-1,1]
                                           // nm is in tangent space (floor tangent = X, bitangent = Z, normal = Y)
                                           // Floor has N = (0,1,0), tangent = (1,0,0), bitangent = (0,0,1)
                                           vec3 perturbed = N + nm.x * vec3(1.0, 0.0, 0.0)
                                               + nm.z * vec3(0.0, 0.0, 1.0)
                                               + (nm.y - 0.0) * N;
                                           N = normalize(mix(N, normalize(perturbed), uNormalStrength));
                                       }

                                       // Pass 1: accumulate lit and shadowed contributions separately
                                       vec3 litDiffuse = vec3(0.0);
                                       vec3 litAmbient = vec3(0.0);
                                       vec3 shadowedDiffuse = vec3(0.0);
                                       float totalI = 0.001;
                                       float shadowI = 0.0;

                                       for (int i = 0; i < 15; i++)
                                       {
                                           vec3 L = uLightPos[i] - vWorldPos;
                                           float d = length(L);
                                           float atten = 1.0 / (1.0 + 0.035 * d + 0.005 * d * d);

                                           float diff = max(dot(N, normalize(L)), 0.0);
                                           float intensity = diff * atten;

                                           litDiffuse += intensity * uLightDiffuse[i];
                                           litAmbient += atten * uLightAmbient[i];
                                           totalI += intensity;

                                           if (intensity < 0.02) continue;

                                           vec3 toFrag = vWorldPos - uLightPos[i];
                                           vec3 toBall = uBallPos - uLightPos[i];
                                           float t = dot(toBall, toFrag) / dot(toFrag, toFrag);
                                           t = clamp(t, 0.0, 1.0);
                                           vec3 closest = uLightPos[i] + t * toFrag;
                                           float distToBall = length(closest - uBallPos);
                                           float shadow = smoothstep(uBallRadius * 0.85, uBallRadius * 1.3, distToBall);

                                           shadowedDiffuse += (1.0 - shadow) * intensity * uLightDiffuse[i];
                                           shadowI += (1.0 - shadow) * intensity;
                                       }

                                       // Pass 2: washout
                                       float shadowFactor = shadowI / totalI;
                                       shadowFactor *= shadowFactor;

                                       vec3 color = uAmbient + litDiffuse + litAmbient - shadowedDiffuse * shadowFactor;
                                       color = max(color, uAmbient * 0.5);

                                       // Bounce light from below (LIGHT7)
                                       {
                                           vec3 L = uBouncePos - vWorldPos;
                                           float d = length(L);
                                           float atten = 1.0 / (1.0 + 0.05 * d + 0.01 * d * d);
                                           float diff = max(dot(N, normalize(L)), 0.0);
                                           color += diff * atten * uBounceDiffuse;
                                           color += atten * uBounceAmbient;
                                       }

                                       vec4 tex = texture2D(uTexture, vTexCoord);
                                       gl_FragColor = vec4(color * uTint * tex.rgb, 1.0);
                                   }
                                   """;

    // ── Compile & link ──────────────────────────────────────────────────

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
            Console.WriteLine($"[ShadowShader] FAILED (vs={vsOk} fs={fsOk} link={linked}) — fixed pipeline fallback");
            return;
        }

        _uLightPos = GL.GetUniformLocation(_program, "uLightPos[0]");
        _uLightDiffuse = GL.GetUniformLocation(_program, "uLightDiffuse[0]");
        _uLightAmbient = GL.GetUniformLocation(_program, "uLightAmbient[0]");
        _uBallPos = GL.GetUniformLocation(_program, "uBallPos");
        _uBallRadius = GL.GetUniformLocation(_program, "uBallRadius");
        _uAmbient = GL.GetUniformLocation(_program, "uAmbient");
        _uTexture = GL.GetUniformLocation(_program, "uTexture");
        _uNormalMap = GL.GetUniformLocation(_program, "uNormalMap");
        _uNormalStrength = GL.GetUniformLocation(_program, "uNormalStrength");
        _uTint = GL.GetUniformLocation(_program, "uTint");
        _uBouncePos = GL.GetUniformLocation(_program, "uBouncePos");
        _uBounceDiffuse = GL.GetUniformLocation(_program, "uBounceDiffuse");
        _uBounceAmbient = GL.GetUniformLocation(_program, "uBounceAmbient");

        Console.WriteLine(
            $"[ShadowShader] linked={_program} pos={_uLightPos} diff={_uLightDiffuse} amb={_uLightAmbient} ball={_uBallPos} radius={_uBallRadius} ambient={_uAmbient} tex={_uTexture} normalMap={_uNormalMap} normalStr={_uNormalStrength} tint={_uTint} bounce={_uBouncePos}");

        _ready = true;
    }

    private static void CheckShader(int shader, string label)
    {
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int ok);
        string log = GL.GetShaderInfoLog(shader);
        if (ok == 0)
            Debug.Fail($"ShadowShader {label} compile failed:\n{log}");
        else
            Console.WriteLine($"[ShadowShader] {label} OK{(string.IsNullOrEmpty(log) ? "" : $" warn: {log}")}");
    }

    private static void CheckProgram(int program)
    {
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int ok);
        string log = GL.GetProgramInfoLog(program);
        if (ok == 0)
            Debug.Fail($"ShadowShader link failed:\n{log}");
        else
            Console.WriteLine($"[ShadowShader] program OK (id={program}){(string.IsNullOrEmpty(log) ? "" : $" warn: {log}")}");
    }

    // ── Per-frame setup ─────────────────────────────────────────────────

    public void Begin(float flicker,
        float ballX, float ballY, float ballZ, float ballRadius,
        float[] lightPositions, int lightCount,
        float camX, float camY, float camZ)
    {
        if (!_ready) return;

        int totalLights = lightPositions.Length / 4;
        if (totalLights == 0) return;

        // Sort lights by distance to camera — nearest get shader slots
        EnsureBuf(ref _sortOrder, totalLights);
        EnsureBuf(ref _sortDists, totalLights);

        for (int i = 0; i < totalLights; i++)
        {
            _sortOrder[i] = i;
            float dx = lightPositions[i * 4] - camX;
            float dy = lightPositions[i * 4 + 1] - camY;
            float dz = lightPositions[i * 4 + 2] - camZ;
            _sortDists[i] = dx * dx + dy * dy + dz * dz;
        }

        int pick = Math.Min(MaxLights, totalLights);
        for (int i = 0; i < pick; i++)
        {
            int best = i;
            for (int j = i + 1; j < totalLights; j++)
                if (_sortDists[j] < _sortDists[best])
                    best = j;

            if (best != i)
            {
                (_sortDists[i], _sortDists[best]) = (_sortDists[best], _sortDists[i]);
                (_sortOrder[i], _sortOrder[best]) = (_sortOrder[best], _sortOrder[i]);
            }
        }

        GL.UseProgram(_program);

        // Light positions — nearest first, unused slots far away (atten → 0)
        for (int i = 0; i < MaxLights; i++)
        {
            if (i < pick)
            {
                int idx = _sortOrder[i];
                _lightPosBuf[i * 3] = lightPositions[idx * 4];
                _lightPosBuf[i * 3 + 1] = lightPositions[idx * 4 + 1];
                _lightPosBuf[i * 3 + 2] = lightPositions[idx * 4 + 2];
            }
            else
            {
                _lightPosBuf[i * 3] = 0f;
                _lightPosBuf[i * 3 + 1] = 10000f;
                _lightPosBuf[i * 3 + 2] = 0f;
            }
        }

        GL.Uniform3(_uLightPos, MaxLights, _lightPosBuf);

        // Diffuse
        float rD = 0.85f * flicker, gD = 0.80f * flicker, bD = 0.62f * flicker;
        for (int i = 0; i < MaxLights; i++)
        {
            if (i < pick)
            {
                _lightDiffBuf[i * 3] = rD;
                _lightDiffBuf[i * 3 + 1] = gD;
                _lightDiffBuf[i * 3 + 2] = bD;
            }
            else
            {
                _lightDiffBuf[i * 3] = 0f;
                _lightDiffBuf[i * 3 + 1] = 0f;
                _lightDiffBuf[i * 3 + 2] = 0f;
            }
        }

        GL.Uniform3(_uLightDiffuse, MaxLights, _lightDiffBuf);

        // Ambient
        float rA = PerLightAmbR * flicker, gA = PerLightAmbG * flicker, bA = PerLightAmbB * flicker;
        for (int i = 0; i < MaxLights; i++)
        {
            if (i < pick)
            {
                _lightAmbBuf[i * 3] = rA;
                _lightAmbBuf[i * 3 + 1] = gA;
                _lightAmbBuf[i * 3 + 2] = bA;
            }
            else
            {
                _lightAmbBuf[i * 3] = 0f;
                _lightAmbBuf[i * 3 + 1] = 0f;
                _lightAmbBuf[i * 3 + 2] = 0f;
            }
        }

        GL.Uniform3(_uLightAmbient, MaxLights, _lightAmbBuf);

        GL.Uniform3(_uBallPos, ballX, ballY, ballZ);
        GL.Uniform1(_uBallRadius, ballRadius);

        // Global ambient
        GL.Uniform3(_uAmbient, 0.02f, 0.018f, 0.012f);

        GL.Uniform1(_uTexture, 0);
        GL.Uniform1(_uNormalMap, 1);
        GL.Uniform1(_uNormalStrength, 0f); // off by default, EnableNormalMap turns on

        GL.Uniform3(_uTint, 1f, 1f, 1f);

        // Bounce light from below (LIGHT7)
        GL.Uniform3(_uBouncePos, 0f, -12f, 0f);
        GL.Uniform3(_uBounceDiffuse, 0.08f, 0.10f, 0.06f);
        GL.Uniform3(_uBounceAmbient, 0.01f, 0.015f, 0.01f);

        GL.Disable(EnableCap.Lighting);
        GL.Disable(EnableCap.ColorMaterial);

        _normalMapActive = false;
    }

    public void SetTint(float r, float g, float b)
    {
        if (!_ready) return;
        GL.Uniform3(_uTint, r, g, b);
    }

    public void EnableNormalMap(GlTexture? normalTex)
    {
        if (!_ready) return;
        GL.ActiveTexture(TextureUnit.Texture1);
        if (normalTex != null)
        {
            GL.BindTexture(TextureTarget.Texture2D, normalTex.Id);
            GL.Uniform1(_uNormalStrength, 1.2f);
            _normalMapActive = true;
        }
        else
        {
            GL.BindTexture(TextureTarget.Texture2D, 0);
            GL.Uniform1(_uNormalStrength, 0f);
            _normalMapActive = false;
        }

        GL.ActiveTexture(TextureUnit.Texture0);
    }

    public void DisableNormalMap()
    {
        if (!_ready || !_normalMapActive) return;
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.Uniform1(_uNormalStrength, 0f);
        _normalMapActive = false;
    }

    public void End()
    {
        if (!_ready) return;
        if (_normalMapActive) DisableNormalMap();
        GL.UseProgram(0);
        GL.Enable(EnableCap.Lighting);
        GL.Enable(EnableCap.ColorMaterial);
        GL.ColorMaterial(TriangleFace.Front, ColorMaterialParameter.AmbientAndDiffuse);
    }

    public bool Ready => _ready;

    private static void EnsureBuf(ref int[] buf, int needed)
    {
        if (buf.Length < needed)
            buf = new int[needed];
    }

    private static void EnsureBuf(ref float[] buf, int needed)
    {
        if (buf.Length < needed)
            buf = new float[needed];
    }
}