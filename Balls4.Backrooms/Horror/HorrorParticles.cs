using Balls4.Backrooms.Rendering;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Партиклы вокруг хоррор-сущности: тёмный туман + красные искры.
/// CPU-simulated, динамический VBO + шейдер.
/// Fog: billboarded quads (6 вершин на частицу).
/// Sparks: GL_POINTS (1 вершина на частицу, point sprite в шейдере).
/// </summary>
internal sealed class HorrorParticles
{
    private struct Particle
    {
        public float X, Y, Z;
        public float Vx, Vy, Vz;
        public float Life, MaxLife;
        public float Size;
        public float R, G, B, A;
        public bool IsSpark;
    }

    private const int MaxFog = 150;
    private const int MaxSparks = 60;
    private const int TotalMax = MaxFog + MaxSparks;

    private readonly Particle[] _particles = new Particle[TotalMax];
    private int _count;
    private float _spawnAccum;

    // Кэш камеры для биллбординга
    private float _camX, _camZ;

    // Fadeout после исчезновения монстра
    private bool _fadingOut;
    private float _fadeTimer;
    private const float FadeOutDuration = 6f;

    // VBO/VAO для партиклов
    private int _quadVbo;
    private int _quadVao;
    private int _pointVbo;
    private int _pointVao;
    private float[] _quadBuf = new float[MaxFog * 6 * 8]; // 6 verts * (pos3+color4+size1)
    private float[] _pointBuf = new float[MaxSparks * 8]; // 1 vert * (pos3+color4+size1)
    private bool _initialized;

    private ParticleShader? _shader;

    public void SetShader(ParticleShader shader) => _shader = shader;

    /// <summary>Количество живых партиклов.</summary>
    public int ParticleCount => _count;

    /// <summary>Fadeout полностью завершён.</summary>
    public bool IsFadeDone => !_fadingOut && _fadeTimer <= 0f && _count == 0;

    private void EnsureVbo()
    {
        if (_initialized) return;
        _initialized = true;

        _quadVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, _quadBuf.Length * 4, IntPtr.Zero, BufferUsageHint.StreamDraw);
        _quadVao = CreateParticleVao(_quadVbo);

