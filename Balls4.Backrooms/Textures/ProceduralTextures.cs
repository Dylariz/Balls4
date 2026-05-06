using System.Drawing.Drawing2D;

namespace Balls4.Backrooms.Textures;

/// <summary>
/// Процедурные текстуры в стиле Backrooms:
/// жёлтые обои с ромбовым узором, старый линолеум, подвесной потолок.
/// </summary>
internal static class ProceduralTextures
{
    // ── Обои Backrooms: жёлтый фон с дамасским узором ─────────────────────────
    public static Bitmap GenerateWallpaper(int size = 512)
    {
        var bmp = new Bitmap(size, size);
        var rng = new Random(42);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Классический backrooms жёлто-бежевый
        g.Clear(Color.FromArgb(205, 185, 130));

        // Вертикальные полосы — имитация швов обоев (каждые ~25 см)
        using (var seamPen = new Pen(Color.FromArgb(22, 180, 160, 105), 1.0f))
        {
            for (int x = 0; x < size; x += 128)
                g.DrawLine(seamPen, x, 0, x, size);
        }

        // ── Дамасский узор: romb+крючки — классика backrooms ──────────
        // Крупнее сетка = виднее издалека, контраст выше
        const int gs = 128;

        // Заливка фона ромбов — чуть темнее основы, создаёт объём
        using (var diamondFill = new SolidBrush(Color.FromArgb(28, 185, 165, 108)))
        using (var diamondPen = new Pen(Color.FromArgb(90, 165, 148, 98), 2.5f))
        {
            for (int row = -1; row < size / gs + 2; row++)
            for (int col = -1; col < size / gs + 2; col++)
            {
                int cx = col * gs + (row % 2) * (gs / 2);
                int cy = row * gs;
                var half = gs * 0.5f;

                // Заливка внутренности ромба
                var pts = new PointF[]
                {
                    new(cx, cy - half),
                    new(cx + half, cy),
                    new(cx, cy + half),
                    new(cx - half, cy),
                };
                g.FillPolygon(diamondFill, pts);
                g.DrawPolygon(diamondPen, pts);
            }
        }

        // Внутренний ромб (меньше, чуть другого тона — глубина узора)
        const float innerScale = 0.55f;
        using (var innerPen = new Pen(Color.FromArgb(55, 170, 152, 100), 1.5f))
        {
            for (int row = -1; row < size / gs + 2; row++)
            for (int col = -1; col < size / gs + 2; col++)
            {
                int cx = col * gs + (row % 2) * (gs / 2);
                int cy = row * gs;
                var half = gs * 0.5f * innerScale;

                var pts = new PointF[]
                {
                    new(cx, cy - half),
                    new(cx + half, cy),
                    new(cx, cy + half),
                    new(cx - half, cy),
                };
                g.DrawPolygon(innerPen, pts);
            }
        }

        // Крючки/завитки между ромбами — характерный дамасский мотив
        using (var hookPen = new Pen(Color.FromArgb(70, 165, 148, 98), 1.8f))
        {
            for (int row = -1; row < size / gs + 2; row++)
            for (int col = -1; col < size / gs + 2; col++)
            {
                int cx = col * gs + (row % 2) * (gs / 2);
                int cy = row * gs;
                var half = gs * 0.5f;

                // 4 завитка от углов каждого ромба
                DrawHook(g, hookPen, cx, cy - (int)half, 0); // верх
                DrawHook(g, hookPen, cx + (int)half, cy, 1); // право
                DrawHook(g, hookPen, cx, cy + (int)half, 2); // низ
                DrawHook(g, hookPen, cx - (int)half, cy, 3); // лево
            }
        }

        // Центральная точка-цветок в каждом ромбе
        using (var centerBrush = new SolidBrush(Color.FromArgb(60, 160, 142, 90)))
        using (var centerPen = new Pen(Color.FromArgb(50, 165, 148, 95), 1.0f))
        {
            for (int row = -1; row < size / gs + 2; row++)
            for (int col = -1; col < size / gs + 2; col++)
            {
                int cx = col * gs + (row % 2) * (gs / 2);
                int cy = row * gs;
                // Маленький ромб-цветок в центре
                var petalSize = 6f;
                var petals = new PointF[]
                {
                    new(cx, cy - petalSize),
                    new(cx + petalSize, cy),
                    new(cx, cy + petalSize),
                    new(cx - petalSize, cy),
                };
                g.FillPolygon(centerBrush, petals);
                g.DrawPolygon(centerPen, petals);
            }
        }

        // Пятна влаги (умеренно)
        for (int i = 0; i < 14; i++)
        {
            int sx = rng.Next(size), sy = rng.Next(size);
            int w = 30 + rng.Next(60), h = 20 + rng.Next(40);
            using var b = new SolidBrush(Color.FromArgb(20, 140, 125, 70));
            g.FillEllipse(b, sx, sy, w, h);
        }

        // Потёки влаги
        for (int i = 0; i < 8; i++)
        {
            int cx = rng.Next(size);
            using var pen = new Pen(Color.FromArgb(35, 150, 135, 80), 1.5f);
            var pts = new PointF[3];
            pts[0] = new(cx, rng.Next(size / 4));
            pts[1] = new(cx + rng.Next(-8, 8), rng.Next(size / 2));
            pts[2] = new(cx + rng.Next(-5, 5), size - rng.Next(20, 50));
            g.DrawCurve(pen, pts);
        }

        // Потёртости и царапины
        for (int i = 0; i < 25; i++)
        {
            int sx = rng.Next(size), sy = rng.Next(size);
            using var b = new SolidBrush(Color.FromArgb(18, 110, 98, 50));
            g.FillEllipse(b, sx, sy, 3 + rng.Next(10), 2 + rng.Next(8));
        }

        return bmp;
    }

