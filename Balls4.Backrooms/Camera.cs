using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms;

/// <summary>
/// Состояние и управление камерой третьего лица, орбитирующей вокруг цели.
/// Мышь — вращение (capture-режим), колесо — приближение.
/// </summary>
internal sealed class Camera
{
    public float RotX { get; set; } = 18f;
    public float RotY { get; set; } = 0f;
    public float Zoom { get; set; } = 1f;

    private float _prevDist = -1;

    // ── OpenGL ────────────────────────────────────────────────────────────────

    public void Reset()
    {
        (RotX, RotY, Zoom) = (18f, 0f, 1f);
        EyeX = EyeY = EyeZ = 0f;
        _prevDist = -1;
    }

    /// <summary>Позиция камеры в мировых координатах (вычисляется из orbiter).</summary>
    public float EyeX { get; private set; }

    public float EyeY { get; private set; }

    public float EyeZ { get; private set; }

    public float TargetX { get; private set; }
    public float TargetY { get; private set; }
    public float TargetZ { get; private set; }

    /// <summary>
    /// Устанавливает матрицу вида: орбита вокруг точки (tx, ty, tz).
    /// Если передан <paramref name="isInLevel"/>, камера не выйдет за стены —
    /// дистанция орбиты уменьшается бинарным поиском пока Eye внутри уровня.
    /// Сглаживание: расстояние растёт обратно с lerp, сжатие — мгновенное.
    /// </summary>
    // Смещение цели вверх — камера смотрит чуть выше мяча
    private const float LookAtOffsetY = 1.2f;

    // Скорость возврата расстояния к идеальному (0–1 за кадр)
    private const float DistRecoverSpeed = 0.06f;

    public void Apply(float tx, float ty, float tz,
        Func<float, float, float, bool>? isInLevel = null,
        float ceilingY = float.MaxValue)
    {
        float minDist = 2.0f, maxDist = 4f;
        float idealDist = Math.Clamp(8.0f / Zoom, minDist, maxDist);

        // Lerp от предыдущего расстояния к идеальному (только рост)
        float dist;
        if (_prevDist < 0)
        {
            dist = idealDist;
        }
        else
        {
            dist = _prevDist + (idealDist - _prevDist) * DistRecoverSpeed;
            dist = Math.Clamp(dist, minDist, maxDist);
        }

        float pRad = RotX * MathF.PI / 180f;
        float yRad = RotY * MathF.PI / 180f;

        float sinP = MathF.Sin(pRad), cosP = MathF.Cos(pRad);
        float sinY = MathF.Sin(yRad), cosY = MathF.Cos(yRad);

        // Цель орбиты — чуть выше мяча, но не выше потолка
        float ly = ty + LookAtOffsetY;
            TargetX = tx; TargetY = ly; TargetZ = tz;
        if (ceilingY < float.MaxValue)
            ly = Math.Min(ly, ceilingY - 0.55f);

        // Из обратной матрицы M⁻¹ = T(tgt)·Ry(-yaw)·Rx(-pitch)·T(0,0,dist)
        EyeX = tx - dist * cosP * sinY;
        EyeY = ly + dist * sinP;
        EyeZ = tz + dist * cosP * cosY;

        if (isInLevel != null && !isInLevel(EyeX, EyeY, EyeZ))
        {
            float lo = 0.5f, hi = dist;
            for (int i = 0; i < 12; i++)
            {
                float mid = (lo + hi) * 0.5f;
                float ex = tx - mid * cosP * sinY;
                float ey = ly + mid * sinP;
                float ez = tz + mid * cosP * cosY;
                if (isInLevel(ex, ey, ez)) lo = mid;
                else hi = mid;
            }

            dist = lo;
            EyeX = tx - dist * cosP * sinY;
            EyeY = ly + dist * sinP;
            EyeZ = tz + dist * cosP * cosY;
        }

        _prevDist = dist;

        // Жёсткий clamp: камера никогда выше потолка
        if (ceilingY < float.MaxValue && EyeY > ceilingY - 0.5f)
            EyeY = ceilingY - 0.5f;

    }

    /// <summary>
    /// Возвращает view matrix через LookAt: из Eye к Target.
    /// </summary>
    public Matrix4 GetViewMatrix()
    {
        return Matrix4.LookAt(
            new Vector3(EyeX, EyeY, EyeZ),
            new Vector3(TargetX, TargetY, TargetZ),
            Vector3.UnitY);
    }

    /// <summary>Горизонтальное направление «вперёд» (XZ), нормализовано.</summary>
    public (float x, float z) ForwardXZ()
    {
        float r = RotY * MathF.PI / 180f;
        return (MathF.Sin(r), -MathF.Cos(r));
    }

    /// <summary>Горизонтальное направление «вправо» (XZ), нормализовано.</summary>
    public (float x, float z) RightXZ()
    {
        float r = RotY * MathF.PI / 180f;
        return (MathF.Cos(r), MathF.Sin(r));
    }

    /// <summary>
    /// 3D-направление для пинка: камера смотрит + <paramref name="upBias"/> градусов вверх.
    /// Возвращает нормализованный вектор.
    /// </summary>
    public (float x, float y, float z) KickDir(float upBias = 30f)
    {
        float pitchRad = (RotX - upBias) * MathF.PI / 180f;
        float yawRad = RotY * MathF.PI / 180f;
        float cosP = MathF.Cos(pitchRad);
        float sinP = MathF.Sin(pitchRad);
        float dx = MathF.Sin(yawRad) * cosP;
        float dy = -sinP;
        float dz = -MathF.Cos(yawRad) * cosP;
        float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        return len > 0 ? (dx / len, dy / len, dz / len) : (0f, 1f, 0f);
    }

    // ── Ввод ──────────────────────────────────────────────────────────────────

    public void OnMouseDelta(int dx, int dy)
    {
        RotY += dx * 0.18f;
        RotX += dy * 0.18f;
        RotX = Math.Clamp(RotX, -85f, 85f);
    }

    public void OnMouseWheel(MouseEventArgs e)
    {
        Zoom *= e.Delta > 0 ? 1.15f : 0.87f;
        Zoom = Math.Clamp(Zoom, 2.0f, 4.0f);
    }

    /// <summary>
    /// Принудительно направить камеру на точку (используется при jumpscare).
    /// Переопределяет RotX/RotY так, чтобы камера смотрела на (tx,ty,tz).
    /// </summary>
    public void ForceLookAt(float tx, float ty, float tz)
    {
        float dx = tx - EyeX;
        float dy = ty - EyeY;
        float dz = tz - EyeZ;

        RotY = MathF.Atan2(dx, -dz) * 180f / MathF.PI;

        float hdist = MathF.Sqrt(dx * dx + dz * dz);
        RotX = -MathF.Atan2(dy, hdist) * 180f / MathF.PI;
        RotX = Math.Clamp(RotX, -85f, 85f);
    }
}