        _pointVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _pointVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, _pointBuf.Length * 4, IntPtr.Zero, BufferUsageHint.StreamDraw);
        _pointVao = CreateParticleVao(_pointVbo);

        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    private static int CreateParticleVao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        // pos3@0, color4@12, size1@28, stride=32
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 32, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 32, 12);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 1, VertexAttribPointerType.Float, false, 32, 28);
        GL.BindVertexArray(0);
        return vao;
    }

    // -- Обновление --------------------------------------------------------

    /// <summary>Запустить fadeout: партиклы затухают 6с без нового спавна.</summary>
    public void StartFadeOut()
    {
        _fadingOut = true;
        _fadeTimer = FadeOutDuration;
    }

    public void Update(float dt, float entityX, float entityY, float entityZ,
        HorrorEntity.HorrorState state, float intensity, float camEyeX, float camEyeZ)
    {
        _camX = camEyeX;
        _camZ = camEyeZ;

        // Убираем мёртвые
        int alive = 0;
        for (int i = 0; i < _count; i++)
        {
            ref var p = ref _particles[i];
            p.Life -= dt;
            if (p.Life > 0f)
            {
                if (alive != i) _particles[alive] = p;
                alive++;
            }
        }

        _count = alive;

        // Fadeout-режим: ускоряем смерть частиц, не спавним новые
        if (_fadingOut)
        {
            _fadeTimer -= dt;
            if (_fadeTimer <= 0f || _count == 0)
            {
                _fadingOut = false;
                _fadeTimer = 0f;
            }

            for (int i = 0; i < _count; i++)
            {
                ref var p = ref _particles[i];
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt;
                p.Z += p.Vz * dt;

                if (p.IsSpark)
                {
                    p.Vy -= 3f * dt;
                    p.Vx *= 0.96f;
                    p.Vz *= 0.96f;
                }
                else
                {
                    p.Vy += 0.25f * dt;
                    p.Size += dt * 0.12f;
                    p.Vx *= 0.97f;
                    p.Vz *= 0.97f;
                }
            }

            return;
        }

        // Спавн — зависит от состояния
        float fogRate = state switch
        {
            HorrorEntity.HorrorState.Idle => 12f,
            HorrorEntity.HorrorState.Watched => 28f * Math.Max(intensity, 0.3f),
            HorrorEntity.HorrorState.Charging => 50f,
            HorrorEntity.HorrorState.Dissolving => 6f,
            _ => 0f
        };

        float sparkRate = state switch
        {
            HorrorEntity.HorrorState.Watched => 8f * Math.Max(intensity, 0.2f),
            HorrorEntity.HorrorState.Charging => 25f,
            _ => 0f
        };

        _spawnAccum += fogRate * dt;
        while (_spawnAccum >= 1f && _count < TotalMax)
        {
            _spawnAccum -= 1f;
            SpawnFog(entityX, entityY, entityZ, state);
        }

        float sparkAccum = sparkRate * dt;
        while (sparkAccum >= 1f && _count < TotalMax)
        {
            sparkAccum -= 1f;
            SpawnSpark(entityX, entityY, entityZ);
        }

        // Физика
        for (int i = 0; i < _count; i++)
        {
            ref var p = ref _particles[i];
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            p.Z += p.Vz * dt;

            if (p.IsSpark)
            {
                p.Vy -= 3f * dt;
                p.Vx *= 0.96f;
                p.Vz *= 0.96f;
            }
            else
            {
                p.Vy += 0.25f * dt;
                p.Size += dt * 0.12f;
                p.Vx *= 0.97f;
                p.Vz *= 0.97f;
            }
        }
    }

    private void SpawnFog(float ex, float ey, float ez, HorrorEntity.HorrorState state)
    {
        float angle = Random.Shared.NextSingle() * MathF.PI * 2f;
        float radius = 0.3f + Random.Shared.NextSingle() * 1.0f;
        float heightOff = Random.Shared.NextSingle() * 3.2f;

        float r, g, b;
        if (state == HorrorEntity.HorrorState.Charging)
        {
            r = 0.25f + Random.Shared.NextSingle() * 0.15f;
            g = 0.03f;
            b = 0.15f + Random.Shared.NextSingle() * 0.12f;
        }
        else
        {
            r = 0.10f + Random.Shared.NextSingle() * 0.08f;
            g = 0.03f;
            b = 0.15f + Random.Shared.NextSingle() * 0.10f;
        }

        _particles[_count++] = new Particle
        {
            X = ex + MathF.Cos(angle) * radius,
            Y = ey + heightOff,
            Z = ez + MathF.Sin(angle) * radius,
            Vx = MathF.Cos(angle) * 0.25f,
            Vy = 0.08f + Random.Shared.NextSingle() * 0.12f,
            Vz = MathF.Sin(angle) * 0.25f,
            Life = 2.0f + Random.Shared.NextSingle() * 2.5f,
            MaxLife = 4.5f,
            Size = 0.25f + Random.Shared.NextSingle() * 0.35f,
            R = r, G = g, B = b,
            A = 0.7f,
            IsSpark = false
        };
    }

    private void SpawnSpark(float ex, float ey, float ez)
    {
        float angle = Random.Shared.NextSingle() * MathF.PI * 2f;
        float speed = 1.5f + Random.Shared.NextSingle() * 3.5f;
        float heightOff = 1f + Random.Shared.NextSingle() * 2.5f;

        _particles[_count++] = new Particle
        {
            X = ex + (Random.Shared.NextSingle() - 0.5f) * 0.5f,
            Y = ey + heightOff,
            Z = ez + (Random.Shared.NextSingle() - 0.5f) * 0.5f,
            Vx = MathF.Cos(angle) * speed,
            Vy = 0.5f + Random.Shared.NextSingle() * 3f,
            Vz = MathF.Sin(angle) * speed,
            Life = 0.5f + Random.Shared.NextSingle() * 1f,
            MaxLife = 1.5f,
            Size = 1f,
            R = 1f,
            G = 0.1f + Random.Shared.NextSingle() * 0.15f,
            B = 0f,
            A = 1f,
            IsSpark = true
        };
    }

    // -- Рендеринг ---------------------------------------------------------

    public void Draw(float time, ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
    {
        if (_count == 0) return;

        EnsureVbo();

        bool useShader = _shader != null && _shader.Ready;

        GL.Enable(EnableCap.DepthTest);
        GL.DepthMask(false);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.Blend);

        if (useShader)
            _shader!.Begin(ref projMatrix, ref viewMatrix);

        // -- Туманные спрайты (billboarded triangles) --

        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);

        int quadVerts = 0;
        for (int i = 0; i < _count; i++)
        {
            ref var p = ref _particles[i];
            if (p.IsSpark) continue;

            float fade = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            float fadeIn = Math.Clamp(1f - fade, 0f, 1f);
            fadeIn = 1f - fadeIn * fadeIn;
            float alpha = p.A * fade * fadeIn;

            if (_fadingOut)
                alpha *= Math.Clamp(_fadeTimer / FadeOutDuration, 0f, 1f);

            if (alpha < 0.005f) continue;

            float flicker = 0.85f + 0.15f * MathF.Sin(time * 6f + i * 2.1f);
            alpha *= flicker;

            // Premultiplied alpha color
            float cr = p.R * alpha;
            float cg = p.G * alpha;
            float cb = p.B * alpha;

            // Billboard: правый вектор перпендикулярно направлению на камеру
            float toCamX = _camX - p.X;
            float toCamZ = _camZ - p.Z;
            float toCamLen = MathF.Sqrt(toCamX * toCamX + toCamZ * toCamZ);
            if (toCamLen < 0.001f) toCamLen = 1f;
            float rightX = -toCamZ / toCamLen;
            float rightZ = toCamX / toCamLen;

            float s = p.Size;

            // 4 corner positions: bottom-left, bottom-right, top-right, top-left
            float blX = p.X - rightX * s, blY = p.Y - s, blZ = p.Z - rightZ * s;
            float brX = p.X + rightX * s, brY = p.Y - s, brZ = p.Z + rightZ * s;
            float trX = p.X + rightX * s, trY = p.Y + s, trZ = p.Z + rightZ * s;
            float tlX = p.X - rightX * s, tlY = p.Y + s, tlZ = p.Z - rightZ * s;

            // Triangle 1: BL, BR, TR
            int off = quadVerts * 8;
            _quadBuf[off] = blX;
            _quadBuf[off + 1] = blY;
            _quadBuf[off + 2] = blZ;
            _quadBuf[off + 3] = cr;
            _quadBuf[off + 4] = cg;
            _quadBuf[off + 5] = cb;
            _quadBuf[off + 6] = alpha;
            _quadBuf[off + 7] = s;
            off += 8;
            _quadBuf[off] = brX;
            _quadBuf[off + 1] = brY;
            _quadBuf[off + 2] = brZ;
            _quadBuf[off + 3] = cr;
            _quadBuf[off + 4] = cg;
            _quadBuf[off + 5] = cb;
            _quadBuf[off + 6] = alpha;
            _quadBuf[off + 7] = s;
            off += 8;
            _quadBuf[off] = trX;
            _quadBuf[off + 1] = trY;
            _quadBuf[off + 2] = trZ;
            _quadBuf[off + 3] = cr;
            _quadBuf[off + 4] = cg;
            _quadBuf[off + 5] = cb;
            _quadBuf[off + 6] = alpha;
            _quadBuf[off + 7] = s;
            off += 8;

            // Triangle 2: BL, TR, TL
            _quadBuf[off] = blX;
            _quadBuf[off + 1] = blY;
            _quadBuf[off + 2] = blZ;
            _quadBuf[off + 3] = cr;
            _quadBuf[off + 4] = cg;
            _quadBuf[off + 5] = cb;
            _quadBuf[off + 6] = alpha;
            _quadBuf[off + 7] = s;
            off += 8;
            _quadBuf[off] = trX;
            _quadBuf[off + 1] = trY;
            _quadBuf[off + 2] = trZ;
            _quadBuf[off + 3] = cr;
            _quadBuf[off + 4] = cg;
            _quadBuf[off + 5] = cb;
            _quadBuf[off + 6] = alpha;
            _quadBuf[off + 7] = s;
            off += 8;
            _quadBuf[off] = tlX;
            _quadBuf[off + 1] = tlY;
            _quadBuf[off + 2] = tlZ;
            _quadBuf[off + 3] = cr;
            _quadBuf[off + 4] = cg;
            _quadBuf[off + 5] = cb;
            _quadBuf[off + 6] = alpha;
            _quadBuf[off + 7] = s;

            quadVerts += 6;
        }

        if (quadVerts > 0)
        {
            if (useShader) _shader!.SetQuadMode();

            GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, quadVerts * 32, _quadBuf);
            GL.BindVertexArray(_quadVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, quadVerts);
            GL.BindVertexArray(0);
        }

        // -- Искры (point sprites) --

        int pointVerts = 0;
        for (int i = 0; i < _count; i++)
        {
            ref var p = ref _particles[i];
            if (!p.IsSpark) continue;

            float fade = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            float alpha = fade * p.A;

            if (_fadingOut)
                alpha *= Math.Clamp(_fadeTimer / FadeOutDuration, 0f, 1f);

            int off = pointVerts * 8;
            _pointBuf[off] = p.X;
            _pointBuf[off + 1] = p.Y;
            _pointBuf[off + 2] = p.Z;
            _pointBuf[off + 3] = p.R * alpha;
            _pointBuf[off + 4] = p.G * alpha;
            _pointBuf[off + 5] = p.B;
            _pointBuf[off + 6] = alpha;
            _pointBuf[off + 7] = 5f; // point size

            pointVerts++;
        }

        if (pointVerts > 0)
        {
            if (useShader) _shader!.SetPointMode();

            GL.BindBuffer(BufferTarget.ArrayBuffer, _pointVbo);
            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, pointVerts * 32, _pointBuf);
            GL.BindVertexArray(_pointVao);
            GL.DrawArrays(PrimitiveType.Points, 0, pointVerts);
            GL.BindVertexArray(0);
        }

        if (useShader)
            _shader!.End();

        GL.DepthMask(true);
        GL.Enable(EnableCap.CullFace);
    }
}