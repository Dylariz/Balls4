using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

internal sealed class BackroomsLevel
{
    private const float CellSize = 48f;
    private const int RenderR = 3;
    private const int CollR = 1;

    // ── Shared state ──────────────────────────────────────────────────
    private readonly Dictionary<(int, int), CellData> _cells = new();
    private readonly List<Box> _activeBoxes = [];
    private readonly List<LightFixture> _visibleLights = [];
    private readonly List<CellData> _renderCells = [];
    private readonly List<(int, int)> _toEvict = [];

    // ── Subsystems ────────────────────────────────────────────────────
    private LevelGenerator _generator = null!;
    private LevelVboBuilder _vboBuilder = null!;
    private LevelCollision _collision = null!;
    private LevelApi _api = null!;

    // ── Инициализация ─────────────────────────────────────────────────
    public void Initialize()
    {
        _collision = new LevelCollision(_activeBoxes);
        _vboBuilder = new LevelVboBuilder(_cells, _renderCells);
        _api = new LevelApi(_visibleLights, _cells, _activeBoxes);

        const int MaxAttempts = 5;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            _cells.Clear();
            _generator = new LevelGenerator(_cells);

            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                    _generator.EnsureRoomBox(dx, dz);

            _generator.EnsureFullCell(0, 0);
            _generator.EnsureFullCell(0, 1);
            _generator.EnsureFullCell(-1, 0);

            if (SpawnCellHasCorridor())
                break;

            if (attempt == MaxAttempts - 1) break;
        }

        _vboBuilder.WallPaperTex = TextureManager.Create(ProceduralTextures.GenerateWallpaper(), repeat: true);
        _vboBuilder.FloorTex = TextureManager.Create(ProceduralTextures.GenerateFloor(), repeat: true);
        _vboBuilder.FloorNormTex = TextureManager.Create(ProceduralTextures.GenerateFloorNormalMap(), repeat: true);
        _vboBuilder.CeilingTex = TextureManager.Create(ProceduralTextures.GenerateCeiling(), repeat: true);
        _vboBuilder.LightFixTex = TextureManager.Create(LevelApi.GenerateLightFixture(), repeat: false);

