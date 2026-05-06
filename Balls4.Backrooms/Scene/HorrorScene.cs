using System.Diagnostics;
using Balls4.Backrooms.Audio;
using Balls4.Backrooms.Horror;
using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Rendering;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Scene;

/// <summary>
/// Координатор сцены. Управляет временем, физикой, вводом и делегирует рендеринг.
/// MainForm знает только об этом классе.
/// </summary>
internal sealed class HorrorScene
{
    // ── Подсистемы ────────────────────────────────────────────────────────────

    public HorrorScene()
    {
        _ballAudio = new BallAudioLayer(_audio);
        _horrorAudio = new HorrorAudioLayer(_audio);
        _ambientAudio = new AmbientAudioLayer(_audio);
        _envAudio = new EnvironmentAudioLayer(_audio);
    }

    private readonly Camera _camera = new();
    private readonly BallPhysics _ball = new();
    private readonly BackroomsLevel _level = new();
    private readonly BallRenderer _ballRdr = new();
    private readonly HorrorSpawner _spawner = new();
    private readonly ShadowShader _shadowShader = new();
    private readonly PostProcessShader _postProcess = new();
    private readonly LightFixtureShader _lightFixShader = new();
    private readonly BallShader _ballShader = new();
    private readonly EntityShader _entityShader = new();
    private readonly ParticleShader _particleShader = new();
    private readonly OverlayShader _overlayShader = new();
    private readonly FlatColorShader _flatColorShader = new();

    // ── Аудио ────────────────────────────────────────────────────────────

    private readonly AudioEngine _audio = new();
    private readonly BallAudioLayer _ballAudio;
    private readonly HorrorAudioLayer _horrorAudio;
    private readonly AmbientAudioLayer _ambientAudio;
    private readonly EnvironmentAudioLayer _envAudio;

    // ── FBO ──────────────────────────────────────────────────────────────────

    private int _fbo;
    private int _fboColorTexture;
    private int _fboDepthRb;
    private int _fboWidth, _fboHeight;

    // ── CPU матрицы (Core profile) ──────────────────────────────────────────