    /// <summary>
    /// Рисует завиток-крючок из точки (x,y) в направлении dir (0=вверх, 1=вправо, 2=вниз, 3=влево).
    /// Используется для дамасского узора обоев.
    /// </summary>
    private static void DrawHook(Graphics g, Pen pen, int x, int y, int dir)
    {
        const int len = 18;
        const int curl = 10;
        int dx = dir switch { 0 => 0, 1 => 1, 2 => 0, _ => -1 };
        int dy = dir switch { 0 => -1, 1 => 0, 2 => 1, _ => 0 };
        // Перпендикуляр для завитка
        int px = -dy, py = dx;

        int half = len / 2;
        var pts = new PointF[4];
        pts[0] = new(x, y);
        pts[1] = new(x + dx * half, y + dy * half);
        pts[2] = new(x + dx * len + px * curl, y + dy * len + py * curl);
        pts[3] = new(x + dx * len + px * (curl + 6), y + dy * len + py * (curl + 6));
        g.DrawCurve(pen, pts);
    }


    // ── Пол: бежево-жёлто-бурый ковёр backrooms ────────────────────────────

    public static Bitmap GenerateFloor(int size = 512)
    {
        var bmp = new Bitmap(size, size);
        var rng = new Random(123);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Бежево-бурый ковёр backrooms — как стены но с примесью светло-коричневого
        g.Clear(Color.FromArgb(175, 158, 115));

        // Фоновое пятнистое варьирование — крупные кластеры тона
        for (int i = 0; i < 200; i++)
        {
            int cx = rng.Next(size), cy = rng.Next(size);
            bool lighter = rng.Next(3) != 0;
            int r, gn, bl;
            if (lighter)
            {
                r = 180 + rng.Next(15);
                gn = 163 + rng.Next(12);
                bl = 120 + rng.Next(10);
            }
            else
            {
                r = 148 + rng.Next(15);
                gn = 132 + rng.Next(12);
                bl = 92 + rng.Next(12);
            }

            using var b = new SolidBrush(Color.FromArgb(rng.Next(12, 30), r, gn, bl));
            int rad = 30 + rng.Next(60);
            g.FillEllipse(b, cx - rad, cy - rad, rad * 2, rad * 2);
        }

        // Ворс — короткие диагональные мазки, имитируют направление ворса
        using (var fiberPen = new Pen(Color.Empty, 1.0f))
        {
            for (int i = 0; i < 15000; i++)
            {
                int x = rng.Next(size), y = rng.Next(size);
                bool dark = rng.Next(3) == 0;
                int r, gn, bl;
                if (dark)
                {
                    r = 135 + rng.Next(18);
                    gn = 120 + rng.Next(15);
                    bl = 82 + rng.Next(12);
                }
                else
                {
                    r = 175 + rng.Next(18);
                    gn = 158 + rng.Next(14);
                    bl = 112 + rng.Next(14);
                }

                fiberPen.Color = Color.FromArgb(50 + rng.Next(30), r, gn, bl);
                float angle = 0.35f + (rng.Next(3) - 1) * 0.15f;
                int len = 2 + rng.Next(3);
                g.DrawLine(fiberPen, x, y, x + len, y + (int)(len * angle));
            }
        }

        // Ворс-тени — чуть смещённые тёмные мазки под ворсом для объёма
        using (var shadowPen = new Pen(Color.Empty, 0.8f))
        {
            for (int i = 0; i < 8000; i++)
            {
                int x = rng.Next(size - 1), y = rng.Next(size - 1);
                shadowPen.Color = Color.FromArgb(25 + rng.Next(20), 120, 105, 72);
                g.DrawLine(shadowPen, x + 1, y + 1, x + 3 + rng.Next(2), y + 2 + rng.Next(2));
            }
        }

        // Блики ворса — редкие светлые точки, имитируют отсвет ворсинок
        for (int i = 0; i < 3000; i++)
        {
            int x = rng.Next(size), y = rng.Next(size);
            using var b = new SolidBrush(Color.FromArgb(20 + rng.Next(15), 200, 185, 148));
            g.FillRectangle(b, x, y, 1, 1);
        }

        // Продольные следы от ходьбы — ворс примят
        using (var stripePen = new Pen(Color.FromArgb(14, 140, 125, 88), 1.5f))
        {
            for (int x = 0; x < size; x += 5 + rng.Next(6))
            {
                int dx = rng.Next(-2, 3);
                for (int y = 0; y < size; y += 2)
                    g.DrawLine(stripePen, x + dx, y, x + dx + rng.Next(-1, 2), y + 2);
            }
        }

        // Пятна загрязнений — бурый налёт
        for (int i = 0; i < 10; i++)
        {
            int cx = rng.Next(size), cy = rng.Next(size);
            using var b = new SolidBrush(Color.FromArgb(30 + rng.Next(15), 128, 112, 78));
            g.FillEllipse(b, cx - 20, cy - 14, 40 + rng.Next(30), 28 + rng.Next(20));
        }

        // Тёмные пятна — устойчивые следы
        for (int i = 0; i < 14; i++)
        {
            int cx = rng.Next(size), cy = rng.Next(size);
            using var b = new SolidBrush(Color.FromArgb(22 + rng.Next(10), 105, 90, 62));
            g.FillEllipse(b, cx - 8, cy - 6, 16 + rng.Next(16), 12 + rng.Next(12));
        }

        // Светло-коричневые разводы — старое пятно от жидкости
        for (int i = 0; i < 5; i++)
        {
            int cx = rng.Next(size), cy = rng.Next(size);
            using var b = new SolidBrush(Color.FromArgb(15, 175, 155, 95));
            g.FillEllipse(b, cx - 25, cy - 18, 50 + rng.Next(30), 36 + rng.Next(20));
        }

        return bmp;
    }

