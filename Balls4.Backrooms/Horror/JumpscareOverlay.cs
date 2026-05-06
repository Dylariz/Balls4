using Balls4.Backrooms.Rendering;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Final jumpscare overlay. Animated face from GIF-atlas
/// on a shaking dynamic background. 3.5s intense animation with fly-off ending, then Environment.Exit.
/// </summary>
internal sealed class JumpscareOverlay
{
    private bool _initialized;
    private float _t;
    private float _startTime = -1f;
    private int _atlasTex;
    private const float TotalDuration = 3.0f;

    // Atlas layout: 10 columns x 10 rows = 100 frames
    private const int AtlasCols = 10;
    private const int AtlasRows = 10;
    private const int TotalFrames = 100;
    private const float FrameDuration = TotalDuration / TotalFrames;

    // VBO/VAO: fullscreen quad (pos2 + tc2 = 4 floats, stride=16)
    private int _quadVbo;
    private int _quadVao;
    private bool _glInit;

    // Dynamic VBO for random geometry (background flashes, glitch bars, vignette, circles)
    // Format: pos3 + color4 = 7 floats, stride=28
    private int _dynVbo;
    private int _dynVao;
    private const int DynBufMax = 4096;
    private float[] _dynBuf = new float[DynBufMax];
    private int _dynVertCount;

    private OverlayShader? _shader;
    private FlatColorShader? _flatShader;
    private int _overlayQuadVao;
    private int _overlayQuadVbo;
    private Matrix4 _identityView;
    private Matrix4 _orthoProj;

    public void SetShader(OverlayShader shader) => _shader = shader;
    public void SetFlatColorShader(FlatColorShader shader) => _flatShader = shader;

