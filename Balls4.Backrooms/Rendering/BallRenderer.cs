using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Отрисовывает мяч. Геометрия в VBO+VAO. Тени через динамический VBO+VAO.
/// </summary>
internal sealed class BallRenderer
{
    private ObjModel? _model;
    private GlTexture? _texture;

    private int _modelVbo;
    private int _modelVao;
    private int _modelVertexCount;
    private bool _vboReady;

    private int _shadowVbo;
    private int _shadowVao;

    private int _shadowVertCount;
    private float[] _shadowBuf = new float[2048 * 7];

    private BallShader? _shader;

    public void SetModel(ObjModel model) => _model = model;
    public void SetTexture(GlTexture texture) => _texture = texture;
    public void SetShader(BallShader shader) => _shader = shader;
    public bool HasModel => _model != null;

    // ── Тени ─────────────────────────────────────────────────────────────────

    public void DrawProjectedShadow(ShadowsArgs args)
    {
        if (args.LightPositions.Length < 4) return;

        float ballX = args.Ball.X, ballY = args.Ball.Y, ballZ = args.Ball.Z;
        if (ballY <= args.FloorY + 0.05f) return;

        int count = args.LightPositions.Length / 4;

        float totalI = 0f;
        args.Entries.Clear();

        for (int i = 0; i < count; i++)
        {
            float lx = args.LightPositions[i * 4];
            float ly = args.LightPositions[i * 4 + 1];
            float lz = args.LightPositions[i * 4 + 2];

            if (ly <= ballY) continue;
            if (args.IsLightBlocked(lx, ly, lz, ballX, ballY, ballZ)) continue;

            float dx = lx - ballX;
            float dy = ly - ballY;
            float dz = lz - ballZ;
            float d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            float atten = 1f / (1f + 0.035f * d + 0.005f * d * d);

            totalI += atten;
            args.Entries.Add((i, atten, d));
        }

        if (totalI < 0.001f) return;

        var washoutBuf = washoutBufPool.Length >= args.Entries.Count
            ? washoutBufPool
            : new float[args.Entries.Count];
        for (int e = 0; e < args.Entries.Count; e++)
        {
            var (li, atten, _) = args.Entries[e];
            float lx = args.LightPositions[li * 4];
            float ly = args.LightPositions[li * 4 + 1];
            float lz = args.LightPositions[li * 4 + 2];
            float t = (args.FloorY - ly) / (ballY - ly);
            float cx = lx + t * (ballX - lx);
            float cz = lz + t * (ballZ - lz);
            washoutBuf[e] = ComputeWashout(cx, args.FloorY, cz, li, atten, args.LightPositions, args.Entries);
        }

        _shadowVertCount = 0;

        const float BaseAlpha = 0.75f;
        const float MinAlpha = 0.02f;

        for (int e = 0; e < args.Entries.Count; e++)
        {
            var (li, atten, d) = args.Entries[e];
            float alpha = BaseAlpha * atten / totalI;
            if (alpha < MinAlpha) continue;

            float lx = args.LightPositions[li * 4];
            float ly = args.LightPositions[li * 4 + 1];
            float lz = args.LightPositions[li * 4 + 2];
            float w = washoutBuf[e];

            AppendFloorShadow(ballX, ballY, ballZ, lx, ly, lz, args.FloorY, alpha * w, args.IsVisible);
            AppendWallShadows(ballX, ballY, ballZ, lx, ly, lz, d, alpha * w, args.NearbyWalls);
        }

        if (_shadowVertCount == 0) return;

        if (_shadowVbo == 0)
            _shadowVbo = GL.GenBuffer();

        int dataSize = _shadowVertCount * 7;
        float[] upload = dataSize == _shadowBuf.Length ? _shadowBuf : _shadowBuf[..dataSize];
        GL.BindBuffer(BufferTarget.ArrayBuffer, _shadowVbo);
        GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, upload, BufferUsageHint.DynamicDraw);

        // Ensure shadow VAO
        if (_shadowVao == 0)
            _shadowVao = GlslUtils.CreateShadowVao(_shadowVbo);