    // ── Нормал-мап ковра: ворс даёт объём через освещение ──────────────

    public static Bitmap GenerateFloorNormalMap(int size = 512)
    {
        var bmp = new Bitmap(size, size);
        var rng = new Random(321);

        // Сначала генерируем heightfield ворса
        var heightfield = new float[size, size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float h = 0f;
            // Крупные складки
            h += MathF.Sin(x * 0.031f + 1.7f) * MathF.Cos(y * 0.028f + 0.9f) * 0.4f;
            // Ворс — кластеры ворсинок
            h += MathF.Sin(x * 0.15f + 5.1f) * MathF.Cos(y * 0.13f + 3.3f) * 0.3f;
            // Мелкий ворс
            h += MathF.Sin(x * 0.4f + 0.8f) * MathF.Cos(y * 0.38f + 2.2f) * 0.2f;
            // Тонкий шум
            h += (float)(rng.NextDouble() - 0.5) * 0.1f;
            heightfield[x, y] = h;
        }

        // Sobel filter → normals, encode to RGB (0.5 = flat)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int xp = Math.Min(x + 1, size - 1);
            int xn = Math.Max(x - 1, 0);
            int yp = Math.Min(y + 1, size - 1);
            int yn = Math.Max(y - 1, 0);

            float dx = heightfield[xp, y] - heightfield[xn, y];
            float dz = heightfield[x, yp] - heightfield[x, yn];

            // Normal: (-dx, 1, -dz) normalized
            float len = MathF.Sqrt(dx * dx + 1f + dz * dz);
            float nx = -dx / len;
            float ny = 1f / len;
            float nz = -dz / len;

            // Encode: [0,1] range (0.5 = zero deviation)
            byte r = (byte)Math.Clamp((nx * 0.5f + 0.5f) * 255, 0, 255);
            byte g = (byte)Math.Clamp((ny * 0.5f + 0.5f) * 255, 0, 255);
            byte b = (byte)Math.Clamp((nz * 0.5f + 0.5f) * 255, 0, 255);

            bmp.SetPixel(x, y, Color.FromArgb(255, r, g, b));
        }

