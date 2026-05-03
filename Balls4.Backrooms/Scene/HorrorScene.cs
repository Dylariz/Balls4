using System.Diagnostics;
using Balls4.Backrooms.Horror;
using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Rendering;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Scene;

/// <summary>
/// Координатор сцены. Управляет временем, физикой, вводом и делегирует рендеринг.
/// MainForm знает только об этом классе.
/// </summary>
internal sealed class HorrorScene
{
    // ── Подсистемы ────────────────────────────────────────────────────────────

    private readonly Camera _camera = new();
    private readonly BallPhysics _ball = new();
    private readonly LightingManager _lighting = new();
    private readonly BackroomsLevel _level = new();
    private readonly BallRenderer _ballRdr = new();
    private readonly HorrorSpawner _spawner = new();
    private readonly ShadowShader _shadowShader = new();

    // ── Время ─────────────────────────────────────────────────────────────────

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private float _time;

    private const float TimeScale = 1.0f;

    // ── Ввод: удерживаемые клавиши ────────────────────────────────────────────

    private readonly HashSet<Keys> _keysHeld = [];

    // Кэш позиций ламп — избегаем двойного вызова GetLightPositions() и аллокаций
    private float[] _cachedLightPositions = [];

    // ── Инициализация ─────────────────────────────────────────────────────────

    public void Initialize()
    {
        ConfigureGl();
        _lighting.Initialize();
        _shadowShader.Initialize();
        LoadTextures();
        WireCollisions();
        LoadModel();
        RespawnBall();
        _spawner.Initialize();
    }

    private void RespawnBall()
    {
        var (x, y, z) = _level.GetSpawnPosition();
        _ball.Teleport(x, y, z);
    }

    private static void ConfigureGl()
    {
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.Normalize);
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Enable(EnableCap.CullFace);
        GL.CullFace(TriangleFace.Back);
        GL.FrontFace(FrontFaceDirection.Ccw);
        GL.ClearColor(0.02f, 0.02f, 0.02f, 1f);

