using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// GLSL 460 core: per-pixel освещение + аналитические тени от мяча + normal mapping + vertex AO.
/// </summary>
internal sealed class ShadowShader
{
    private int _program;
    private bool _ready;

    private int _uProj;
    private int _uView;
    private int _uModel;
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
    private int _uAOStrength;

    private readonly float[] _lightPosBuf = new float[15 * 3];
    private readonly float[] _lightDiffBuf = new float[15 * 3];
    private readonly float[] _lightAmbBuf = new float[15 * 3];

    private int[] _sortOrder = [];
    private float[] _sortDists = [];

    private bool _normalMapActive;

    private const float PerLightAmbR = 0.008f;
    private const float PerLightAmbG = 0.007f;
    private const float PerLightAmbB = 0.005f;

    private const int MaxLights = 15;

    private const string VertSrc = """
                                   #version 460 core
                                   layout(location = 0) in vec3 aPos;
                                   layout(location = 1) in vec3 aNormal;
                                   layout(location = 2) in vec3 aTexCoordAO;

                                   uniform mat4 uProj;
                                   uniform mat4 uView;
                                   uniform mat4 uModel;

                                   out vec3 vWorldPos;
                                   out vec3 vNormal;
                                   out vec2 vTexCoord;
                                   out float vAO;

                                   void main()
                                   {
                                       vec4 worldPos = uModel * vec4(aPos, 1.0);
                                       vWorldPos = worldPos.xyz;
                                       vNormal = mat3(uModel) * aNormal;
                                       vTexCoord = aTexCoordAO.xy;
                                       vAO = aTexCoordAO.z;
                                       gl_Position = uProj * uView * worldPos;
                                   }
                                   """;

    private const string FragSrc = """
                                   #version 460 core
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
                                   uniform float uAOStrength;

                                   in vec3 vWorldPos;
                                   in vec3 vNormal;
                                   in vec2 vTexCoord;
                                   in float vAO;

                                   out vec4 FragColor;

                                   void main()
                                   {
                                       vec3 N = normalize(vNormal);

                                       if (uNormalStrength > 0.0)
                                       {
                                           vec3 nm = texture(uNormalMap, vTexCoord).rgb;
                                           nm = nm * 2.0 - 1.0;
                                           vec3 perturbed = N + nm.x * vec3(1.0, 0.0, 0.0)
                                               + nm.z * vec3(0.0, 0.0, 1.0)
                                               + (nm.y - 0.0) * N;
                                           N = normalize(mix(N, normalize(perturbed), uNormalStrength));
                                       }

                                       vec3 litDiffuse = vec3(0.0);
                                       vec3 litAmbient = vec3(0.0);
                                       vec3 shadowedDiffuse = vec3(0.0);
                                       float totalI = 0.001;
                                       float shadowI = 0.0;

                                       for (int i = 0; i < 15; i++)
                                       {
                                           vec3 L = uLightPos[i] - vWorldPos;
                                           float d = length(L);
                                           float atten = 1.0 / (1.0 + 0.045 * d + 0.008 * d * d);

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

                                       float shadowFactor = shadowI / totalI;
                                       shadowFactor *= shadowFactor;

                                       vec3 color = uAmbient + litDiffuse + litAmbient - shadowedDiffuse * shadowFactor;
                                       color = max(color, uAmbient * 0.5);

                                       {
                                           vec3 L = uBouncePos - vWorldPos;
                                           float d = length(L);
                                           float atten = 1.0 / (1.0 + 0.07 * d + 0.015 * d * d);
                                           float diff = max(dot(N, normalize(L)), 0.0);
                                           color += diff * atten * uBounceDiffuse;
                                           color += atten * uBounceAmbient;
                                       }

                                       vec4 tex = texture(uTexture, vTexCoord);

                                       color *= mix(1.0, vAO, uAOStrength);

                                       FragColor = vec4(color * uTint * tex.rgb, 1.0);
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
            Console.WriteLine("[ShadowShader] FAILED");
            return;
        }

        _uProj = GL.GetUniformLocation(_program, "uProj");
        _uView = GL.GetUniformLocation(_program, "uView");
        _uModel = GL.GetUniformLocation(_program, "uModel");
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
        _uAOStrength = GL.GetUniformLocation(_program, "uAOStrength");

        Console.WriteLine($"[ShadowShader] OK prog={_program}");
        _ready = true;
    }

    public void Begin(ref Matrix4 projMatrix, ref Matrix4 viewMatrix,
        float flicker,
        float ballX, float ballY, float ballZ, float ballRadius,
        float[] lightPositions, int lightCount,
        float camX, float camY, float camZ)
    {
        if (!_ready) return;

        int totalLights = lightPositions.Length / 4;
        if (totalLights == 0) return;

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

        GlslUtils.UniformMatrix4(_uProj, ref projMatrix);
        GlslUtils.UniformMatrix4(_uView, ref viewMatrix);
        Matrix4 identity = Matrix4.Identity;
        GlslUtils.UniformMatrix4(_uModel, ref identity);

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

        float rD = 1.05f * flicker, gD = 1.00f * flicker, bD = 0.78f * flicker;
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
        GL.Uniform3(_uAmbient, 0.008f, 0.007f, 0.005f);
        GL.Uniform1(_uTexture, 0);
        GL.Uniform1(_uNormalMap, 1);
        GL.Uniform1(_uNormalStrength, 0f);
        GL.Uniform3(_uTint, 1f, 1f, 1f);
        GL.Uniform3(_uBouncePos, 0f, -12f, 0f);
        GL.Uniform3(_uBounceDiffuse, 0.04f, 0.05f, 0.03f);
        GL.Uniform3(_uBounceAmbient, 0.006f, 0.008f, 0.005f);
        GL.Uniform1(_uAOStrength, 0.75f);

        _normalMapActive = false;
    }

    public void SetTint(float r, float g, float b)
    {
        if (!_ready) return;
        GL.Uniform3(_uTint, r, g, b);
    }

    public void SetModelMatrix(ref Matrix4 model)
    {
        if (!_ready) return;
        GlslUtils.UniformMatrix4(_uModel, ref model);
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