        // Re-upload VAO binding (dynamic VBO content changes each frame)
        GL.BindVertexArray(_shadowVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _shadowVbo);

        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.PolygonOffsetFill);
        GL.PolygonOffset(-2f, -2f);
        GL.DepthMask(false);
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        GL.DrawArrays(PrimitiveType.Triangles, 0, _shadowVertCount);

        GL.Disable(EnableCap.Blend);
        GL.BindVertexArray(0);
        GL.DepthMask(true);
        GL.Disable(EnableCap.PolygonOffsetFill);
        GL.Enable(EnableCap.CullFace);
    }

    public ref struct ShadowsArgs
    {
        public BallPhysics Ball;
        public float[] LightPositions;
        public float FloorY;
        public Func<float, float, float, float, float, float, bool> IsLightBlocked;
        public Func<float, float, float, bool> IsVisible;
        public List<(bool isX, float wallPos, float minY, float maxY, float min1, float max1)> NearbyWalls;
        public List<(int idx, float intensity, float d)> Entries;
    }

    // ── Washout ──────────────────────────────────────────────────────────────

    private static float ComputeWashout(
        float px, float py, float pz,
        int shadowLi, float shadowAtten,
        float[] lightPositions,
        List<(int idx, float intensity, float d)> entries)
    {
        float otherI = 0f;
        for (int e = 0; e < entries.Count; e++)
        {
            int idx = entries[e].idx;
            if (idx == shadowLi) continue;

            float llx = lightPositions[idx * 4];
            float lly = lightPositions[idx * 4 + 1];
            float llz = lightPositions[idx * 4 + 2];

            float dx = llx - px, dy = lly - py, dz = llz - pz;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            float atten = 1f / (1f + 0.035f * dist + 0.005f * dist * dist);
            otherI += atten;
        }

        float raw = shadowAtten / (otherI + shadowAtten);
        return MathF.Sqrt(raw) * raw;
    }

    // ── Тень на полу ────────

    private void AppendFloorShadow(
        float ballX, float ballY, float ballZ,
        float lx, float ly, float lz, float floorY, float alpha,
        Func<float, float, float, bool> isVisible)
    {
        float shadowY = floorY + 0.006f;

        float t = (floorY - ly) / (ballY - ly);
        float scx = lx + t * (ballX - lx);
        float scz = lz + t * (ballZ - lz);

        if (!isVisible(scx, floorY + 0.5f, scz)) return;

        float h = ly - ballY;
        float rMin = World.BallRadius * (ly - floorY) / h;
        float rMaj = MathF.Min(rMin * MathF.Sqrt((lx - ballX) * (lx - ballX) + (lz - ballZ) * (lz - ballZ) + h * h) / h, World.BallRadius * 6f);
        rMin = Math.Clamp(rMin, World.BallRadius * 0.5f, World.BallRadius * 4f);

        float dirX = ballX - lx, dirZ = ballZ - lz;
        float dirLen = MathF.Sqrt(dirX * dirX + dirZ * dirZ);
        if (dirLen > 0.001f)
        {
            dirX /= dirLen;
            dirZ /= dirLen;
        }
        else
        {
            dirX = 1f;
            dirZ = 0f;
        }

        float perpX = -dirZ, perpZ = dirX;

        for (int s = 0; s < Segments; s++)
        {
            float a0 = s * (2f * MathF.PI / Segments);
            float a1 = (s + 1) * (2f * MathF.PI / Segments);
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            EmitShadowVert(scx, shadowY, scz, 0f, 0f, 0f, alpha);
            EmitShadowVert(scx + (dirX * c0 * rMaj + perpX * s0 * rMin), shadowY,
                scz + (dirZ * c0 * rMaj + perpZ * s0 * rMin), 0f, 0f, 0f, alpha);
            EmitShadowVert(scx + (dirX * c1 * rMaj + perpX * s1 * rMin), shadowY,
                scz + (dirZ * c1 * rMaj + perpZ * s1 * rMin), 0f, 0f, 0f, alpha);
        }
    }

    // ── Тени на стенах ──────────────────────────────────────────────────────

    private void AppendWallShadows(
        float ballX, float ballY, float ballZ,
        float lx, float ly, float lz, float d, float alpha,
        List<(bool isX, float wallPos, float minY, float maxY, float min1, float max1)> walls)
    {
        foreach (var wall in walls)
        {
            if (wall.isX)
                AppendShadowOnXWall(ballX, ballY, ballZ, lx, ly, lz, d, alpha, wall);
            else
                AppendShadowOnZWall(ballX, ballY, ballZ, lx, ly, lz, d, alpha, wall);
        }
    }

    private void AppendShadowOnXWall(
        float ballX, float ballY, float ballZ,
        float lx, float ly, float lz, float d, float alpha,
        (bool isX, float wallPos, float minY, float maxY, float min1, float max1) wall)
    {
        float wp = wall.wallPos;
        float distToWall = MathF.Abs(ballX - wp);
        if (distToWall > 5f || distToWall < 0.001f) return;

        float h = MathF.Abs(ballX - lx);
        if (h < 0.001f) return;

        float t = (wp - lx) / (ballX - lx);
        if (t <= 1.001f) return;

        float scy = ly + t * (ballY - ly);
        float scz = lz + t * (ballZ - lz);

        float D = h + distToWall;
        float rMin = World.BallRadius * D / h;
        float rMaj = rMin * d / h;

        rMin = Math.Clamp(rMin, World.BallRadius, World.BallRadius * 6f);
        rMaj = Math.Clamp(rMaj, rMin, World.BallRadius * 12f);

        if (scy + rMaj < wall.minY || scy - rMaj > wall.maxY) return;
        if (scz + rMaj < wall.min1 || scz - rMaj > wall.max1) return;

        float distFade = Math.Clamp(1f - distToWall / 4f, 0.15f, 1f);
        float a = alpha * distFade;
        if (a < 0.015f) return;

        float dirY_raw = ballY - ly, dirZ_raw = ballZ - lz;
        float dirLen = MathF.Sqrt(dirY_raw * dirY_raw + dirZ_raw * dirZ_raw);
        float dirY, dirZ;
        if (dirLen > 0.001f)
        {
            dirY = dirY_raw / dirLen;
            dirZ = dirZ_raw / dirLen;
        }
        else
        {
            dirY = 1f;
            dirZ = 0f;
        }

        float perpY = -dirZ, perpZ = dirY;
        float wx = wp + (ballX > wp ? 0.003f : -0.003f);

        for (int s = 0; s < Segments; s++)
        {
            float a0 = s * (2f * MathF.PI / Segments);
            float a1 = (s + 1) * (2f * MathF.PI / Segments);
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            EmitShadowVert(wx, scy, scz, 0f, 0f, 0f, a);
            EmitShadowVert(wx, scy + (dirY * c0 * rMaj + perpY * s0 * rMin),
                scz + (dirZ * c0 * rMaj + perpZ * s0 * rMin), 0f, 0f, 0f, a);
            EmitShadowVert(wx, scy + (dirY * c1 * rMaj + perpY * s1 * rMin),
                scz + (dirZ * c1 * rMaj + perpZ * s1 * rMin), 0f, 0f, 0f, a);
        }
    }

    private void AppendShadowOnZWall(
        float ballX, float ballY, float ballZ,
        float lx, float ly, float lz, float d, float alpha,
        (bool isX, float wallPos, float minY, float maxY, float min1, float max1) wall)
    {
        float wp = wall.wallPos;
        float distToWall = MathF.Abs(ballZ - wp);
        if (distToWall > 5f || distToWall < 0.001f) return;

        float h = MathF.Abs(ballZ - lz);
        if (h < 0.001f) return;

        float t = (wp - lz) / (ballZ - lz);
        if (t <= 1.001f) return;

        float scx = lx + t * (ballX - lx);
        float scy = ly + t * (ballY - ly);

        float D = h + distToWall;
        float rMin = World.BallRadius * D / h;
        float rMaj = rMin * d / h;

        rMin = Math.Clamp(rMin, World.BallRadius, World.BallRadius * 6f);
        rMaj = Math.Clamp(rMaj, rMin, World.BallRadius * 12f);

        if (scy + rMaj < wall.minY || scy - rMaj > wall.maxY) return;
        if (scx + rMaj < wall.min1 || scx - rMaj > wall.max1) return;

        float distFade = Math.Clamp(1f - distToWall / 4f, 0.15f, 1f);
        float a = alpha * distFade;
        if (a < 0.015f) return;

        float dirY_raw = ballY - ly, dirX_raw = ballX - lx;
        float dirLen = MathF.Sqrt(dirY_raw * dirY_raw + dirX_raw * dirX_raw);
        float dirY, dirX;
        if (dirLen > 0.001f)
        {
            dirY = dirY_raw / dirLen;
            dirX = dirX_raw / dirLen;
        }
        else
        {
            dirY = 1f;
            dirX = 0f;
        }

        float perpY = -dirX, perpX = dirY;
        float wz = wp + (ballZ > wp ? 0.003f : -0.003f);

        for (int s = 0; s < Segments; s++)
        {
            float a0 = s * (2f * MathF.PI / Segments);
            float a1 = (s + 1) * (2f * MathF.PI / Segments);
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            EmitShadowVert(scx, scy, wz, 0f, 0f, 0f, a);
            EmitShadowVert(scx + (dirX * c0 * rMaj + perpX * s0 * rMin),
                scy + (dirY * c0 * rMaj + perpY * s0 * rMin), wz, 0f, 0f, 0f, a);
            EmitShadowVert(scx + (dirX * c1 * rMaj + perpX * s1 * rMin),
                scy + (dirY * c1 * rMaj + perpY * s1 * rMin), wz, 0f, 0f, 0f, a);
        }
    }

    private void EmitShadowVert(float x, float y, float z, float r, float g, float b, float a)
    {
        int idx = _shadowVertCount * 7;
        if (idx + 7 > _shadowBuf.Length)
            Array.Resize(ref _shadowBuf, _shadowBuf.Length * 2);

        _shadowBuf[idx] = x;
        _shadowBuf[idx + 1] = y;
        _shadowBuf[idx + 2] = z;
        _shadowBuf[idx + 3] = r;
        _shadowBuf[idx + 4] = g;
        _shadowBuf[idx + 5] = b;
        _shadowBuf[idx + 6] = a;
        _shadowVertCount++;
    }

    // ── Мяч ──────────────────────────────────────────────────────────────────

    public void Draw(BallPhysics ball, ref Matrix4 projMatrix, ref Matrix4 viewMatrix,
        float[] lightPositions, float camX, float camY, float camZ)
    {
        if (_model == null) return;
        EnsureVbo();
        if (_shader == null || !_shader.Ready) return;

        _shader!.Begin(ref projMatrix, ref viewMatrix, lightPositions, lightPositions.Length / 4, camX, camY, camZ);

        Matrix4 model = Matrix4.CreateTranslation(-_model.CenterX, -_model.CenterY, -_model.CenterZ)
                        * Matrix4.CreateScale(_model.Scale * World.BallVisualScale)
                        * ToMatrix4(ball.RotMatrix)
                        * Matrix4.CreateTranslation(ball.X, ball.Y, ball.Z);
        _shader.SetModelMatrix(ref model);

        // Bind ball texture on Texture0
        if (_texture != null)
        {
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, _texture.Id);
        }

        GL.BindVertexArray(_modelVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, _modelVertexCount);

        GL.BindVertexArray(0);

        _shader!.End();
    }

    // ── VBO компиляция ────────────────────────────────────────────────────

    private const int Segments = 16;
    private float[] washoutBufPool = new float[16];

    private void EnsureVbo()
    {
        if (_vboReady || _model == null) return;

        bool useTex = _model.TexCoords.Length > 0;
        var buf = new List<float>();
        foreach (var face in _model.Faces)
        {
            foreach (var (vi, ti) in face)
            {
                if ((uint)vi < (uint)_model.Vertices.Length)
                {
                    var v = _model.Vertices[vi];
                    buf.Add(v[0]);
                    buf.Add(v[1]);
                    buf.Add(v[2]);
                }
                else
                {
                    buf.Add(0f);
                    buf.Add(0f);
                    buf.Add(0f);
                }

                if ((uint)vi < (uint)_model.SmoothedNormals.Length)
                {
                    var n = _model.SmoothedNormals[vi];
                    buf.Add(n[0]);
                    buf.Add(n[1]);
                    buf.Add(n[2]);
                }
                else
                {
                    buf.Add(0f);
                    buf.Add(1f);
                    buf.Add(0f);
                }

                if (useTex && (uint)ti < (uint)_model.TexCoords.Length)
                {
                    var tc = _model.TexCoords[ti];
                    buf.Add(tc[0]);
                    buf.Add(1f - tc[1]);
                }
                else
                {
                    buf.Add(0f);
                    buf.Add(0f);
                }
            }
        }

        float[] data = buf.ToArray();
        _modelVertexCount = data.Length / 8;
        _modelVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _modelVbo);
        GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, data, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        _modelVao = GlslUtils.CreateBallVao(_modelVbo);

        _vboReady = true;
    }

    private static Matrix4 ToMatrix4(float[] m)
    {
        return new Matrix4(
            m[0], m[1], m[2], m[3],
            m[4], m[5], m[6], m[7],
            m[8], m[9], m[10], m[11],
            m[12], m[13], m[14], m[15]);
    }
}