        return bmp;
    }

    // ── Потолок: подвесные панели с флуоресцентными пятнами ─────────────────

    public static Bitmap GenerateCeiling(int size = 512)
    {
        var bmp = new Bitmap(size, size);
        var rng = new Random(999);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Белёсый подвесной потолок
        g.Clear(Color.FromArgb(218, 213, 198));

        // Крупные панели с небольшой вариацией
        const int ps = 80;
        for (int ty = 0; ty < size; ty += ps)
        for (int tx = 0; tx < size; tx += ps)
        {
            int v = 210 + rng.Next(12);
            using var brush = new SolidBrush(Color.FromArgb(v, v - 4, v - 16));
            g.FillRectangle(brush, tx + 2, ty + 2, ps - 4, ps - 4);
        }

        // Сетка металлических профилей
        using (var gridPen = new Pen(Color.FromArgb(170, 164, 148), 2f))
        {
            for (int x = 0; x <= size; x += ps) g.DrawLine(gridPen, x, 0, x, size);
            for (int y = 0; y <= size; y += ps) g.DrawLine(gridPen, 0, y, size, y);
        }

        // Желтоватые пятна вокруг мест ламп (осевший свет)
        for (int i = 0; i < 6; i++)
        {
            int cx = rng.Next(ps / 2, size - ps / 2);
            int cy = rng.Next(ps / 2, size - ps / 2);
            using var b = new SolidBrush(Color.FromArgb(22, 210, 190, 130));
            g.FillEllipse(b, cx - 55, cy - 35, 110, 70);
        }

        // Водяные пятна (коричневатые разводы)
        for (int i = 0; i < 5; i++)
        {
            int cx = rng.Next(size), cy = rng.Next(size);
            using var b = new SolidBrush(Color.FromArgb(20, 150, 132, 90));
            g.FillEllipse(b, cx - 20, cy - 14, 40 + rng.Next(30), 28 + rng.Next(20));
        }

        // Тонкие трещины в углах
        using (var crack = new Pen(Color.FromArgb(185, 179, 163), 0.8f))
        {
            for (int i = 0; i < 8; i++)
            {
                int x = rng.Next(size), y = rng.Next(size);
                for (int j = 0; j < 4; j++)
                {
                    int nx = x + rng.Next(-30, 30), ny = y + rng.Next(-30, 30);
                    g.DrawLine(crack, x, y, nx, ny);
                    x = nx;
                    y = ny;
                }
            }
        }

        return bmp;
    }
}