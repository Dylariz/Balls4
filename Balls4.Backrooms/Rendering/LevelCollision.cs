namespace Balls4.Backrooms.Rendering;

internal sealed class LevelCollision
{
    private const float FloorY = -4f;

    private readonly List<Box> _activeBoxes;

    private readonly List<(float min, float max)> _rangesBuf = new(8);
    private readonly List<(float min, float max)> _mergedBuf = new(8);

    public LevelCollision(List<Box> activeBoxes)
    {
        _activeBoxes = activeBoxes;
    }

    public bool IsInsideLevel(float x, float y, float z)
    {
        const float m = 0.15f;
        foreach (var b in _activeBoxes)
            if (x > b.MinX + m && x < b.MaxX - m &&
                y > b.MinY + m && y < b.MaxY - m &&
                z > b.MinZ + m && z < b.MaxZ - m)
                return true;
        return false;
    }

    public float GetCeilingY(float x, float y, float z)
    {
        foreach (var b in _activeBoxes)
            if (x > b.MinX && x < b.MaxX &&
                y > b.MinY && y < b.MaxY &&
                z > b.MinZ && z < b.MaxZ)
                return b.MaxY;
        // Не нашли бокс — ищем ближайший по XZ
        float bestDist = float.MaxValue;
        float bestY = 10f;
        foreach (var b in _activeBoxes)
        {
            if (x < b.MinX || x > b.MaxX || z < b.MinZ || z > b.MaxZ) continue;
            float d = MathF.Abs(y - (b.MinY + b.MaxY) * 0.5f);
            if (d < bestDist)
            {
                bestDist = d;
                bestY = b.MaxY;
            }
        }

        return bestY;
    }

    public float GetFloorY(float x, float y, float z)
    {
        foreach (var b in _activeBoxes)
            if (x > b.MinX && x < b.MaxX &&
                y > b.MinY && y < b.MaxY &&
                z > b.MinZ && z < b.MaxZ)
                return b.MinY;
        float bestDist = float.MaxValue;
        float bestY = FloorY;
        foreach (var b in _activeBoxes)
        {
            if (x < b.MinX || x > b.MaxX || z < b.MinZ || z > b.MaxZ) continue;
            float d = MathF.Abs(y - (b.MinY + b.MaxY) * 0.5f);
            if (d < bestDist)
            {
                bestDist = d;
                bestY = b.MinY;
            }
        }

        return bestY;
    }

    public (float minX, float maxX, float minY, float maxY, float minZ, float maxZ) GetBounds(
        float ballX, float ballY, float ballZ, float radius)
    {
        _rangesBuf.Clear();
        foreach (var b in _activeBoxes)
            if (BallTouchesYZ(ballY, ballZ, b, radius))
                _rangesBuf.Add((b.MinX, b.MaxX));
        var x = MergeContaining(_rangesBuf, ballX);

        _rangesBuf.Clear();
        foreach (var b in _activeBoxes)
            if (BallTouchesXZ(ballX, ballZ, b, radius))
                _rangesBuf.Add((b.MinY, b.MaxY));
        var y = MergeContaining(_rangesBuf, ballY);

        _rangesBuf.Clear();
        foreach (var b in _activeBoxes)
            if (BallTouchesXY(ballX, ballY, b, radius))
                _rangesBuf.Add((b.MinZ, b.MaxZ));
        var z = MergeContaining(_rangesBuf, ballZ);

        return (x.min + radius, x.max - radius,
            y.min + radius, y.max - radius,
            z.min + radius, z.max - radius);
    }

    public (float nx, float ny, float nz, bool grounded) GetGroundNormal(
        float ballX, float ballY, float ballZ, float radius)
    {
        var b = GetBounds(ballX, ballY, ballZ, radius);
        float nx = 0f, ny = 0f, nz = 0f;
        float threshold = World.GroundThreshold;

        if (float.IsInfinity(b.minX) || float.IsInfinity(b.maxX) ||
            float.IsInfinity(b.minY) || float.IsInfinity(b.maxY) ||
            float.IsInfinity(b.minZ) || float.IsInfinity(b.maxZ))
            return (0f, 1f, 0f, false);

        float distX = MathF.Min(ballX - b.minX, b.maxX - ballX);
        float distY = MathF.Min(ballY - b.minY, b.maxY - ballY);
        float distZ = MathF.Min(ballZ - b.minZ, b.maxZ - ballZ);

        bool grounded = distX <= threshold || distY <= threshold || distZ <= threshold;

        if (distX <= threshold)
        {
            float d1 = ballX - b.minX, d2 = b.maxX - ballX;
            nx += d1 <= d2 ? 1f : -1f;
        }

        if (distY <= threshold)
        {
            float d1 = ballY - b.minY, d2 = b.maxY - ballY;
            ny += d1 <= d2 ? 1f : -1f;
        }

        if (distZ <= threshold)
        {
            float d1 = ballZ - b.minZ, d2 = b.maxZ - ballZ;
            nz += d1 <= d2 ? 1f : -1f;
        }

        float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        return len > 0.001f ? (nx / len, ny / len, nz / len, grounded) : (0f, 1f, 0f, false);
    }