        Update(0f, 0f);
    }

    private bool SpawnCellHasCorridor()
    {
        if (!_cells.TryGetValue((0, 0), out var spawn)) return false;
        if (spawn.CorridorN.HasValue || spawn.CorridorE.HasValue) return true;
        if (_cells.TryGetValue((0, 1), out var s) && s.CorridorN.HasValue) return true;
        if (_cells.TryGetValue((-1, 0), out var w) && w.CorridorE.HasValue) return true;
        return false;
    }

    public void SetLightFixtureShader(LightFixtureShader shader)
    {
        _vboBuilder.SetLightFixtureShader(shader);
    }

    // ── Обновление чанков ─────────────────────────────────────────────
    public void Update(float ballX, float ballZ)
    {
        int cx = (int)MathF.Floor(ballX / CellSize);
        int cz = (int)MathF.Floor(ballZ / CellSize);

        for (int dz = -(RenderR + 2); dz <= RenderR + 2; dz++)
        for (int dx = -(RenderR + 2); dx <= RenderR + 2; dx++)
            _generator.EnsureRoomBox(cx + dx, cz + dz);

        for (int dz = -(RenderR + 1); dz <= RenderR + 1; dz++)
        for (int dx = -(RenderR + 1); dx <= RenderR + 1; dx++)
            _generator.EnsureFullCell(cx + dx, cz + dz);

        int compiled = 0;
        for (int dz = -RenderR; dz <= RenderR && compiled < 2; dz++)
        for (int dx = -RenderR; dx <= RenderR && compiled < 2; dx++)
            if (_cells.TryGetValue((cx + dx, cz + dz), out var c) && c.VboId == 0)
            {
                _vboBuilder.CompileCellVbo(cx + dx, cz + dz, c);
                compiled++;
            }

        _activeBoxes.Clear();
        for (int dz = -CollR; dz <= CollR; dz++)
        for (int dx = -CollR; dx <= CollR; dx++)
            if (_cells.TryGetValue((cx + dx, cz + dz), out var c))
                for (int bi = 0; bi < c.OwnedBoxCount; bi++)
                    _activeBoxes.Add(c.GetOwnedBox(bi));

        _visibleLights.Clear();
        _renderCells.Clear();
        for (int dz = -RenderR; dz <= RenderR; dz++)
        for (int dx = -RenderR; dx <= RenderR; dx++)
            if (_cells.TryGetValue((cx + dx, cz + dz), out var c))
            {
                _visibleLights.AddRange(c.Lights);
                _renderCells.Add(c);
            }

        EvictFarCells(cx, cz);
    }

    private void EvictFarCells(int cx, int cz)
    {
        const int R = RenderR + 3;
        _toEvict.Clear();
        foreach (var key in _cells.Keys)
            if (Math.Abs(key.Item1 - cx) > R || Math.Abs(key.Item2 - cz) > R)
                _toEvict.Add(key);
        foreach (var key in _toEvict)
        {
            if (_cells[key].VaoId != 0) GL.DeleteVertexArray(_cells[key].VaoId);
            if (_cells[key].VboId != 0) GL.DeleteBuffers(1, [_cells[key].VboId]);
            if (_cells[key].LightVaoId != 0) GL.DeleteVertexArray(_cells[key].LightVaoId);
            if (_cells[key].LightVboId != 0) GL.DeleteBuffers(1, [_cells[key].LightVboId]);
            _cells.Remove(key);
        }
    }

    // ── Рендеринг ─────────────────────────────────────────────────────
    public void Draw(ShadowShader? shader = null) => _vboBuilder.Draw(shader);

    public void DrawLights(ref Matrix4 projMatrix, ref Matrix4 viewMatrix) => _vboBuilder.DrawLightFixturesVbo(ref projMatrix, ref viewMatrix);

    // ── Коллизии ──────────────────────────────────────────────────────
    public bool IsInsideLevel(float x, float y, float z) => _collision.IsInsideLevel(x, y, z);

    public float GetCeilingY(float x, float y, float z) => _collision.GetCeilingY(x, y, z);

    public float GetFloorY(float x, float y, float z) => _collision.GetFloorY(x, y, z);

    public (float minX, float maxX, float minY, float maxY, float minZ, float maxZ) GetBounds(
        float ballX, float ballY, float ballZ, float radius) => _collision.GetBounds(ballX, ballY, ballZ, radius);

    public (float nx, float ny, float nz, bool grounded) GetGroundNormal(
        float ballX, float ballY, float ballZ, float radius) => _collision.GetGroundNormal(ballX, ballY, ballZ, radius);

    public void ApplyBounce(ref float x, ref float y, ref float z,
        ref float vx, ref float vy, ref float vz)
        => _collision.ApplyBounce(ref x, ref y, ref z, ref vx, ref vy, ref vz);

    // ── API ───────────────────────────────────────────────────────────
    public LevelApi Api => _api;
    public float[] GetLightPositions() => _api.GetLightPositions();

    public (float x, float y, float z) GetSpawnPosition() => _api.GetSpawnPosition();

    public List<(float x, float floorY, float z, float minY, float maxY)> GetCorridorCenters(float nearX, float nearZ, float radius)
        => _api.GetCorridorCenters(nearX, nearZ, radius);

    public List<(float x, float floorY, float z, float minY, float maxY)> GetRoomCenters(float nearX, float nearZ, float radius)
        => _api.GetRoomCenters(nearX, nearZ, radius);

    public bool RayHitsWall(float x1, float y1, float z1, float x2, float y2, float z2)
        => _api.RayHitsWall(x1, y1, z1, x2, y2, z2);
}