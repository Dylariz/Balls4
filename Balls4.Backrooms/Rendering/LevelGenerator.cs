namespace Balls4.Backrooms.Rendering;

internal sealed class LevelGenerator
{
    // ── Параметры генерации ────────────────────────────────────────────
    private const float CellSize = 48f;
    private const float RoomMinW = 18f, RoomMaxW = 32f;
    private const float RoomMinD = 14f, RoomMaxD = 26f;
    private const float RoomMinH = 7f, RoomMaxH = 9.5f;
    private const float FloorY = -4f;
    private const float OffMax = 5f;

    private const float CorrMinW = 4f, CorrMaxW = 8f;
    private const float CorrMinH = 3.5f;
    private const float CorrMaxH = 6f;
    private const float CorrRaisedChance = 0.12f;
    private const float CorrRaisedMinY = 1.0f;
    private const float CorrRaisedMaxY = 1.6f;

    private readonly Dictionary<(int, int), CellData> _cells;
    private readonly List<LightFixture> _visibleLights;
    private readonly uint _seed;

    public LevelGenerator(
        Dictionary<(int, int), CellData> cells,
        List<LightFixture> visibleLights)
    {
        _cells = cells;
        _visibleLights = visibleLights;
        _seed = (uint)Random.Shared.Next();
    }

    public void EnsureRoomBox(int cx, int cz)
    {
        if (_cells.ContainsKey((cx, cz))) return;

        uint h = Hash(cx, cz, 0);
        float rw = RoomMinW + (h & 0xFF) / 255f * (RoomMaxW - RoomMinW);
        float rd = RoomMinD + ((h >> 8) & 0xFF) / 255f * (RoomMaxD - RoomMinD);
        float rh = RoomMinH + ((h >> 16) & 0xFF) / 255f * (RoomMaxH - RoomMinH);

        float maxOffX = (CellSize - rw) / 2f - 1f;
        float maxOffZ = (CellSize - rd) / 2f - 1f;
        float offX = Math.Clamp(((h >> 24) & 0xFF) / 255f * 2f - 1f, -1f, 1f) * Math.Min(OffMax, maxOffX);
        float offZ = Math.Clamp(Hash(cx, cz, 5) / (float)uint.MaxValue * 2f - 1f, -1f, 1f) * Math.Min(OffMax, maxOffZ);

        float centerX = cx * CellSize + offX;
        float centerZ = cz * CellSize + offZ;
        float ceilY = FloorY + rh;

        _cells[(cx, cz)] = new CellData
        {
            Room = new Box
            {
                MinX = centerX - rw / 2, MaxX = centerX + rw / 2,
                MinY = FloorY, MaxY = ceilY,
                MinZ = centerZ - rd / 2, MaxZ = centerZ + rd / 2,
                Type = BoxType.Room
            }
        };
    }