    public void OnInitialize()
    {
        _initialized = true;

        string path = Path.Combine(AppContext.BaseDirectory, "Textures", "jumpscare_atlas.png");
        if (!File.Exists(path))
        {
            Console.WriteLine($"[Jumpscare] Atlas not found: {path}");
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var bmp = new Bitmap(ms);
            _atlasTex = (int)GlTexture.Create(bmp, repeat: false).Id;
            Console.WriteLine($"[Jumpscare] Atlas loaded");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Jumpscare] Failed to load atlas: {ex.Message}");
        }
    }

    private void EnsureGl()
    {
        if (_glInit) return;
        _glInit = true;

        float[] quadData =
        [
            -0.5f, -0.5f, 0f, 0f,
            0.5f, -0.5f, 1f, 0f,
            0.5f, 0.5f, 1f, 1f,
            -0.5f, -0.5f, 0f, 0f,
            0.5f, 0.5f, 1f, 1f,
            -0.5f, 0.5f, 0f, 1f,
        ];
        _quadVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
        GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, quadData, BufferUsageHint.StaticDraw);
        _quadVao = CreatePos2Tc2Vao(_quadVbo);

        _overlayQuadVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _overlayQuadVbo);
        GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, quadData, BufferUsageHint.StaticDraw);
        _overlayQuadVao = CreatePos2Tc2Vao(_overlayQuadVbo);

        _dynVbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _dynVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, DynBufMax * 4, IntPtr.Zero, BufferUsageHint.StreamDraw);
        _dynVao = CreatePos3Color4Vao(_dynVbo);

        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    private static int CreatePos2Tc2Vao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 16, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 16, 8);
        GL.BindVertexArray(0);
        return vao;
    }

    private static int CreatePos3Color4Vao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 28, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 28, 12);
        GL.BindVertexArray(0);
        return vao;
    }

    // -- Dynamic buffer helpers --

    private void DynReset() => _dynVertCount = 0;

    private void DynVert(float x, float y, float z, float r, float g, float b, float a)
    {
        int off = _dynVertCount * 7;
        if (off + 7 > DynBufMax) return;
        _dynBuf[off] = x;
        _dynBuf[off + 1] = y;
        _dynBuf[off + 2] = z;
        _dynBuf[off + 3] = r;
        _dynBuf[off + 4] = g;
        _dynBuf[off + 5] = b;
        _dynBuf[off + 6] = a;
        _dynVertCount++;
    }

    private void DynQuad(float x0, float y0, float x1, float y1, float z, float r, float g, float b, float a)
    {
        DynVert(x0, y0, z, r, g, b, a);
        DynVert(x1, y0, z, r, g, b, a);
        DynVert(x1, y1, z, r, g, b, a);
        DynVert(x0, y0, z, r, g, b, a);
        DynVert(x1, y1, z, r, g, b, a);
        DynVert(x0, y1, z, r, g, b, a);
    }

    private void DynCircleFilled(float cx, float cy, float radius, float z, float r, float g, float b, float a, int seg)
    {
        for (int i = 0; i < seg; i++)
        {
            float a0 = 2f * MathF.PI * i / seg;
            float a1 = 2f * MathF.PI * (i + 1) / seg;
            DynVert(cx, cy, z, r, g, b, a);
            DynVert(cx + radius * MathF.Cos(a0), cy + radius * MathF.Sin(a0), z, r, g, b, a);
            DynVert(cx + radius * MathF.Cos(a1), cy + radius * MathF.Sin(a1), z, r, g, b, a);
        }
    }

    // Flush dynamic geometry through FlatColorShader, then re-bind overlay shader
    private void DynFlush(ref Matrix4 viewMat)
    {
        if (_dynVertCount == 0) return;

        GL.BindBuffer(BufferTarget.ArrayBuffer, _dynVbo);
        GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, _dynVertCount * 28, _dynBuf);

        bool useFlat = _flatShader != null && _flatShader.Ready;
        if (useFlat)
            _flatShader!.Begin(ref _orthoProj, ref viewMat);

        GL.BindVertexArray(_dynVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, _dynVertCount);
        GL.BindVertexArray(0);

        if (useFlat)
        {
            _flatShader!.End();
            if (_shader != null && _shader.Ready)
                _shader.Begin(ref _orthoProj, ref _identityView);
        }
    }

    // -- Draw --

    public void Draw(float time, bool flashFrame, ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
    {
        if (!_initialized) return;

        EnsureGl();

        if (_startTime < 0f)
            _startTime = time;
        _t = time - _startTime;

        bool useShader = _shader != null && _shader.Ready;

        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _orthoProj = Matrix4.CreateOrthographicOffCenter(-0.5f, 0.5f, -0.5f, 0.5f, -1f, 1f);
        _identityView = Matrix4.Identity;

        if (useShader)
            _shader!.Begin(ref _orthoProj, ref _identityView);

        float t = Math.Clamp(_t / TotalDuration, 0f, 1f);

        // === Ending phase: sharp red rectangle shrink + rotate + fly off, dark background ===
        if (t > 0.89f)
        {
            float flyT = Math.Clamp((t - 0.89f) / 0.11f, 0f, 1f);
            // 7th-power ease: almost no movement, then instant snap
            float ease = flyT * flyT * flyT * flyT * flyT * flyT * flyT;

            if (useShader)
            {
                // Dark background
                _shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
                _shader.SetEmissive(0f, 0f, 0f);
                _shader.SetColor(0.02f, 0f, 0f, 1f);
                Matrix4 bgId = Matrix4.Identity;
                _shader.SetModelMatrix(ref bgId);
                GL.BindVertexArray(_overlayQuadVao);
                GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
                GL.BindVertexArray(0);

                // Shrinking red rectangle flying away with rotation
                float scale = 1f - ease;
                if (scale > 0.005f)
                {
                    // Fly diagonally (not to corner, ~60% toward top-right)
                    float flyX = ease * 0.9f;
                    float flyY = ease * 0.7f;
                    // Rotate to ~40 degrees at the end
                    float rotRad = ease * 40f * MathF.PI / 180f;

                    Matrix4 flyMat = Matrix4.CreateTranslation(flyX, flyY, 0f)
                                     * Matrix4.CreateRotationZ(rotRad)
                                     * Matrix4.CreateScale(scale, scale, 1f);

                    // Red filled rectangle
                    _shader.SetAtlasUv(-1f, -1f, -1f, -1f);
                    _shader.SetEmissive(0.15f, 0.01f, 0.01f);
                    _shader.SetColor(0.35f, 0.02f, 0.02f, 1f);
                    _shader.SetModelMatrix(ref flyMat);
                    GL.BindVertexArray(_overlayQuadVao);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
                    GL.BindVertexArray(0);

                    // Bright edge glow
                    GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
                    _shader.SetEmissive(0.6f, 0.06f, 0.04f);
                    _shader.SetColor(0.5f, 0.05f, 0.03f, 0.6f * (1f - ease));
                    _shader.SetModelMatrix(ref flyMat);
                    GL.BindVertexArray(_overlayQuadVao);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
                    GL.BindVertexArray(0);
                    GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                }
            }

            goto end;
        }

        // === White flash (<0.05) -- additive blend like fixed-pipeline Emission ===
        if (_t < 0.05f)
        {
            if (useShader)
            {
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
                GL.BindVertexArray(_overlayQuadVao);
                _shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
                _shader.SetEmissive(1f, 1f, 1f);
                _shader.SetColor(1f, 1f, 1f, 1f);
                Matrix4 id = Matrix4.Identity;
                _shader.SetModelMatrix(ref id);
                GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
                GL.BindVertexArray(0);
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            }

            goto end;
        }

        // === Dynamic background -- ragged red-black flashes (no shake transform) ===
        {
            Matrix4 id = Matrix4.Identity;
            DrawBackground(t, time, ref id);
        }

        // Build model matrix -- same order as original fixed-pipeline:
        // shake -> jerk -> zoom -> image jitter -> tilt
        // INTENSIFIED shaking: higher amplitude + rapid stutter + violent jerks
        float shakeAmp = t < 0.3f ? t * 0.18f : 0.054f + (t - 0.3f) * 0.08f;
        shakeAmp *= 1f + 3f * MathF.Sin(time * 67f);
        // Stutter: rapid micro-freezes that make the shake feel violent
        float stutter = 1f + 0.6f * MathF.Max(0f, MathF.Sin(time * 120f));
        shakeAmp *= stutter;
        float sx = (Random.Shared.NextSingle() * 2f - 1f) * shakeAmp;
        float sy = (Random.Shared.NextSingle() * 2f - 1f) * shakeAmp;

        // Jerk: more frequent, stronger
        float jx2 = 0f, jy2 = 0f;
        if (t > 0.1f)
        {
            float jerkT = (t - 0.1f) % 0.07f;
            if (jerkT < 0.02f)
            {
                float jerkStr = Math.Clamp((t - 0.1f) * 2f, 0f, 1f) * 0.12f;
                jx2 = (Random.Shared.NextSingle() * 2f - 1f) * jerkStr;
                jy2 = (Random.Shared.NextSingle() * 2f - 1f) * jerkStr;
            }
        }

        // Zoom: 20% slower approach — use 0.8x speed multiplier on the zoom ramp
        float zoom;
        if (t < 0.25f)
            zoom = 0.5f + 2.5f * (t / 0.25f) * (t / 0.25f);
        else if (t < 0.6f)
            zoom = 3.0f + (t - 0.25f) * 3.2f;
        else
            zoom = 4.12f + (t - 0.6f) * 4.8f;

        float distort = t < 0.25f ? t / 0.25f : 1f;
        // Image jitter: stronger micro-shifts
        float imgJx = distort * (Random.Shared.NextSingle() * 2f - 1f) * 0.03f;
        float imgJy = distort * (Random.Shared.NextSingle() * 2f - 1f) * 0.02f;

        // Tilt: wider swing
        float tiltRad = distort * MathF.Sin(time * 37f) * 0.14f;

        // modelMat = shake+zoom transform
        Matrix4 modelMat = Matrix4.CreateTranslation(sx, sy, 0f)
                           * Matrix4.CreateTranslation(jx2, jy2, 0f)
                           * Matrix4.CreateScale(zoom, zoom, 1f)
                           * Matrix4.CreateTranslation(imgJx, imgJy, 0f)
                           * Matrix4.CreateRotationZ(tiltRad);

        // === Atlas frame ===
        if (_atlasTex != 0)
        {
            DrawAtlasFrame(useShader, ref modelMat);
        }

        // === Red pulsing overlay -- uses modelMat, shakes with the face ===
        float tintBase = t * 0.45f;
        float tintFlicker = 0.25f * MathF.Sin(time * 31f) * MathF.Sin(time * 43f);
        float tintAlpha = Math.Clamp(tintBase + tintFlicker, 0f, 0.75f);

        if (useShader)
        {
            _shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
            _shader.SetEmissive(0f, 0f, 0f);
            _shader.SetColor(1f, 0f, 0f, tintAlpha);
            _shader.SetModelMatrix(ref modelMat);
            GL.BindVertexArray(_overlayQuadVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
            GL.BindVertexArray(0);
        }

        // === Vignette ===
        {
            float vigSize = 0.5f - t * 0.3f;
            float vigA = 0.5f + t * 0.5f;

            DynReset();
            DynQuad(-0.5f, vigSize, 0.5f, 0.5f, 0f, 0f, 0f, 0f, vigA);
            DynQuad(-0.5f, -0.5f, 0.5f, -vigSize, 0f, 0f, 0f, 0f, vigA);
            DynQuad(-0.5f, -vigSize, -vigSize, vigSize, 0f, 0f, 0f, 0f, vigA);
            DynQuad(vigSize, -vigSize, 0.5f, vigSize, 0f, 0f, 0f, 0f, vigA);
            DynFlush(ref modelMat);
        }

        // === White sharp flashes (after 0.25) -- additive ===
        if (t > 0.25f && Random.Shared.NextSingle() < 0.2f)
        {
            if (useShader)
            {
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
                _shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
                _shader.SetEmissive(1f, 1f, 1f);
                _shader.SetColor(1f, 1f, 1f, 0.5f + Random.Shared.NextSingle() * 0.5f);
                _shader.SetModelMatrix(ref modelMat);
                GL.BindVertexArray(_overlayQuadVao);
                GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
                GL.BindVertexArray(0);
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            }
        }

        // === Glitch bars (after 0.35) ===
        if (t > 0.35f && Random.Shared.NextSingle() < 0.55f)
        {
            int bars = Random.Shared.Next(3, 12);

            DynReset();
            for (int b = 0; b < bars; b++)
            {
                float by = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
                float bh = 0.002f + Random.Shared.NextSingle() * 0.01f;
                float bx = (Random.Shared.NextSingle() * 2f - 1f) * 0.3f;
                float bw = 0.1f + Random.Shared.NextSingle() * 0.4f;
                float gr = Random.Shared.NextSingle();
                DynQuad(bx - bw, by - bh, bx + bw, by + bh, 0.003f, gr * 0.3f, 0f, 0f, 0.8f);
            }

            DynFlush(ref modelMat);
        }

        // === Black hole closing (>88%) — fast snap ===
        if (t > 0.88f)
        {
            float collapse = Math.Clamp((t - 0.88f) / 0.05f, 0f, 1f);
            float holeR = 0.5f * (1f - collapse);

            DynReset();
            DynQuad(-0.5f, holeR, 0.5f, 0.5f, 0f, 0f, 0f, 0f, 1f);
            DynQuad(-0.5f, -0.5f, 0.5f, -holeR, 0f, 0f, 0f, 0f, 1f);
            DynQuad(-0.5f, -holeR, -holeR, holeR, 0f, 0f, 0f, 0f, 1f);
            DynQuad(holeR, -holeR, 0.5f, holeR, 0f, 0f, 0f, 0f, 1f);
            DynFlush(ref modelMat);
        }

        end:
        if (useShader)
            _shader!.End();

        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.CullFace);

        if (_t >= TotalDuration)
            Environment.Exit(0);
    }

    // -- Dynamic background --

    private void DrawBackground(float t, float time, ref Matrix4 identity)
    {
        DynReset();

        DynQuad(-0.5f, -0.5f, 0.5f, 0.5f, 0f, 0f, 0f, 0f, 1f);

        int flashes = (int)(6 + t * 15);
        for (int i = 0; i < flashes; i++)
        {
            float fx = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
            float fy = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
            float fw = 0.03f + Random.Shared.NextSingle() * 0.15f;
            float fh = 0.003f + Random.Shared.NextSingle() * 0.04f;
            float pulse = MathF.Sin(time * 30f + i * 1.7f) * 0.5f + 0.5f;
            float r = 0.15f * pulse + 0.05f * t;
            float a = 0.6f * pulse;
            DynQuad(fx - fw, fy - fh, fx + fw, fy + fh, 0f, r, 0f, 0f, a);
        }

        if (t > 0.2f)
        {
            float bgA = Math.Clamp((t - 0.2f) * 1.5f, 0f, 0.5f);
            for (int i = 0; i < 4; i++)
            {
                float bx = (Random.Shared.NextSingle() * 2f - 1f) * 0.4f;
                float by = (Random.Shared.NextSingle() * 2f - 1f) * 0.4f;
                float br = 0.05f + Random.Shared.NextSingle() * 0.12f;
                DynCircleFilled(bx, by, br, 0f, 0.12f * bgA, 0f, 0.02f * bgA, bgA, 10);
            }
        }

        DynFlush(ref identity);
    }

    // -- Atlas sprite frame --------------------------------------------------

    private void DrawAtlasFrame(bool useShader, ref Matrix4 modelMat)
    {
        if (!useShader) return;

        int frame = Math.Min((int)(_t / FrameDuration), TotalFrames - 1);
        int col = frame % AtlasCols;
        int row = frame / AtlasCols;

        float u0 = (float)col / AtlasCols;
        float u1 = (float)(col + 1) / AtlasCols;
        // GDI+ Bitmap → OpenGL flips Y: invert V to compensate
        float v0 = 1f - (float)(row + 1) / AtlasRows;
        float v1 = 1f - (float)row / AtlasRows;

        _shader!.SetAtlasUv(u0, v0, u1, v1);
        _shader.SetEmissive(0f, 0f, 0f);
        _shader.SetColor(1f, 1f, 1f, 1f);
        _shader.SetModelMatrix(ref modelMat);

        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _atlasTex);
        _shader.SetTexture(0);

        float halfW = 0.18f, halfH = 0.22f;
        float[] atlasQuadData =
        [
            -halfW, halfH, 0f, 0f,
            halfW, halfH, 1f, 0f,
            halfW, -halfH, 1f, 1f,
            -halfW, halfH, 0f, 0f,
            halfW, -halfH, 1f, 1f,
            -halfW, -halfH, 0f, 1f,
        ];

        GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
        GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, atlasQuadData.Length * 4, atlasQuadData);
        GL.BindVertexArray(_quadVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
        GL.BindVertexArray(0);

        GL.BindTexture(TextureTarget.Texture2D, 0);
    }
}