    public void ApplyBounce(ref float x, ref float y, ref float z,
        ref float vx, ref float vy, ref float vz)
    {
        // Bounds считаются ОДИН раз до коррекции.
        // Повторный GetBounds после клампинга по одной оси
        // меняет MergeContaining-интервал для другой оси
        // (BallTouchesXZ теперь работает с другим X),
        // и мяч может «телепортироваться» в бокс другой комнаты.
        var b = GetBounds(x, y, z, World.BallRadius);
        if (float.IsInfinity(b.minX)) return;

        bool needRecheck = false;

        if (x <= b.minX)
        {
            x = b.minX;
            vx = MathF.Abs(vx) * World.Bounciness;
            needRecheck = true;
        }
        else if (x >= b.maxX)
        {
            x = b.maxX;
            vx = -MathF.Abs(vx) * World.Bounciness;
            needRecheck = true;
        }

        if (y <= b.minY)
        {
            y = b.minY;
            vy = MathF.Abs(vy) * World.Bounciness;
            needRecheck = true;
        }
        else if (y >= b.maxY)
        {
            y = b.maxY;
            vy = -MathF.Abs(vy) * World.Bounciness;
            needRecheck = true;
        }

        if (z <= b.minZ)
        {
            z = b.minZ;
            vz = MathF.Abs(vz) * World.Bounciness;
            needRecheck = true;
        }
        else if (z >= b.maxZ)
        {
            z = b.maxZ;
            vz = -MathF.Abs(vz) * World.Bounciness;
            needRecheck = true;
        }

        // Угловая коллизия: после клампинга пересчитаем bounds один раз.
        // Мяч теперь внутри корректного бокса, новый GetBounds безопасен.
        if (needRecheck)
        {
            b = GetBounds(x, y, z, World.BallRadius);
            if (float.IsInfinity(b.minX)) return;

            if (x <= b.minX)
            {
                x = b.minX;
                vx = MathF.Abs(vx) * World.Bounciness;
            }
            else if (x >= b.maxX)
            {
                x = b.maxX;
                vx = -MathF.Abs(vx) * World.Bounciness;
            }

            if (y <= b.minY)
            {
                y = b.minY;
                vy = MathF.Abs(vy) * World.Bounciness;
            }
            else if (y >= b.maxY)
            {
                y = b.maxY;
                vy = -MathF.Abs(vy) * World.Bounciness;
            }

            if (z <= b.minZ)
            {
                z = b.minZ;
                vz = MathF.Abs(vz) * World.Bounciness;
            }
            else if (z >= b.maxZ)
            {
                z = b.maxZ;
                vz = -MathF.Abs(vz) * World.Bounciness;
            }
        }
    }

    // ── Collision helpers ─────────────────────────────────────────────

    private static bool BallTouchesYZ(float y, float z, Box b, float r) =>
        z >= b.MinZ - r && z <= b.MaxZ + r && y >= b.MinY - r && y <= b.MaxY + r;

    private static bool BallTouchesXZ(float x, float z, Box b, float r) =>
        x >= b.MinX - r && x <= b.MaxX + r && z >= b.MinZ - r && z <= b.MaxZ + r;

    private static bool BallTouchesXY(float x, float y, Box b, float r) =>
        x >= b.MinX - r && x <= b.MaxX + r && y >= b.MinY - r && y <= b.MaxY + r;

    // ── Interval operations ───────────────────────────────────────────

    private (float min, float max) MergeContaining(
        List<(float min, float max)> ranges, float pos)
    {
        if (ranges.Count == 0) return (float.NegativeInfinity, float.PositiveInfinity);

        ranges.Sort((a, b) => a.min.CompareTo(b.min));

        _mergedBuf.Clear();
        _mergedBuf.Add(ranges[0]);
        for (int i = 1; i < ranges.Count; i++)
        {
            var last = _mergedBuf[^1];
            if (ranges[i].min <= last.max + 0.001f)
                _mergedBuf[^1] = (last.min, MathF.Max(last.max, ranges[i].max));
            else
                _mergedBuf.Add(ranges[i]);
        }

        foreach (var (min, max) in _mergedBuf)
            if (pos >= min - 0.01f && pos <= max + 0.01f)
                return (min, max);

        // Мяч вне всех интервалов (прошёл сквозь стену при лаге).
        // Возвращаем ближайший, а не первый — первый может быть из
        // другой комнаты и вызовет телепортацию.
        float bestMin = float.NegativeInfinity, bestMax = float.PositiveInfinity;
        float bestDist = float.MaxValue;
        foreach (var (min, max) in _mergedBuf)
        {
            float mid = (min + max) * 0.5f;
            float d = MathF.Abs(pos - mid);
            if (d < bestDist)
            {
                bestDist = d;
                bestMin = min;
                bestMax = max;
            }
        }

        return (bestMin, bestMax);
    }
}