    public void EnsureFullCell(int cx, int cz)
    {
        if (!_cells.TryGetValue((cx, cz), out var cell) || cell.FullyGenerated) return;
        cell.FullyGenerated = true;
        var room = cell.Room;

        // ── North corridor: (cx,cz) → (cx,cz-1) ──────────────────────
        if (_cells.TryGetValue((cx, cz - 1), out var nCell) && (Hash(cx, cz, 1) & 0xFF) >= 60)
        {
            var nRoom = nCell.Room;
            float ovMin = MathF.Max(room.MinX, nRoom.MinX);
            float ovMax = MathF.Min(room.MaxX, nRoom.MaxX);
            float ovWidth = ovMax - ovMin;

            if (ovWidth >= CorrMinW)
            {
                float cw = Math.Clamp(CorrMinW + (Hash(cx, cz, 3) & 0xFF) / 255f * (CorrMaxW - CorrMinW),
                    CorrMinW, Math.Min(CorrMaxW, ovWidth * 0.8f));
                float pos = (Hash(cx, cz, 7) & 0xFF) / 255f;
                float corrCenterX = ovMin + cw / 2f + pos * (ovWidth - cw);

                float maxCeil = MathF.Min(room.MaxY, nRoom.MaxY);
                float corrH = CorrMinH + (Hash(cx, cz, 9) & 0xFF) / 255f * (CorrMaxH - CorrMinH);
                float corrCeil = MathF.Min(FloorY + corrH, maxCeil);

                float corrFloorY = FloorY;
                uint raisedH = Hash(cx, cz, 11);
                if ((raisedH & 0xFF) < (uint)(CorrRaisedChance * 256f))
                {
                    float raiseBy = CorrRaisedMinY + ((raisedH >> 8) & 0xFF) / 255f * (CorrRaisedMaxY - CorrRaisedMinY);
                    corrFloorY = FloorY + raiseBy;
                    if (corrCeil - corrFloorY < 2.5f)
                        corrFloorY = corrCeil - 2.5f;
                }

                cell.CorridorN = new Box
                {
                    MinX = corrCenterX - cw / 2, MaxX = corrCenterX + cw / 2,
                    MinY = corrFloorY, MaxY = corrCeil,
                    MinZ = nRoom.MaxZ, MaxZ = room.MinZ,
                    Type = BoxType.Corridor
                };
            }
        }

        // ── East corridor: (cx,cz) → (cx+1,cz) ───────────────────────
        if (_cells.TryGetValue((cx + 1, cz), out var eCell) && (Hash(cx, cz, 2) & 0xFF) >= 60)
        {
            var eRoom = eCell.Room;
            float ovMin = MathF.Max(room.MinZ, eRoom.MinZ);
            float ovMax = MathF.Min(room.MaxZ, eRoom.MaxZ);
            float ovWidth = ovMax - ovMin;

            if (ovWidth >= CorrMinW)
            {
                float cw = Math.Clamp(CorrMinW + (Hash(cx, cz, 4) & 0xFF) / 255f * (CorrMaxW - CorrMinW),
                    CorrMinW, Math.Min(CorrMaxW, ovWidth * 0.8f));
                float pos = (Hash(cx, cz, 8) & 0xFF) / 255f;
                float corrCenterZ = ovMin + cw / 2f + pos * (ovWidth - cw);

                float maxCeil = MathF.Min(room.MaxY, eRoom.MaxY);
                float corrH = CorrMinH + (Hash(cx, cz, 10) & 0xFF) / 255f * (CorrMaxH - CorrMinH);
                float corrCeil = MathF.Min(FloorY + corrH, maxCeil);

                float corrFloorY = FloorY;
                uint raisedH = Hash(cx, cz, 12);
                if ((raisedH & 0xFF) < (uint)(CorrRaisedChance * 256f))
                {
                    float raiseBy = CorrRaisedMinY + ((raisedH >> 8) & 0xFF) / 255f * (CorrRaisedMaxY - CorrRaisedMinY);
                    corrFloorY = FloorY + raiseBy;
                    if (corrCeil - corrFloorY < 2.5f)
                        corrFloorY = corrCeil - 2.5f;
                }

                cell.CorridorE = new Box
                {
                    MinX = room.MaxX, MaxX = eRoom.MinX,
                    MinY = corrFloorY, MaxY = corrCeil,
                    MinZ = corrCenterZ - cw / 2, MaxZ = corrCenterZ + cw / 2,
                    Type = BoxType.Corridor
                };
            }
        }

        // ── Лампы ─────────────────────────────────────────────────────
        float w = room.MaxX - room.MinX, d = room.MaxZ - room.MinZ;
        float area = w * d;
        int nn = area > 400f ? 4 : area > 200f ? 2 : 1;
        float[] xF = nn == 1 ? [0.5f] : nn == 2 ? [0.3f, 0.7f] : [0.25f, 0.75f, 0.25f, 0.75f];
        float[] zF = nn == 1 ? [0.5f] : nn == 2 ? [0.5f, 0.5f] : [0.3f, 0.3f, 0.7f, 0.7f];
        float lampY = room.MaxY - 0.15f;
        for (int i = 0; i < nn; i++)
            cell.Lights.Add(new LightFixture
            {
                X = room.MinX + w * xF[i],
                Z = room.MinZ + d * zF[i],
                Y = lampY,
                W = 2.5f, D = 0.9f
            });
    }

    public uint Hash(int x, int z, int salt)
    {
        uint h = _seed ^ (uint)(x * 1664525 + z * 1013904223 + salt * 22695477);
        h ^= h >> 17;
        h *= 0xbf324c81u;
        h ^= h >> 13;
        return h;
    }
}