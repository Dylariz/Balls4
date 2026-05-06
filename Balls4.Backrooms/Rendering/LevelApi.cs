namespace Balls4.Backrooms.Rendering;

internal sealed class LevelApi
{
    private const float FloorY = -4f;

    private readonly List<LightFixture> _visibleLights;
    private readonly Dictionary<(int, int), CellData> _cells;
    private readonly List<Box> _activeBoxes;

    private float[] _lightPosBuf = new float[64];

    public LevelApi(
        List<LightFixture> visibleLights,
        Dictionary<(int, int), CellData> cells,
        List<Box> activeBoxes)
    {
        _visibleLights = visibleLights;
        _cells = cells;
        _activeBoxes = activeBoxes;
    }

    public float[] GetLightPositions()
    {
        int n = _visibleLights.Count;
        int needed = n * 4;
        if (_lightPosBuf.Length < needed)
            _lightPosBuf = new float[needed];
        for (int i = 0; i < n; i++)
        {
            _lightPosBuf[i * 4] = _visibleLights[i].X;
            _lightPosBuf[i * 4 + 1] = _visibleLights[i].Y - 1f;
            _lightPosBuf[i * 4 + 2] = _visibleLights[i].Z;
            _lightPosBuf[i * 4 + 3] = 1f;
        }

        return _lightPosBuf;
    }

    public static Bitmap GenerateLightFixture()
    {
        int w = 128, h = 64;
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(245, 240, 225));

        using (var framePen = new Pen(Color.FromArgb(180, 175, 160), 3f))
            g.DrawRectangle(framePen, 3, 3, w - 6, h - 6);

        using (var panelBrush = new SolidBrush(Color.FromArgb(255, 250, 240)))
            g.FillRectangle(panelBrush, 8, 8, w - 16, h - 16);

        using (var linePen = new Pen(Color.FromArgb(35, 30, 25), 2f))
        {
            g.DrawLine(linePen, w / 2, 3, w / 2, h - 3);
            g.DrawLine(linePen, 3, h / 2, w - 3, h / 2);
        }

        using (var glow = new SolidBrush(Color.FromArgb(30, 255, 255, 240)))
            g.FillRectangle(glow, 12, 12, w - 24, h - 24);

        return bmp;
    }

    public (float x, float y, float z) GetSpawnPosition()
    {
        if (_cells.TryGetValue((0, 0), out var c))
        {
            var room = c.Room;
            float cx = (room.MinX + room.MaxX) / 2f;
            float cz = (room.MinZ + room.MaxZ) / 2f;
            return (cx, room.MinY + 1.5f, cz);
        }

        return (0f, FloorY + 1.5f, 0f);
    }

    public List<(float x, float floorY, float z, float minY, float maxY)> GetCorridorCenters(float nearX, float nearZ, float radius)
    {
        var result = new List<(float, float, float, float, float)>();
        foreach (var cell in _cells.Values)
        {
            if (cell.CorridorN.HasValue)
            {
                var c = cell.CorridorN.Value;
                float cx = (c.MinX + c.MaxX) * 0.5f;
                float cz = (c.MinZ + c.MaxZ) * 0.5f;
                if (MathF.Abs(cx - nearX) <= radius && MathF.Abs(cz - nearZ) <= radius)
                    result.Add((cx, c.MinY, cz, c.MinY, c.MaxY));
            }

            if (cell.CorridorE.HasValue)
            {
                var c = cell.CorridorE.Value;
                float cx = (c.MinX + c.MaxX) * 0.5f;
                float cz = (c.MinZ + c.MaxZ) * 0.5f;
                if (MathF.Abs(cx - nearX) <= radius && MathF.Abs(cz - nearZ) <= radius)
                    result.Add((cx, c.MinY, cz, c.MinY, c.MaxY));
            }
        }

        return result;
    }

    public List<(float x, float floorY, float z, float minY, float maxY)> GetRoomCenters(float nearX, float nearZ, float radius)
    {
        var result = new List<(float, float, float, float, float)>();
        foreach (var cell in _cells.Values)
        {
            var r = cell.Room;
            float cx = (r.MinX + r.MaxX) * 0.5f;
            float cz = (r.MinZ + r.MaxZ) * 0.5f;
            if (MathF.Abs(cx - nearX) <= radius && MathF.Abs(cz - nearZ) <= radius)
                result.Add((cx, r.MinY, cz, r.MinY, r.MaxY));
        }

        return result;
    }

    /// <summary>Найти ближайшую к (x,y,z) стену и вернуть точку на ней на высоте y.</summary>
    public (float x, float y, float z) FindNearestWallPoint(float x, float y, float z, float maxDist = 8f)
    {
        float bestDist = maxDist;
        float wx = x, wy = y, wz = z;

        foreach (var b in _activeBoxes)
        {
            // Проверяем 4 вертикальные грани бокса
            float[] facesX = [b.MinX, b.MaxX];
            foreach (float fx in facesX)
            {
                float d = MathF.Abs(fx - x);
                if (d < bestDist && z > b.MinZ && z < b.MaxZ && y > b.MinY && y < b.MaxY)
                {
                    bestDist = d;
                    wx = fx;
                    wy = y;
                    wz = z;
                }
            }

            float[] facesZ = [b.MinZ, b.MaxZ];
            foreach (float fz in facesZ)
            {
                float d = MathF.Abs(fz - z);
                if (d < bestDist && x > b.MinX && x < b.MaxX && y > b.MinY && y < b.MaxY)
                {
                    bestDist = d;
                    wx = x;
                    wy = y;
                    wz = fz;
                }
            }
        }

        return (wx, wy, wz);
    }

    public bool RayHitsWall(float x1, float y1, float z1, float x2, float y2, float z2)
    {
        const int Steps = 16;
        bool wasInside = false;
        for (int i = 0; i <= Steps; i++)
        {
            float t = (float)i / Steps;
            float px = x1 + t * (x2 - x1);
            float py = y1 + t * (y2 - y1);
            float pz = z1 + t * (z2 - z1);

            bool inside = false;
            foreach (var b in _activeBoxes)
            {
                if (px > b.MinX && px < b.MaxX &&
                    py > b.MinY && py < b.MaxY &&
                    pz > b.MinZ && pz < b.MaxZ)
                {
                    inside = true;
                    break;
                }
            }

            if (wasInside && !inside) return true;
            wasInside = inside;
        }

        return false;
    }
}