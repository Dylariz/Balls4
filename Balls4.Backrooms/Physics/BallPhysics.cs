namespace Balls4.Backrooms.Physics;

/// <summary>
/// Физика мяча. Коллизии берутся из BackroomsLevel через делегаты.
/// </summary>
internal sealed class BallPhysics
{
    private float _x = 0f, _y = 1.5f, _z = 0f;
    public float X => _x;
    public float Y => _y;
    public float Z => _z;

    private float _vx = 0f, _vy = 0f, _vz = 0f;
    public float Vx => _vx;
    public float Vy => _vy;
    public float Vz => _vz;

    public bool IsGrounded { get; private set; }
    public float DistFromSurface { get; private set; }

    // Накопленная матрица вращения мяча (4×4 column-major для gl.MultMatrix)
    private readonly float[] _rot = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
    private readonly float[] _dR = new float[16];
    private readonly float[] _buf = new float[16];
    public float[] RotMatrix => _rot;

    // Функции коллизий (устанавливаются извне)
    public Func<float, float, float, (float nx, float ny, float nz, bool grounded)> GetGroundNormal { get; set; }
    public Func<float, float, float, float, float, float, (float x, float y, float z, float vx, float vy, float vz)> ApplyBounce { get; set; }

    public BallPhysics()
    {
        // По умолчанию — простая комната
        GetGroundNormal = (x, y, z) =>
        {
            float limit = World.RoomHalfSize - World.BallRadius;
            float threshold = World.GroundThreshold;
            bool grounded = false;
            float nx = 0f, ny = 0f, nz = 0f;

            if (y <= -limit + threshold)
            {
                ny += 1f;
                grounded = true;
            }

            if (y >= limit - threshold)
            {
                ny -= 1f;
                grounded = true;
            }

            if (x <= -limit + threshold)
            {
                nx += 1f;
                grounded = true;
            }

            if (x >= limit - threshold)
            {
                nx -= 1f;
                grounded = true;
            }

            if (z <= -limit + threshold)
            {
                nz += 1f;
                grounded = true;
            }

            if (z >= limit - threshold)
            {
                nz -= 1f;
                grounded = true;
            }

            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 0.001f) return (nx / len, ny / len, nz / len, grounded);
            return (0f, 1f, 0f, false);
        };

        ApplyBounce = (x, y, z, vx, vy, vz) =>
        {
            float limit = World.RoomHalfSize - World.BallRadius;
            if (x > limit)
            {
                x = limit;
                vx = -MathF.Abs(vx) * World.Bounciness;
            }

            if (x < -limit)
            {
                x = -limit;
                vx = MathF.Abs(vx) * World.Bounciness;
            }

            if (y > limit)
            {
                y = limit;
                vy = -MathF.Abs(vy) * World.Bounciness;
            }

            if (y < -limit)
            {
                y = -limit;
                vy = MathF.Abs(vy) * World.Bounciness;
            }

            if (z > limit)
            {
                z = limit;
                vz = -MathF.Abs(vz) * World.Bounciness;
            }

            if (z < -limit)
            {
                z = -limit;
                vz = MathF.Abs(vz) * World.Bounciness;
            }

            return (x, y, z, vx, vy, vz);
        };
    }

    public void Step(float dt)
    {
        // Ограничение dt — при фризе мяч не должен пролететь сквозь стену
        const float maxDt = 0.05f;
        if (dt > maxDt) dt = maxDt;

        // Получаем информацию о поверхности
        var groundInfo = GetGroundNormal(_x, _y, _z);
        IsGrounded = groundInfo.grounded;

        // Расстояние до ближайшей поверхности (примерное, на основе нормали)
        DistFromSurface = IsGrounded ? 0f : World.GroundThreshold + 0.5f;

        // Гравитация
        _vy -= World.Gravity * dt;

        // Горизонтальное трение
        float drag = IsGrounded ? World.GroundFriction : World.AirDrag;
        float decay = MathF.Exp(-drag * dt);
        _vx *= decay;
        _vz *= decay;

        // Интегрирование
        _x += _vx * dt;
        _y += _vy * dt;
        _z += _vz * dt;

        // Коллизии
        var bounce = ApplyBounce(_x, _y, _z, _vx, _vy, _vz);
        _x = bounce.x;
        _y = bounce.y;
        _z = bounce.z;
        _vx = bounce.vx;
        _vy = bounce.vy;
        _vz = bounce.vz;

        // Угловая скорость качения
        float wx = _vz / World.BallRadius;
        float wz = -_vx / World.BallRadius;
        float wlen = MathF.Sqrt(wx * wx + wz * wz);
        if (wlen > 1e-6f)
            AccumRotation(wx / wlen, 0f, wz / wlen, wlen * dt);
    }

    public void ApplyForce(float fx, float fz)
    {
        _vx += fx;
        _vz += fz;
        ClampHorizontalSpeed();
    }

    public (float x, float y, float z) GroundNormal()
    {
        var g = GetGroundNormal(_x, _y, _z);
        return (g.nx, g.ny, g.nz);
    }

    public void Teleport(float x, float y, float z)
    {
        _x = x;
        _y = y;
        _z = z;
        _vx = 0f;
        _vy = 0f;
        _vz = 0f;
    }

    public void KickDirected(float dx, float dy, float dz)
    {
        _vx = dx * World.KickPower;
        _vy = dy * World.KickPower;
        _vz = dz * World.KickPower;
        ClampHorizontalSpeed();
    }

    private void AccumRotation(float ax, float ay, float az, float theta)
    {
        float c = MathF.Cos(theta), s = MathF.Sin(theta), t = 1f - c;
        _dR[0] = c + t * ax * ax;
        _dR[1] = t * ay * ax + s * az;
        _dR[2] = t * az * ax - s * ay;
        _dR[3] = 0;
        _dR[4] = t * ax * ay - s * az;
        _dR[5] = c + t * ay * ay;
        _dR[6] = t * az * ay + s * ax;
        _dR[7] = 0;
        _dR[8] = t * ax * az + s * ay;
        _dR[9] = t * ay * az - s * ax;
        _dR[10] = c + t * az * az;
        _dR[11] = 0;
        _dR[12] = 0;
        _dR[13] = 0;
        _dR[14] = 0;
        _dR[15] = 1;
        Mul4X4(_dR, _rot, _buf);
        Array.Copy(_buf, _rot, 16);
    }

    private static void Mul4X4(float[] a, float[] b, float[] c)
    {
        for (int j = 0; j < 4; j++)
        for (int i = 0; i < 4; i++)
        {
            float s = 0f;
            for (int k = 0; k < 4; k++) s += a[k * 4 + i] * b[j * 4 + k];
            c[j * 4 + i] = s;
        }
    }

    private void ClampHorizontalSpeed()
    {
        float hspeed = MathF.Sqrt(_vx * _vx + _vz * _vz);
        if (hspeed > World.MaxHSpeed)
        {
            float scale = World.MaxHSpeed / hspeed;
            _vx *= scale;
            _vz *= scale;
        }
    }
}