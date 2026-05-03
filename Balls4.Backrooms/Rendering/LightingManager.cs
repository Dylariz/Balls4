using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Rendering;

/// <summary>
/// Освещение Backrooms. OpenGL даёт 8 аппаратных источников (LIGHT0..LIGHT7),
/// но в уровне 15 ламп. Решение: каждый кадр выбираем ближайшие к камере лампы
/// и назначаем их на слоты LIGHT0..LIGHT7. Остальные лампы не дают реального
/// освещения — только emissive панели видны.
///
/// LIGHT7 зарезервирован под слабый снизу (отражение от пола).
/// </summary>
internal sealed class LightingManager
{
    // Все позиции ламп [x,y,z,1, ...] — устанавливается извне
    public float[] AllLightPositions { get; set; } = [];

    // Предаллоцированные массивы — ноль аллокаций в Update
    private readonly float[] _diffuse = new float[4];
    private readonly float[] _ambient = new float[4];
    private readonly float[] _position = new float[4];
    private readonly float[] _black = [0f, 0f, 0f, 1f];
    private readonly float[] _specular = [0.3f, 0.28f, 0.2f, 1f];
    private readonly float[] _globalAmbient = [0.012f, 0.011f, 0.008f, 1f];
    private readonly float[] _l7Diffuse = [0.04f, 0.05f, 0.03f, 1f];
    private readonly float[] _l7Ambient = [0.006f, 0.008f, 0.005f, 1f];
    private readonly float[] _l7Pos = [0f, -12f, 0f, 1f];

    public void Initialize()
    {
        GL.Enable(EnableCap.Lighting);
        GL.Enable(EnableCap.ColorMaterial);
        GL.ColorMaterial(TriangleFace.Front, ColorMaterialParameter.AmbientAndDiffuse);

        GL.LightModel(LightModelParameter.LightModelAmbient, _globalAmbient);

        for (int i = 0; i < 8; i++)
        {
            GL.Enable((EnableCap)((int)LightName.Light0 + i));
            GL.Light((LightName)((int)LightName.Light0 + i), LightParameter.Specular, _specular);
        }
    }

    public void Update(float time, float camX, float camY, float camZ)
    {
        float flicker = 0.88f + 0.12f * MathF.Sin(time * 11.7f) * MathF.Sin(time * 3.3f);

        int totalLights = AllLightPositions.Length / 4;
        if (totalLights == 0) return;

        // Сортируем лампы по расстоянию до камеры — ближайшие получат слоты
        Span<int> order = stackalloc int[totalLights];
        Span<float> dists = stackalloc float[totalLights];
        for (int i = 0; i < totalLights; i++)
        {
            order[i] = i;
            float dx = AllLightPositions[i * 4] - camX;
            float dy = AllLightPositions[i * 4 + 1] - camY;
            float dz = AllLightPositions[i * 4 + 2] - camZ;
            dists[i] = dx * dx + dy * dy + dz * dz;
        }

        // Частичная сортировка: нам нужны только 7 ближайших (8-й — снизу)
        int slots = Math.Min(7, totalLights);
        for (int i = 0; i < slots; i++)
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

        // Назначаем ближайшие лампы на слоты LIGHT0..LIGHT6
        _diffuse[3] = 1f;
        _ambient[3] = 1f;
        _position[3] = 1f;
        for (int slot = 0; slot < 7; slot++)
        {
            LightName light = (LightName)((int)LightName.Light0 + slot);
            if (slot < slots)
            {
                int idx = order[slot];
                float lx = AllLightPositions[idx * 4];
                float ly = AllLightPositions[idx * 4 + 1];
                float lz = AllLightPositions[idx * 4 + 2];

                float f = flicker;
                _diffuse[0] = 0.85f * f;
                _diffuse[1] = 0.80f * f;
                _diffuse[2] = 0.62f * f;
                _ambient[0] = 0.008f * f;
                _ambient[1] = 0.007f * f;
                _ambient[2] = 0.005f * f;
                _position[0] = lx;
                _position[1] = ly;
                _position[2] = lz;

                GL.Light(light, LightParameter.Diffuse, _diffuse);
                GL.Light(light, LightParameter.Ambient, _ambient);
                GL.Light(light, LightParameter.ConstantAttenuation, 1.0f);
                GL.Light(light, LightParameter.LinearAttenuation, 0.045f);
                GL.Light(light, LightParameter.QuadraticAttenuation, 0.008f);
                GL.Light(light, LightParameter.Position, _position);
            }
            else
            {
                GL.Light(light, LightParameter.Diffuse, _black);
            }
        }

        // ── LIGHT7: слабый отражённый свет снизу ──────────────────────────
        GL.Light(LightName.Light7, LightParameter.Diffuse, _l7Diffuse);
        GL.Light(LightName.Light7, LightParameter.Ambient, _l7Ambient);
        GL.Light(LightName.Light7, LightParameter.ConstantAttenuation, 1.0f);
        GL.Light(LightName.Light7, LightParameter.LinearAttenuation, 0.07f);
        GL.Light(LightName.Light7, LightParameter.QuadraticAttenuation, 0.015f);
        GL.Light(LightName.Light7, LightParameter.Position, _l7Pos);
    }
}