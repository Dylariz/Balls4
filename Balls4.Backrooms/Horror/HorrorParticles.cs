using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Партиклы вокруг хоррор-сущности: тёмный туман + красные искры.
/// CPU-simulated, billboarded quads для тумана, GL_POINTS для искр.
/// Depth test включён (чтение), DepthMask отключён (запись) —
/// частицы перекрываются стенами, но не закрывают друг друга.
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

    // -- Обновление --------------------------------------------------------

    /// <summary>Запустить fadeout: партиклы затухают 6с без нового спавна.</summary>
    public void StartFadeOut()
    {
        _fadingOut = true;
        _fadeTimer = FadeOutDuration;
    }

    public bool IsFullyFadedOut => _fadingOut && _fadeTimer <= 0f;

    /// <summary>Фейдтаймер истёк (партиклы ещё догорают, но новые не спавнятся).</summary>
    public bool HasFadeTimerExpired => !_fadingOut && _fadeTimer <= 0f && _count > 0;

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

            // Физика (ветки дублируются ниже намеренно — fadeout путь короткий)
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
            SpawnSpark(entityX, entityY, entityZ, state);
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

        // Тёмно-пурпурный/красный туман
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

    private void SpawnSpark(float ex, float ey, float ez, HorrorEntity.HorrorState state)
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

    public void Draw(float time)
    {
        if (_count == 0) return;

        GL.PushAttrib(AttribMask.CurrentBit | AttribMask.EnableBit |
                      AttribMask.PointBit | AttribMask.DepthBufferBit |
                      AttribMask.ColorBufferBit);

        GL.Enable(EnableCap.DepthTest); // читаем depth — стены скрывают партиклы
        GL.DepthMask(false); // не пишем depth — партиклы не перекрывают геометрию
        GL.Disable(EnableCap.Lighting);
        GL.Disable(EnableCap.Texture2D);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.Blend);

        // -- Туманные спрайты (billboarded GL_QUADS, additive) --

        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);

        for (int i = 0; i < _count; i++)
        {
            ref var p = ref _particles[i];
            if (p.IsSpark) continue;

            float fade = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            float fadeIn = Math.Clamp(1f - fade, 0f, 1f);
            fadeIn = 1f - fadeIn * fadeIn;
            float alpha = p.A * fade * fadeIn;

            // Fadeout-множитель при исчезновении монстра
            if (_fadingOut)
                alpha *= Math.Clamp(_fadeTimer / FadeOutDuration, 0f, 1f);

            if (alpha < 0.005f) continue;

            float flicker = 0.85f + 0.15f * MathF.Sin(time * 6f + i * 2.1f);
            alpha *= flicker;

            GL.Color4(p.R * alpha, p.G * alpha, p.B * alpha, alpha);

            // Биллбординг: правый вектор перпендикулярно направлению на камеру
            float toCamX = _camX - p.X;
            float toCamZ = _camZ - p.Z;
            float toCamLen = MathF.Sqrt(toCamX * toCamX + toCamZ * toCamZ);
            if (toCamLen < 0.001f) toCamLen = 1f;
            float rightX = -toCamZ / toCamLen;
            float rightZ = toCamX / toCamLen;

            float s = p.Size;
            GL.Begin(PrimitiveType.Quads);
            GL.Vertex3(p.X - rightX * s, p.Y - s, p.Z - rightZ * s);
            GL.Vertex3(p.X + rightX * s, p.Y - s, p.Z + rightZ * s);
            GL.Vertex3(p.X + rightX * s, p.Y + s, p.Z + rightZ * s);
            GL.Vertex3(p.X - rightX * s, p.Y + s, p.Z - rightZ * s);
            GL.End();
        }

        // -- Искры (GL_POINTS, emissive, additive) --

        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);

        float[] sparkEmit = [1f, 0.3f, 0f, 1f];
        float[] noEmit = [0f, 0f, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, sparkEmit);

        GL.PointSize(5f);
        GL.Enable(EnableCap.PointSmooth);
        GL.Begin(PrimitiveType.Points);

        for (int i = 0; i < _count; i++)
        {
            ref var p = ref _particles[i];
            if (!p.IsSpark) continue;

            float fade = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            float alpha = fade * p.A;

            if (_fadingOut)
                alpha *= Math.Clamp(_fadeTimer / FadeOutDuration, 0f, 1f);

            GL.Color4(p.R * alpha, p.G * alpha, p.B, 1f);
            GL.Vertex3(p.X, p.Y, p.Z);
        }

        GL.End();

        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);

        GL.PopAttrib();
    }
}