using Balls4.Backrooms.Rendering;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Человекоподобная тёмная фигура со светящимися красными глазами.
/// VBO/VAO геометрия, шейдерная отрисовка через EntityShader.
/// </summary>
internal sealed class WatcherEntity : HorrorEntity
{
    private int _bodyVbo;
    private int _bodyVao;
    private int _bodyVertexCount;
    private int _eyeVbo;
    private int _eyeVao;
    private int _eyeVertexCount;
    private bool _initialized;

    private EntityShader? _shader;

    public override float GetDissolveThreshold() => 1.5f;
    public override float GetGazeThreshold() => 3.5f;
    public override float GetChargeSpeed() => 120f;

    private const float D = 0.2f;

    public void SetShader(EntityShader shader) => _shader = shader;

    public override void OnInitialize()
    {
        if (_initialized) return;
        _initialized = true;

        BuildBodyVbo();
        BuildEyeVbo();
    }

    // ── VBO compilation ──────────────────────────────────────────────

    private void BuildBodyVbo()
    {
        var buf = new List<float>();

        float headBW = 0.25f, headTW = 0.1f;
        float headBot = 3.1f, headTop = 3.9f;
        EmitExtrudedQuad(buf, -headBW, headBot, headBW, headBot + 0.1f);
        EmitExtrudedQuad(buf, -headBW, headBot, -headTW, headTop);
        EmitExtrudedQuad(buf, headTW, headTop, headBW, headBot);
        EmitExtrudedQuad(buf, -headTW, headTop, headTW, headTop + 0.15f);

        float torsoTop = 3.1f, torsoBot = 1.7f, torsoHW = 0.3f;
        EmitExtrudedQuad(buf, -torsoHW, torsoBot, torsoHW, torsoTop);

        EmitArmVbo(buf, -torsoHW, torsoTop, 1.5f);
        EmitArmVbo(buf, torsoHW, torsoTop, 1.5f);

        EmitLegVbo(buf, -0.15f, torsoBot, 1.8f);
        EmitLegVbo(buf, 0.15f, torsoBot, 1.8f);

        _bodyVertexCount = buf.Count / 6;
        float[] data = buf.ToArray();
        _bodyVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _bodyVbo);
        GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, data, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        _bodyVao = CreatePosNormalVao(_bodyVbo);
    }

    private void BuildEyeVbo()
    {
        var buf = new List<float>();
        float w = 0.08f, h = 0.06f, y = 3.45f, sp = 0.12f, ez = D + 0.03f;
        float nx = 0f, ny = 0f, nz = 1f;

        // Left eye
        EmitVert(buf, -sp - w, y - h, ez, nx, ny, nz);
        EmitVert(buf, -sp + w, y - h, ez, nx, ny, nz);
        EmitVert(buf, -sp + w, y + h, ez, nx, ny, nz);
        EmitVert(buf, -sp - w, y - h, ez, nx, ny, nz);
        EmitVert(buf, -sp + w, y + h, ez, nx, ny, nz);
        EmitVert(buf, -sp - w, y + h, ez, nx, ny, nz);

        // Right eye
        EmitVert(buf, sp - w, y - h, ez, nx, ny, nz);
        EmitVert(buf, sp + w, y - h, ez, nx, ny, nz);
        EmitVert(buf, sp + w, y + h, ez, nx, ny, nz);
        EmitVert(buf, sp - w, y - h, ez, nx, ny, nz);
        EmitVert(buf, sp + w, y + h, ez, nx, ny, nz);
        EmitVert(buf, sp - w, y + h, ez, nx, ny, nz);

        _eyeVertexCount = buf.Count / 6;
        float[] data = buf.ToArray();
        _eyeVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _eyeVbo);
        GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, data, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        _eyeVao = CreatePosNormalVao(_eyeVbo);
    }

    private static int CreatePosNormalVao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 24, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 24, 12);
        GL.BindVertexArray(0);
        return vao;
    }

    // ── Vertex helpers: pos3 + normal3 = 6 floats per vertex ──

    private static void EmitVert(List<float> buf, float px, float py, float pz, float nx, float ny, float nz)
    {
        buf.Add(px);
        buf.Add(py);
        buf.Add(pz);
        buf.Add(nx);
        buf.Add(ny);
        buf.Add(nz);
    }

    private static void EmitExtrudedQuad(List<float> buf, float x0, float y0, float x1, float y1)
    {
        // Front (+Z)
        EmitVert(buf, x0, y0, D, 0f, 0f, 1f);
        EmitVert(buf, x1, y0, D, 0f, 0f, 1f);
        EmitVert(buf, x1, y1, D, 0f, 0f, 1f);
        EmitVert(buf, x0, y0, D, 0f, 0f, 1f);
        EmitVert(buf, x1, y1, D, 0f, 0f, 1f);
        EmitVert(buf, x0, y1, D, 0f, 0f, 1f);

        // Back (-Z)
        EmitVert(buf, x1, y0, -D, 0f, 0f, -1f);
        EmitVert(buf, x0, y0, -D, 0f, 0f, -1f);
        EmitVert(buf, x0, y1, -D, 0f, 0f, -1f);
        EmitVert(buf, x1, y0, -D, 0f, 0f, -1f);
        EmitVert(buf, x0, y1, -D, 0f, 0f, -1f);
        EmitVert(buf, x1, y1, -D, 0f, 0f, -1f);

        // Right (x1)
        if (x1 > x0)
        {
            EmitVert(buf, x1, y0, D, 1f, 0f, 0f);
            EmitVert(buf, x1, y0, -D, 1f, 0f, 0f);
            EmitVert(buf, x1, y1, -D, 1f, 0f, 0f);
            EmitVert(buf, x1, y0, D, 1f, 0f, 0f);
            EmitVert(buf, x1, y1, -D, 1f, 0f, 0f);
            EmitVert(buf, x1, y1, D, 1f, 0f, 0f);
        }

        // Left (x0)
        if (x0 < x1)
        {
            EmitVert(buf, x0, y0, -D, -1f, 0f, 0f);
            EmitVert(buf, x0, y0, D, -1f, 0f, 0f);
            EmitVert(buf, x0, y1, D, -1f, 0f, 0f);
            EmitVert(buf, x0, y0, -D, -1f, 0f, 0f);
            EmitVert(buf, x0, y1, D, -1f, 0f, 0f);
            EmitVert(buf, x0, y1, -D, -1f, 0f, 0f);
        }

        // Top (y1)
        EmitVert(buf, x0, y1, D, 0f, 1f, 0f);
        EmitVert(buf, x1, y1, D, 0f, 1f, 0f);
        EmitVert(buf, x1, y1, -D, 0f, 1f, 0f);
        EmitVert(buf, x0, y1, D, 0f, 1f, 0f);
        EmitVert(buf, x1, y1, -D, 0f, 1f, 0f);
        EmitVert(buf, x0, y1, -D, 0f, 1f, 0f);

        // Bottom (y0)
        EmitVert(buf, x0, y0, -D, 0f, -1f, 0f);
        EmitVert(buf, x1, y0, -D, 0f, -1f, 0f);
        EmitVert(buf, x1, y0, D, 0f, -1f, 0f);
        EmitVert(buf, x0, y0, -D, 0f, -1f, 0f);
        EmitVert(buf, x1, y0, D, 0f, -1f, 0f);
        EmitVert(buf, x0, y0, D, 0f, -1f, 0f);
    }

    private static void EmitArmVbo(List<float> buf, float startX, float topY, float length)
    {
        float bw = 0.075f;
        float tipY = topY - length;
        EmitExtrudedQuad(buf, startX - bw, tipY, startX + bw, topY);
    }

    private static void EmitLegVbo(List<float> buf, float topX, float topY, float length)
    {
        float bw = 0.075f;
        float botY = topY - length;
        EmitExtrudedQuad(buf, topX - bw, botY, topX + bw, topY);
    }

    // ── Draw states ────────────────────────────────────────────────

    public override void DrawIdle(float time, ref Matrix4 baseModel)
    {
        if (_shader != null && _shader.Ready)
        {
            _shader.SetEmissive(0f, 0f, 0f);
            _shader.SetColor(0.03f, 0.03f, 0.04f, Alpha);
            _shader.SetModelMatrix(ref baseModel);
            GL.BindVertexArray(_bodyVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, _bodyVertexCount);
            GL.BindVertexArray(0);

            float pulse = 0.7f + 0.3f * MathF.Sin(time * 2f);
            float eyeR = 0.8f * pulse;
            _shader.SetEmissive(eyeR, 0f, 0f);
            _shader.SetColor(eyeR, 0f, 0f, Alpha);
            GL.BindVertexArray(_eyeVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, _eyeVertexCount);
            GL.BindVertexArray(0);
        }
    }

    public override void DrawWatched(float time, float gazeProgress, ref Matrix4 baseModel)
    {
        if (_shader != null && _shader.Ready)
        {
            float jitter = 0.05f + 0.1f * gazeProgress;
            float jx = (Random.Shared.NextSingle() * 2f - 1f) * jitter;
            float jy = (Random.Shared.NextSingle() * 2f - 1f) * jitter * 0.5f;
            float scale = 1f + 0.1f * gazeProgress;
            // Jitter: Scale then Translate in local space, then baseModel positions it
            // OpenTK row-major: jitterLocal=S*T → GPU sees T_col*S_col → GLSL T*S (translate after scale)
            Matrix4 jitterLocal = Matrix4.CreateScale(scale, scale, scale)
                                  * Matrix4.CreateTranslation(jx, jy, 0f);
            Matrix4 model = jitterLocal * baseModel;
            _shader.SetModelMatrix(ref model);

            float alphaFlicker = 0.7f + 0.3f * Random.Shared.NextSingle();
            _shader.SetEmissive(0f, 0f, 0f);
            _shader.SetColor(0.03f, 0.03f, 0.04f, Alpha * alphaFlicker);
            GL.BindVertexArray(_bodyVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, _bodyVertexCount);
            GL.BindVertexArray(0);

            float pulseAmp = 0.3f + 0.7f * gazeProgress;
            float pulse = 1f - pulseAmp + pulseAmp * (0.5f + 0.5f * MathF.Sin(time * (2f + 6f * gazeProgress)));
            float eyeR = 1.0f * pulse, eyeG = 0.1f * pulse;
            _shader.SetEmissive(eyeR, eyeG, 0f);
            _shader.SetColor(eyeR, eyeG, 0f, Alpha);
            GL.BindVertexArray(_eyeVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, _eyeVertexCount);
            GL.BindVertexArray(0);
        }
    }

    public override void DrawCharging(float time, float chargeProgress, ref Matrix4 baseModel)
    {
        if (_shader != null && _shader.Ready)
        {
            float jx = (Random.Shared.NextSingle() * 2f - 1f) * 0.2f;
            float jy = (Random.Shared.NextSingle() * 2f - 1f) * 0.1f;
            float stretch = 1f + chargeProgress;
            Matrix4 jitterLocal = Matrix4.CreateScale(1f, 1f, stretch)
                                  * Matrix4.CreateTranslation(jx, jy, 0f);
            Matrix4 model = jitterLocal * baseModel;
            _shader.SetModelMatrix(ref model);

            _shader.SetEmissive(0f, 0f, 0f);
            _shader.SetColor(0.03f, 0.03f, 0.04f, Alpha);
            GL.BindVertexArray(_bodyVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, _bodyVertexCount);
            GL.BindVertexArray(0);

            float pulse = 0.7f + 0.3f * MathF.Sin(time * 12f);
            float eyeR = 1.0f * pulse, eyeG = 0.1f * pulse;
            _shader.SetEmissive(eyeR, eyeG, 0f);
            _shader.SetColor(eyeR, eyeG, 0f, Alpha);
            GL.BindVertexArray(_eyeVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, _eyeVertexCount);
            GL.BindVertexArray(0);
        }
    }

    public override void OnTriggerJumpscare()
    {
    }
}