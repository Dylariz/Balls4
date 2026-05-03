using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Финальный оверлей-jumpscare. Анимированное лицо из GIF-атласа
/// на дёргающемся динамическом фоне. 3с интенсивной анимации, затем Environment.Exit.
/// </summary>
internal sealed class JumpscareOverlay
{
    private bool _initialized;
    private float _t;
    private uint _atlasTex;
    private const float TotalDuration = 3.0f;

    // Atlas layout: 10 columns x 10 rows = 100 frames
    private const int AtlasCols = 10;
    private const int AtlasRows = 10;
    private const int TotalFrames = 100;
    private const float FrameDuration = 0.06f; // 60ms per frame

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
            // MemoryStream чтобы избежать "Parameter is not valid" на кириллице в пути
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var bmp = new Bitmap(ms);
            _atlasTex = GlTexture.Create(bmp, repeat: false).Id;
            Console.WriteLine($"[Jumpscare] Atlas loaded");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Jumpscare] Failed to load atlas: {ex.Message}");
        }
    }

    public void Draw(float time, bool flashFrame)
    {
        if (!_initialized) return;

        _t += 0.016f;

        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.Lighting);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.Texture2D);
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        GL.MatrixMode(MatrixMode.Projection);
        GL.PushMatrix();
        GL.LoadIdentity();
        GL.Ortho(-0.5f, 0.5f, -0.5f, 0.5f, -1f, 1f);
        GL.MatrixMode(MatrixMode.Modelview);
        GL.PushMatrix();
        GL.LoadIdentity();

        float[] noEmit = [0f, 0f, 0f, 1f];
        float t = Math.Clamp(_t / TotalDuration, 0f, 1f);

        // === Белая вспышка (<0.05) ===
        if (_t < 0.05f)
        {
            GL.Disable(EnableCap.Texture2D);
            GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, [1f, 1f, 1f, 1f]);
            GL.Color4(1f, 1f, 1f, 1f);
            QuadFullscreen();
            GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
            goto end;
        }

        // === Динамический фон — рваные красно-чёрные вспышки ===
        DrawBackground(t, time);

        // === Тряска экрана ===
        float shakeAmp = t < 0.3f ? t * 0.1f : 0.03f + (t - 0.3f) * 0.04f;
        shakeAmp *= 1f + 2f * MathF.Sin(time * 47f);
        float sx = (Random.Shared.NextSingle() * 2f - 1f) * shakeAmp;
        float sy = (Random.Shared.NextSingle() * 2f - 1f) * shakeAmp;
        GL.Translate(sx, sy, 0f);

        // === Резкий рывок центра (jerk) ===
        if (t > 0.15f)
        {
            float jerkT = (t - 0.15f) % 0.12f;
            if (jerkT < 0.03f)
            {
                float jerkStr = Math.Clamp((t - 0.15f) * 1.5f, 0f, 1f) * 0.06f;
                float jx2 = (Random.Shared.NextSingle() * 2f - 1f) * jerkStr;
                float jy2 = (Random.Shared.NextSingle() * 2f - 1f) * jerkStr;
                GL.Translate(jx2, jy2, 0f);
            }
        }

        // === Зум — резкий набег ===
        float zoom;
        if (t < 0.2f)
            zoom = 0.5f + 2.5f * (t / 0.2f) * (t / 0.2f); // быстрый набег 0.5→3.0
        else if (t < 0.5f)
            zoom = 3.0f + (t - 0.2f) * 4f; // продолжаем зум 3→4.2
        else
            zoom = 4.2f + (t - 0.5f) * 6f; // разгон 4.2→7.2+
        GL.Scale(zoom, zoom, 1f);

        // === Дёрганье картинки — случайные микро-сдвиги ===
        float distort = t < 0.2f ? t / 0.2f : 1f;
        float imgJx = distort * (Random.Shared.NextSingle() * 2f - 1f) * 0.015f;
        float imgJy = distort * (Random.Shared.NextSingle() * 2f - 1f) * 0.01f;
        GL.Translate(imgJx, imgJy, 0f);

        // === Лёгкий наклон ===
        float tilt = distort * MathF.Sin(time * 23f) * 0.08f;
        GL.Rotate(tilt * 180f / MathF.PI, 0f, 0f, 1f);

        // === Рисуем кадр из атласа ===
        if (_atlasTex != 0)
        {
            DrawAtlasFrame(t);
        }

        // === Красный пульсирующий оверлей ===
        GL.Disable(EnableCap.Texture2D);
        float tintBase = t * 0.4f;
        float tintFlicker = 0.2f * MathF.Sin(time * 25f) * MathF.Sin(time * 37f);
        float tintAlpha = Math.Clamp(tintBase + tintFlicker, 0f, 0.7f);
        GL.Color4(1f, 0f, 0f, tintAlpha);
        QuadFullscreen();

        // === Виньетка ===
        float vigSize = 0.5f - t * 0.25f;
        GL.Color4(0f, 0f, 0f, 0.5f + t * 0.4f);
        Quad(-0.5f, vigSize, 0.5f, 0.5f);
        Quad(-0.5f, -0.5f, 0.5f, -vigSize);
        Quad(-0.5f, -vigSize, -vigSize, vigSize);
        Quad(vigSize, -vigSize, 0.5f, vigSize);

        // === Белые резкие вспышки (после 0.3) ===
        if (t > 0.3f && Random.Shared.NextSingle() < 0.15f)
        {
            GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, [1f, 1f, 1f, 1f]);
            GL.Color4(1f, 1f, 1f, 0.5f + Random.Shared.NextSingle() * 0.5f);
            QuadFullscreen();
            GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
        }

        // === Глитч-полосы (после 0.4) ===
        if (t > 0.4f && Random.Shared.NextSingle() < 0.5f)
        {
            int bars = Random.Shared.Next(2, 8);
            for (int b = 0; b < bars; b++)
            {
                float by = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
                float bh = 0.002f + Random.Shared.NextSingle() * 0.01f;
                float bx = (Random.Shared.NextSingle() * 2f - 1f) * 0.3f;
                float bw = 0.1f + Random.Shared.NextSingle() * 0.4f;
                float gr = Random.Shared.NextSingle();
                GL.Color4(gr * 0.3f, 0f, 0f, 0.8f);
                GL.Begin(PrimitiveType.Quads);
                GL.Vertex3(bx - bw, by - bh, 0.003f);
                GL.Vertex3(bx + bw, by - bh, 0.003f);
                GL.Vertex3(bx + bw, by + bh, 0.003f);
                GL.Vertex3(bx - bw, by + bh, 0.003f);
                GL.End();
            }
        }

        // === Чёрная дыра (>75%) ===
        if (t > 0.75f)
        {
            float collapse = (t - 0.75f) / 0.25f;
            float holeR = 0.5f * (1f - collapse * collapse);
            GL.Color4(0f, 0f, 0f, 1f);
            Quad(-0.5f, holeR, 0.5f, 0.5f);
            Quad(-0.5f, -0.5f, 0.5f, -holeR);
            Quad(-0.5f, -holeR, -holeR, holeR);
            Quad(holeR, -holeR, 0.5f, holeR);
        }

        end:
        GL.PopMatrix();
        GL.MatrixMode(MatrixMode.Projection);
        GL.PopMatrix();
        GL.MatrixMode(MatrixMode.Modelview);

        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
        GL.Disable(EnableCap.Blend);
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.Lighting);
        GL.Disable(EnableCap.Texture2D);

        if (_t >= TotalDuration)
            Environment.Exit(0);
    }

    // -- Динамический фон --------------------------------------------------

    private static void DrawBackground(float t, float time)
    {
        GL.Disable(EnableCap.Texture2D);

        // Основа — чёрный
        GL.Color4(0f, 0f, 0f, 1f);
        QuadFullscreen();

        // Рваные красные / тёмные мигания
        int flashes = (int)(6 + t * 15);
        for (int i = 0; i < flashes; i++)
        {
            float fx = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
            float fy = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
            float fw = 0.03f + Random.Shared.NextSingle() * 0.15f;
            float fh = 0.003f + Random.Shared.NextSingle() * 0.04f;
            float pulse = MathF.Sin(time * 30f + i * 1.7f) * 0.5f + 0.5f;
            float r = 0.15f * pulse + 0.05f * t;
            GL.Color4(r, 0f, 0f, 0.6f * pulse);
            GL.Begin(PrimitiveType.Quads);
            GL.Vertex3(fx - fw, fy - fh, 0f);
            GL.Vertex3(fx + fw, fy - fh, 0f);
            GL.Vertex3(fx + fw, fy + fh, 0f);
            GL.Vertex3(fx - fw, fy + fh, 0f);
            GL.End();
        }

        // Тёмно-багровые грубые пятна
        if (t > 0.2f)
        {
            float bgA = Math.Clamp((t - 0.2f) * 1.5f, 0f, 0.5f);
            for (int i = 0; i < 4; i++)
            {
                float bx = (Random.Shared.NextSingle() * 2f - 1f) * 0.4f;
                float by = (Random.Shared.NextSingle() * 2f - 1f) * 0.4f;
                float br = 0.05f + Random.Shared.NextSingle() * 0.12f;
                GL.Color4(0.12f * bgA, 0f, 0.02f * bgA, bgA);
                DrawFilledCircle(bx, by, br, 10);
            }
        }
    }

    // -- Рисовка кадра из спрайт-атласа ------------------------------------

    private void DrawAtlasFrame(float t)
    {
        GL.Enable(EnableCap.Texture2D);
        GL.BindTexture(TextureTarget.Texture2D, _atlasTex);
        GL.Color4(1f, 1f, 1f, 1f);

        // Вычисляем текущий кадр
        int frame = (int)(_t / FrameDuration) % TotalFrames;
        int col = frame % AtlasCols;
        int row = frame / AtlasCols;

        float u0 = (float)col / AtlasCols;
        float u1 = (float)(col + 1) / AtlasCols;
        // GlTexture.Create через LockBits — данные сверху-вниз, OpenGL читает как есть
        // поэтому V=0 — верх текстуры, V=1 — низ (не нужен flip)
        float v0 = (float)row / AtlasRows;
        float v1 = (float)(row + 1) / AtlasRows;

        // Квад занимает ~40% экрана по высоте, центрирован
        float halfW = 0.18f;
        float halfH = 0.22f;

        GL.Begin(PrimitiveType.Quads);
        GL.TexCoord2(u0, v0);
        GL.Vertex3(-halfW, halfH, 0.001f); // top-left vertex = top of texture
        GL.TexCoord2(u1, v0);
        GL.Vertex3(halfW, halfH, 0.001f); // top-right
        GL.TexCoord2(u1, v1);
        GL.Vertex3(halfW, -halfH, 0.001f); // bottom-right vertex = bottom of texture
        GL.TexCoord2(u0, v1);
        GL.Vertex3(-halfW, -halfH, 0.001f); // bottom-left
        GL.End();

        GL.Disable(EnableCap.Texture2D);
    }

    // -- Примитивы ---------------------------------------------------------

    private static void QuadFullscreen() => Quad(-0.5f, -0.5f, 0.5f, 0.5f);

    private static void Quad(float x0, float y0, float x1, float y1)
    {
        GL.Begin(PrimitiveType.Quads);
        GL.Vertex3(x0, y0, 0f);
        GL.Vertex3(x1, y0, 0f);
        GL.Vertex3(x1, y1, 0f);
        GL.Vertex3(x0, y1, 0f);
        GL.End();
    }

    private static void DrawFilledCircle(float cx, float cy, float r, int seg)
    {
        GL.Begin(PrimitiveType.TriangleFan);
        GL.Vertex3(cx, cy, 0f);
        for (int i = 0; i <= seg; i++)
        {
            float a = 2f * MathF.PI * i / seg;
            GL.Vertex3(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a), 0f);
        }

        GL.End();
    }
}