        // Текстура × vertex color × lighting
        GL.TexEnv(TextureEnvTarget.TextureEnv, TextureEnvParameter.TextureEnvMode, (int)TextureEnvMode.Modulate);
    }

    private void LoadTextures()
    {
        _level.Initialize();
    }

    private void LoadModel()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string obj = Path.Combine(dir, "Model", "ball.obj");
        string tex = Path.Combine(dir, "Model", "ball_tex.jpg");

        if (File.Exists(obj))
            _ballRdr.SetModel(ObjModel.Load(obj));

        if (File.Exists(tex))
            _ballRdr.SetTexture(TextureManager.LoadFromFile(tex));
    }

    // ── Обновление ────────────────────────────────────────────────────────────

    public void Update()
    {
        float dt = (float)Math.Min(_clock.Elapsed.TotalSeconds, 0.05) * TimeScale;
        _clock.Restart();

        _time += dt;

        // Применить WASD-импульс относительно направления камеры
        ApplyMovementInput(dt);

        _ball.Step(dt);

        _spawner.Update(dt, _ball, _camera, _level);
    }

    private void ApplyMovementInput(float dt)
    {
        bool w = _keysHeld.Contains(Keys.W);
        bool s = _keysHeld.Contains(Keys.S);
        bool a = _keysHeld.Contains(Keys.A);
        bool d = _keysHeld.Contains(Keys.D);

        if (!w && !s && !a && !d) return;

        var (fx, fz) = _camera.ForwardXZ();
        var (rx, rz) = _camera.RightXZ();

        float ix = 0f, iz = 0f;
        if (w)
        {
            ix += fx;
            iz += fz;
        }

        if (s)
        {
            ix -= fx;
            iz -= fz;
        }

        if (d)
        {
            ix += rx;
            iz += rz;
        }

        if (a)
        {
            ix -= rx;
            iz -= rz;
        }

        float len = MathF.Sqrt(ix * ix + iz * iz);
        if (len > 0)
        {
            // В воздухе управление слабее пропорционально расстоянию от поверхности
            const float AirRange = 5.0f;
            float controlFactor = _ball.IsGrounded
                ? 1.0f
                : MathF.Max(0.15f, 1.0f - _ball.DistFromSurface / AirRange);
            _ball.ApplyForce(ix / len * World.MoveForce * dt * controlFactor,
                iz / len * World.MoveForce * dt * controlFactor);
        }
    }

    // ── Рендеринг ─────────────────────────────────────────────────────────────

    public void Render()
    {
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        GL.LoadIdentity();

        // Обновить чанки вокруг мяча и перекомпилировать новые
        _level.Update(_ball.X, _ball.Z);
        _cachedLightPositions = _level.GetLightPositions();
        _lighting.AllLightPositions = _cachedLightPositions;

        // Камера орбитирует вокруг мяча
        float ceilY = _level.GetCeilingY(_ball.X, _ball.Y, _ball.Z);
        _camera.Apply(_ball.X, _ball.Y, _ball.Z,
            (x, y, z) => _level.IsInsideLevel(x, y, z), ceilY);

        // Источники света — ближайшие к камере лампы получают слоты GL_LIGHT0..6
        _lighting.Update(_time, _camera.EyeX, _camera.EyeY, _camera.EyeZ);

        // GLSL shadow shader: per-pixel lighting + analytical ball shadows
        int lightCount = _cachedLightPositions.Length / 4;
        float flicker = 0.88f + 0.12f * MathF.Sin(_time * 11.7f) * MathF.Sin(_time * 3.3f);

        if (_shadowShader.Ready)
        {
            _shadowShader.Begin(flicker,
                _ball.X, _ball.Y, _ball.Z, World.BallRadius,
                _cachedLightPositions, lightCount,
                _camera.EyeX, _camera.EyeY, _camera.EyeZ);
        }

        // Уровень комнат и коридоров (culling отключается внутри BackroomsLevel)
        _level.Draw(_shadowShader.Ready ? _shadowShader : null);

        if (_shadowShader.Ready)
            _shadowShader.End();

        // Светильники — fixed pipeline (emissive material)
        _level.DrawLights();

        // Мяч (culling включён)
        GL.Enable(EnableCap.CullFace);
        _ballRdr.Draw(_ball);

        // Хоррор-сущность (billboard нужен eye position)
        _spawner.Draw(_time, _camera.EyeX, _camera.EyeZ);

        // Красный оверлей при заряде
        if (_spawner.WantsScreenTint)
        {
            float alpha = _spawner.ScreenTintAlpha;
            GL.Disable(EnableCap.DepthTest);
            GL.Disable(EnableCap.Lighting);
            GL.Disable(EnableCap.Texture2D);
            GL.MatrixMode(MatrixMode.Projection);
            GL.PushMatrix();
            GL.LoadIdentity();
            GL.Ortho(0, 1, 0, 1, -1, 1);
            GL.MatrixMode(MatrixMode.Modelview);
            GL.PushMatrix();
            GL.LoadIdentity();
            GL.Color4(1f, 0f, 0f, alpha);
            GL.Begin(PrimitiveType.Quads);
            GL.Vertex3(0f, 0f, 0f);
            GL.Vertex3(1f, 0f, 0f);
            GL.Vertex3(1f, 1f, 0f);
            GL.Vertex3(0f, 1f, 0f);
            GL.End();
            GL.PopMatrix();
            GL.MatrixMode(MatrixMode.Projection);
            GL.PopMatrix();
            GL.MatrixMode(MatrixMode.Modelview);
            GL.Enable(EnableCap.DepthTest);
            GL.Enable(EnableCap.Lighting);
        }

        // Jumpscare overlay (рисуется последним — поверх всего)
        if (_spawner.WantsJumpscare)
            _spawner.DrawJumpscareOverlay(_time);
    }

    // ── Ввод ──────────────────────────────────────────────────────────────────

    public void HandleKeyDown(KeyEventArgs e)
    {
        bool isNew = _keysHeld.Add(e.KeyCode);
        if (!isNew) return; // авто-повтор — игнорируем для одиночных действий

        switch (e.KeyCode)
        {
            case Keys.Space:
                if (_ball.IsGrounded)
                {
                    var (nx, ny, nz) = _ball.GroundNormal();
                    bool atWall = MathF.Abs(nx) > 0.5f || MathF.Abs(nz) > 0.5f;

                    if (atWall)
                    {
                        // Kik ot steny pod 45° vverh
                        float kickDirX = nx, kickDirZ = nz;
                        float hLen = MathF.Sqrt(kickDirX * kickDirX + kickDirZ * kickDirZ);
                        if (hLen > 0.001f)
                        {
                            kickDirX /= hLen;
                            kickDirZ /= hLen;
                        }

                        float dx = kickDirX * 0.707f;
                        float dy = 0.707f;
                        float dz = kickDirZ * 0.707f;
                        _ball.KickDirected(dx, dy, dz);
                    }
                    else
                    {
                        var (fx, fz) = _camera.ForwardXZ();

                        // Проекция взгляда камеры на плоскость поверхности (касательная)
                        float dot = fx * nx + fz * nz; // camera.y == 0
                        float tx = fx - dot * nx;
                        float ty = -dot * ny;
                        float tz = fz - dot * nz;
                        float tlen = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
                        if (tlen > 0.001f)
                        {
                            tx /= tlen;
                            ty /= tlen;
                            tz /= tlen;
                        }
                        else
                        {
                            tx = 1f;
                            ty = 0f;
                            tz = 0f;
                        }

                        // 55° от плоскости = 35° от нормали
                        float cosA = MathF.Cos(35f * MathF.PI / 180f); // ≈ 0.819
                        float sinA = MathF.Sin(35f * MathF.PI / 180f); // ≈ 0.574
                        float dx = cosA * nx + sinA * tx;
                        float dy = cosA * ny + sinA * ty;
                        float dz = cosA * nz + sinA * tz;
                        _ball.KickDirected(dx, dy, dz);
                    }
                }

                break;
            case Keys.R:
                RespawnBall();
                _camera.Reset();
                break;
        }
    }

    public void HandleKeyUp(KeyEventArgs e) => _keysHeld.Remove(e.KeyCode);

    public void HandleMouseDelta(int dx, int dy) => _camera.OnMouseDelta(dx, dy);
    public void HandleMouseWheel(MouseEventArgs e) => _camera.OnMouseWheel(e);

    // ── Заголовок ─────────────────────────────────────────────────────────────

    public string TitleInfo = "Backrooms | WASD — катить Space — пинок R — возврат";

    // ── Подключение коллизий к много-комнатному уровню ────────────────────────

    private void WireCollisions()
    {
        _ball.GetGroundNormal = (x, y, z) => _level.GetGroundNormal(x, y, z, World.BallRadius);
        _ball.ApplyBounce = (x, y, z, vx, vy, vz) =>
        {
            _level.ApplyBounce(ref x, ref y, ref z, ref vx, ref vy, ref vz);
            return (x, y, z, vx, vy, vz);
        };
    }
}