    private Matrix4 _projMatrix;
    private Matrix4 _viewMatrix;
    private int _fsQuadVao;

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
        _shadowShader.Initialize();
        _postProcess.Initialize();
        _lightFixShader.Initialize();
        _ballShader.Initialize();
        _entityShader.Initialize();
        _particleShader.Initialize();
        _overlayShader.Initialize();
        _flatColorShader.Initialize();
        _ballRdr.SetShader(_ballShader);
        _spawner.SetEntityShader(_entityShader);
        _spawner.SetParticleShader(_particleShader);
        _spawner.SetOverlayShader(_overlayShader);
        _spawner.SetFlatColorShader(_flatColorShader);
        LoadTextures();
        WireCollisions();
        LoadModel();
        RespawnBall();
        _spawner.Initialize();
        InitAudio();
    }

    private void InitAudio()
    {
        _audio.Initialize();
        if (!_audio.Initialized) return;
        _ballAudio.GenerateBuffers();
        _horrorAudio.GenerateBuffers();
        _ambientAudio.GenerateBuffers();
        _envAudio.GenerateBuffers();
    }

    private void RespawnBall()
    {
        var (x, y, z) = _level.GetSpawnPosition();
        _ball.Teleport(x, y, z);
    }

    private static void ConfigureGl()
    {
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.CullFace);
        GL.CullFace(TriangleFace.Back);
        GL.FrontFace(FrontFaceDirection.Ccw);
        GL.ClearColor(0.02f, 0.02f, 0.02f, 1f);
    }

    private void LoadTextures()
    {
        _level.Initialize();
        _level.SetLightFixtureShader(_lightFixShader);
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

    public void BeginFrame(Matrix4 projMatrix) => _projMatrix = projMatrix;

    public void Update()
    {
        float dt = (float)Math.Min(_clock.Elapsed.TotalSeconds, 0.05) * TimeScale;
        _clock.Restart();

        _time += dt;

        // Применить WASD-импульс относительно направления камеры
        ApplyMovementInput(dt);

        _ball.Step(dt);

        _spawner.Update(dt, _ball, _camera, _level);

        // Аудио: синхронизация listener + обновление слоёв
        if (_audio.Initialized)
        {
            _audio.UpdateListener(_camera.EyeX, _camera.EyeY, _camera.EyeZ);
            _audio.ReclaimFinishedOneShots();
            _ballAudio.Update(dt, _ball);
            _horrorAudio.Update(dt, _spawner, _camera, _ball);
            _ambientAudio.Update(dt, _spawner.EntityProximity, _level, _camera.EyeX, _camera.EyeY, _camera.EyeZ);
            _envAudio.Update(dt, _level, _camera.EyeX, _camera.EyeY, _camera.EyeZ);
            if (_time < dt * 2f)
                _ambientAudio.StartDrone();
        }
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
        var vp = new int[4];
        GL.GetInteger(GetPName.Viewport, vp);
        int vpW = vp[2], vpH = vp[3];

        // ── Pass 1: рендер сцены в FBO ──────────────────────────────
        ResizeFBO(vpW, vpH);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);

        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        _level.Update(_ball.X, _ball.Z);
        _cachedLightPositions = _level.GetLightPositions();

        float ceilY = _level.GetCeilingY(_ball.X, _ball.Y, _ball.Z);
        _camera.Apply(_ball.X, _ball.Y, _ball.Z,
            (x, y, z) => _level.IsInsideLevel(x, y, z), ceilY);

        int lightCount = _cachedLightPositions.Length / 4;
        float flicker = 0.88f + 0.12f * MathF.Sin(_time * 11.7f) * MathF.Sin(_time * 3.3f);

        if (_shadowShader.Ready)
        {
            _viewMatrix = _camera.GetViewMatrix();
            _shadowShader.Begin(ref _projMatrix, ref _viewMatrix,
                flicker,
                _ball.X, _ball.Y, _ball.Z, World.BallRadius,
                _cachedLightPositions, lightCount,
                _camera.EyeX, _camera.EyeY, _camera.EyeZ);
        }

        _level.Draw(_shadowShader.Ready ? _shadowShader : null);

        if (_shadowShader.Ready)
            _shadowShader.End();

        _level.DrawLights(ref _projMatrix, ref _viewMatrix);

        GL.Disable(EnableCap.CullFace);
        _ballRdr.Draw(_ball, ref _projMatrix, ref _viewMatrix,
            _cachedLightPositions, _camera.EyeX, _camera.EyeY, _camera.EyeZ);
        GL.Enable(EnableCap.CullFace);

        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _spawner.Draw(_time, _camera.EyeX, _camera.EyeZ,
            ref _projMatrix, ref _viewMatrix, _cachedLightPositions);
        GL.Disable(EnableCap.Blend);

        // ── Pass 2: постпроцесс на экран ────────────────────────────
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

        float entityProximity = _spawner.EntityProximity;
        float redTint = _spawner.WantsScreenTint ? _spawner.ScreenTintAlpha : 0f;

        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.CullFace);

        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _fboColorTexture);

        if (_postProcess.Ready)
        {
            Matrix4.CreateOrthographicOffCenter(0, 1, 0, 1, -1, 1);
            _postProcess.Begin(_time, entityProximity, redTint, vpW, vpH);

            // Fullscreen quad VAO из GlslUtils
            if (_fsQuadVao == 0)
                (_fsQuadVao, _, _) = GlslUtils.CreateFullscreenQuadVao();
            GL.BindVertexArray(_fsQuadVao);
            GL.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, 0);
            GL.BindVertexArray(0);

            _postProcess.End();
        }

        GL.BindTexture(TextureTarget.Texture2D, 0);
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.CullFace);

        // Jumpscare overlay (поверх постпроцесса)
        if (_spawner.WantsJumpscare)
            _spawner.DrawJumpscareOverlay(_time, flashFrame: true, ref _projMatrix, ref _viewMatrix);
    }

    // ── Ввод ──────────────────────────────────────────────────────────────────

    // ── FBO management ──────────────────────────────────────────────────────

    private void CreateFBO(int w, int h)
    {
        _fboWidth = w;
        _fboHeight = h;

        _fboColorTexture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _fboColorTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0,
            PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        GL.BindTexture(TextureTarget.Texture2D, 0);

        _fboDepthRb = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _fboDepthRb);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, w, h);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);

        _fbo = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, _fboColorTexture, 0);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
            RenderbufferTarget.Renderbuffer, _fboDepthRb);

        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != FramebufferErrorCode.FramebufferComplete)
            Debug.Fail($"FBO incomplete: {status}");

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private void ResizeFBO(int w, int h)
    {
        if (w == _fboWidth && h == _fboHeight) return;

        if (_fbo != 0)
        {
            GL.DeleteFramebuffer(_fbo);
            GL.DeleteTexture(_fboColorTexture);
            GL.DeleteRenderbuffer(_fboDepthRb);
        }

        CreateFBO(w, h);
    }

    private void DisposeFBO()
    {
        if (_fbo != 0)
        {
            GL.DeleteFramebuffer(_fbo);
            GL.DeleteTexture(_fboColorTexture);
            GL.DeleteRenderbuffer(_fboDepthRb);
            _fbo = 0;
        }
    }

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

                    _ballAudio.PlayKick();
                }

                break;
        }
    }

    public void HandleKeyUp(KeyEventArgs e) => _keysHeld.Remove(e.KeyCode);

    public void HandleMouseDelta(int dx, int dy) => _camera.OnMouseDelta(dx, dy);
    public void HandleMouseWheel(MouseEventArgs e) => _camera.OnMouseWheel(e);

    // ── Заголовок ─────────────────────────────────────────────────────────────

    public string TitleInfo = "Backrooms | WASD — катить Space — пинок";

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

    public void Dispose()
    {
        _horrorAudio.StopAll();
        _ambientAudio.StopDrone();
        _envAudio.StopAll();
        _audio.Dispose();
    }
}