using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Шейдер мяча: текстура + per-pixel освещение от 7 ближайших ламп.
/// </summary>
internal sealed class BallShader
{
    private int _program;
    private bool _ready;

    private int _uProj;
    private int _uView;
    private int _uModel;
    private int _uTexture;
    private int _uLightPos;
    private int _uLightDiffuse;
    private int _uLightAmbient;
    private int _uAmbient;

    private const int MaxLights = 7;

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
                                   uniform vec3 uLightPos[7];
                                   uniform vec3 uLightDiffuse[7];
                                   uniform vec3 uLightAmbient[7];
                                   uniform vec3 uAmbient;

                                   in vec3 vWorldPos;
                                   in vec3 vNormal;
                                   in vec2 vTexCoord;

                                   out vec4 FragColor;

                                   void main()
                                   {
                                       vec3 N = normalize(vNormal);
                                       vec3 color = uAmbient * 3.0;  // bright enough to see

                                       for (int i = 0; i < 7; i++)
                                       {
                                           vec3 L = uLightPos[i] - vWorldPos;
                                           float d = length(L);
                                           float atten = 1.0 / (1.0 + 0.045 * d + 0.008 * d * d);
                                           float diff = max(dot(N, normalize(L)), 0.0);
                                           color += diff * atten * uLightDiffuse[i];
                                           color += atten * uLightAmbient[i];
                                       }

                                       vec4 tex = texture(uTexture, vTexCoord);
                                       FragColor = vec4(color * tex.rgb, 1.0);
                                   }
                                   """;

    public void Initialize()
    {
        if (_ready) return;

        _program = GlslUtils.BuildProgram(VertSrc, FragSrc);

        GL.GetProgram(_program, GetProgramParameterName.LinkStatus, out int linkedInt);
        if (linkedInt == 0)
        {
            Console.WriteLine("[BallShader] FAILED");
            return;
        }

        _uProj = GL.GetUniformLocation(_program, "uProj");
        _uView = GL.GetUniformLocation(_program, "uView");
        _uModel = GL.GetUniformLocation(_program, "uModel");
        _uTexture = GL.GetUniformLocation(_program, "uTexture");
        _uLightPos = GL.GetUniformLocation(_program, "uLightPos[0]");
        _uLightDiffuse = GL.GetUniformLocation(_program, "uLightDiffuse[0]");
        _uLightAmbient = GL.GetUniformLocation(_program, "uLightAmbient[0]");
        _uAmbient = GL.GetUniformLocation(_program, "uAmbient");

        Console.WriteLine($"[BallShader] OK prog={_program}");
        _ready = true;
    }

    public void Begin(ref Matrix4 projMatrix, ref Matrix4 viewMatrix,
        float[] lightPositions, int lightCount,
        float camX, float camY, float camZ)
    {
        if (!_ready) return;
        GL.UseProgram(_program);

        GlslUtils.UniformMatrix4(_uProj, ref projMatrix);
        GlslUtils.UniformMatrix4(_uView, ref viewMatrix);

        // Sort + pick nearest 7
        int totalLights = lightPositions.Length / 4;
        Span<int> order = stackalloc int[totalLights];
        Span<float> dists = stackalloc float[totalLights];
        for (int i = 0; i < totalLights; i++)
        {
            order[i] = i;
            float dx = lightPositions[i * 4] - camX;
            float dy = lightPositions[i * 4 + 1] - camY;
            float dz = lightPositions[i * 4 + 2] - camZ;
            dists[i] = dx * dx + dy * dy + dz * dz;
        }

        int pick = Math.Min(MaxLights, totalLights);
        for (int i = 0; i < pick; i++)
        {
            int best = i;
            for (int j = i + 1; j < totalLights; j++)
                if (dists[j] < dists[best])
                    best = j;
            if (best != i)
            {
                (dists[i], dists[best]) = (dists[best], dists[i]);
                (order[i], order[best]) = (order[best], order[i]);
            }
        }

        float flicker = 0.88f + 0.12f * MathF.Sin(camX * 11.7f);
        float[] posBuf = new float[MaxLights * 3];
        float[] diffBuf = new float[MaxLights * 3];
        float[] ambBuf = new float[MaxLights * 3];
        float rD = 1.05f * flicker, gD = 1.00f * flicker, bD = 0.78f * flicker;

        for (int i = 0; i < MaxLights; i++)
        {
            if (i < pick)
            {
                int idx = order[i];
                posBuf[i * 3] = lightPositions[idx * 4];
                posBuf[i * 3 + 1] = lightPositions[idx * 4 + 1];
                posBuf[i * 3 + 2] = lightPositions[idx * 4 + 2];
                diffBuf[i * 3] = rD;
                diffBuf[i * 3 + 1] = gD;
                diffBuf[i * 3 + 2] = bD;
                ambBuf[i * 3] = 0.008f * flicker;
                ambBuf[i * 3 + 1] = 0.007f * flicker;
                ambBuf[i * 3 + 2] = 0.005f * flicker;
            }
            else
            {
                posBuf[i * 3 + 1] = 10000f;
            }
        }

        GL.Uniform3(_uLightPos, MaxLights, posBuf);
        GL.Uniform3(_uLightDiffuse, MaxLights, diffBuf);
        GL.Uniform3(_uLightAmbient, MaxLights, ambBuf);
        GL.Uniform3(_uAmbient, 0.008f, 0.007f, 0.005f);
        GL.Uniform1(_uTexture, 0);
    }

    public void SetModelMatrix(ref Matrix4 model)
    {
        if (!_ready) return;
        GlslUtils.UniformMatrix4(_uModel, ref model);
    }

    public void End()
    {
        if (!_ready) return;
        GL.UseProgram(0);
    }

    public bool Ready => _ready;
}