using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Rendering;

internal sealed class LevelVboBuilder
{
    /// <summary>Масштаб UV стен: 1 текстурный повтор = WallUvScale метров стены.</summary>
    private const float WallUvScale = 3f;

    /// <summary>Vertex stride: pos(3) + normal(3) + tc+ao(3) = 9 floats = 36 bytes.</summary>
    private const int Stride = 9;

    private readonly Dictionary<(int, int), CellData> _cells;
    private readonly List<CellData> _renderCells;
    private readonly List<(float min, float max)> _wallSegBuf = new(8);
    private readonly List<(float min, float max)> _blockersBuf = new(16);
    private readonly List<(float min, float max)> _subtractBuf = new(16);

    public GlTexture? WallPaperTex { get; set; }
    public GlTexture? FloorTex { get; set; }
    public GlTexture? FloorNormTex { get; set; }
    public GlTexture? CeilingTex { get; set; }
    public GlTexture? LightFixTex { get; set; }

    public LevelVboBuilder(Dictionary<(int, int), CellData> cells, List<CellData> renderCells)
    {
        _cells = cells;
        _renderCells = renderCells;
    }

    public void CompileCellVbo(int cx, int cz, CellData cell)
    {
        var ctx = new List<Box>();
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (_cells.TryGetValue((cx + dx, cz + dz), out var nb))
                    for (int bi = 0; bi < nb.OwnedBoxCount; bi++)
                        ctx.Add(nb.GetOwnedBox(bi));

        var buf = new List<float>();

        // Пол
        int floorStart = 0;
        for (int bi = 0; bi < cell.OwnedBoxCount; bi++)
        {
            var b = cell.GetOwnedBox(bi);
            EmitTessFloorCeil(buf, b.MinX, b.MaxX, b.MinZ, b.MaxZ, b.MinY, +1f, tf: 3f, ctx);
        }

        cell.FloorStart = floorStart;
        cell.FloorCount = buf.Count / Stride - floorStart;

        // Потолок
        int ceilStart = buf.Count / Stride;
        for (int bi = 0; bi < cell.OwnedBoxCount; bi++)
        {
            var b = cell.GetOwnedBox(bi);
            EmitTessFloorCeil(buf, b.MinX, b.MaxX, b.MinZ, b.MaxZ, b.MaxY, -1f, tf: 2f, ctx, flipY: true);
        }

        cell.CeilStart = ceilStart;
        cell.CeilCount = buf.Count / Stride - ceilStart;

        // Стены
        int wallStart = buf.Count / Stride;
        for (int bi = 0; bi < cell.OwnedBoxCount; bi++)
            EmitWallsVbo(buf, cell.GetOwnedBox(bi), ctx);
        cell.WallStart = wallStart;
        cell.WallCount = buf.Count / Stride - wallStart;

        float[] data = buf.ToArray();
        uint[] ids = new uint[1];
        GL.GenBuffers(1, ids);
        GL.BindBuffer(BufferTarget.ArrayBuffer, ids[0]);
        BufferFloatData(BufferTarget.ArrayBuffer, data, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

        cell.VboId = ids[0];
        cell.VertexCount = data.Length / Stride;

        // VBO светильников (8-float format, no AO)
        if (cell.Lights.Count > 0)
        {
            var lBuf = new List<float>();

            cell.LightPanelStart = 0;
            foreach (var l in cell.Lights)
                EmitLightPanel(lBuf, l);
            cell.LightPanelCount = lBuf.Count / 8 - cell.LightPanelStart;

            cell.LightSideStart = lBuf.Count / 8;
            foreach (var l in cell.Lights)
                EmitLightSides(lBuf, l);
            cell.LightSideCount = lBuf.Count / 8 - cell.LightSideStart;

            float[] lData = lBuf.ToArray();
            uint[] lIds = new uint[1];
            GL.GenBuffers(1, lIds);
            GL.BindBuffer(BufferTarget.ArrayBuffer, lIds[0]);
            BufferFloatData(BufferTarget.ArrayBuffer, lData, BufferUsageHint.StaticDraw);
            GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

            cell.LightVboId = lIds[0];
            cell.LightVertexCount = lData.Length / 8;
        }
    }

    // ── Рендеринг ─────────────────────────────────────────────────────

    public void Draw(ShadowShader? shader = null)
    {
        GL.Disable(EnableCap.CullFace);

        GL.EnableClientState(ArrayCap.VertexArray);
        GL.EnableClientState(ArrayCap.NormalArray);
        GL.EnableClientState(ArrayCap.TextureCoordArray);

        foreach (var cell in _renderCells)
        {
            if (cell.VboId == 0) continue;
            GL.BindBuffer(BufferTarget.ArrayBuffer, cell.VboId);
            GL.VertexPointer(3, VertexPointerType.Float, 36, IntPtr.Zero);
            GL.NormalPointer(NormalPointerType.Float, 36, (IntPtr)12);
            GL.TexCoordPointer(3, TexCoordPointerType.Float, 36, (IntPtr)24);

            // Пол
            if (cell.FloorCount > 0)
            {
                BindOrDisable(FloorTex);
                if (shader != null)
                {
                    shader.SetTint(0.82f, 0.72f, 0.52f);
                    shader.EnableNormalMap(FloorNormTex);
                }
                else GL.Color3(0.82f, 0.72f, 0.52f);

                GL.DrawArrays(PrimitiveType.Triangles, cell.FloorStart, cell.FloorCount);
                if (shader != null) shader.DisableNormalMap();
            }

            // Потолок
            if (cell.CeilCount > 0)
            {
                BindOrDisable(CeilingTex);
                if (shader != null) shader.SetTint(0.75f, 0.72f, 0.65f);
                else GL.Color3(0.75f, 0.72f, 0.65f);
                GL.DrawArrays(PrimitiveType.Triangles, cell.CeilStart, cell.CeilCount);
            }

            // Стены
            if (cell.WallCount > 0)
            {
                BindOrDisable(WallPaperTex);
                if (shader != null) shader.SetTint(0.95f, 0.88f, 0.62f);
                else GL.Color3(0.95f, 0.88f, 0.62f);
                GL.DrawArrays(PrimitiveType.Triangles, cell.WallStart, cell.WallCount);
            }
        }

        GL.DisableClientState(ArrayCap.TextureCoordArray);
        GL.DisableClientState(ArrayCap.NormalArray);
        GL.DisableClientState(ArrayCap.VertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    public void DrawLightFixturesVbo()
    {
        if (LightFixTex == null) return;

        float[] emissive = [0.85f, 0.82f, 0.72f, 1f];
        float[] noEmit = [0f, 0f, 0f, 1f];

        GL.EnableClientState(ArrayCap.VertexArray);
        GL.EnableClientState(ArrayCap.NormalArray);
        GL.EnableClientState(ArrayCap.TextureCoordArray);

        foreach (var cell in _renderCells)
        {
            if (cell.LightVboId == 0) continue;
            GL.BindBuffer(BufferTarget.ArrayBuffer, cell.LightVboId);
            GL.VertexPointer(3, VertexPointerType.Float, 32, IntPtr.Zero);
            GL.NormalPointer(NormalPointerType.Float, 32, (IntPtr)12);
            GL.TexCoordPointer(2, TexCoordPointerType.Float, 32, (IntPtr)24);

            // Emissive текстурированные панели
            if (cell.LightPanelCount > 0)
            {
                GL.Material(TriangleFace.Front, MaterialParameter.Emission, emissive);
                GL.BindTexture(TextureTarget.Texture2D, LightFixTex.Id);
                GL.Enable(EnableCap.Texture2D);
                GL.Color3(1f, 1f, 1f);
                GL.DrawArrays(PrimitiveType.Triangles, cell.LightPanelStart, cell.LightPanelCount);
                GL.Disable(EnableCap.Texture2D);
            }

            // Боковины
            if (cell.LightSideCount > 0)
            {
                GL.Material(TriangleFace.Front, MaterialParameter.Emission, noEmit);
                GL.Color3(0.55f, 0.52f, 0.45f);
                GL.DrawArrays(PrimitiveType.Triangles, cell.LightSideStart, cell.LightSideCount);
            }
        }

        GL.DisableClientState(ArrayCap.TextureCoordArray);
        GL.DisableClientState(ArrayCap.NormalArray);
        GL.DisableClientState(ArrayCap.VertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

        GL.Material(TriangleFace.Front, MaterialParameter.Emission, noEmit);
    }

    // ── Стены ─────────────────────────────────────────────────────────

    private void EmitWallsVbo(List<float> buf, Box b, IReadOnlyList<Box> allBoxes)
    {
        GetWallSegments(b, WallSide.North, allBoxes, _wallSegBuf);
        foreach (var (x1, x2) in _wallSegBuf)
            EmitTessWallX(buf, x1, x2, b.MinY, b.MaxY, b.MinZ, 0f, 0f, 1f, allBoxes);
        GetWallSegments(b, WallSide.South, allBoxes, _wallSegBuf);
        foreach (var (x1, x2) in _wallSegBuf)
            EmitTessWallX(buf, x1, x2, b.MinY, b.MaxY, b.MaxZ, 0f, 0f, -1f, allBoxes);
        GetWallSegments(b, WallSide.West, allBoxes, _wallSegBuf);
        foreach (var (z1, z2) in _wallSegBuf)
            EmitTessWallZ(buf, z2, z1, b.MinY, b.MaxY, b.MinX, 1f, 0f, 0f, allBoxes);
        GetWallSegments(b, WallSide.East, allBoxes, _wallSegBuf);
        foreach (var (z1, z2) in _wallSegBuf)
            EmitTessWallZ(buf, z1, z2, b.MinY, b.MaxY, b.MaxX, -1f, 0f, 0f, allBoxes);
        EmitWallPatchesVbo(buf, b, allBoxes);
    }

    private void EmitWallPatchesVbo(List<float> buf, Box b, IReadOnlyList<Box> allBoxes)
    {
        foreach (var other in allBoxes)
        {
            if (NearlyEqual(other.MinX, b.MinX) &&
                NearlyEqual(other.MaxX, b.MaxX) &&
                NearlyEqual(other.MinY, b.MinY) &&
                NearlyEqual(other.MaxY, b.MaxY) &&
                NearlyEqual(other.MinZ, b.MinZ) &&
                NearlyEqual(other.MaxZ, b.MaxZ))
                continue;

            if (other.MinY >= b.MaxY - 0.01f || other.MaxY <= b.MinY + 0.01f) continue;

            if (MathF.Abs(other.MinZ - b.MinZ) < 0.01f || MathF.Abs(other.MaxZ - b.MinZ) < 0.01f)
            {
                float x1 = MathF.Max(other.MinX, b.MinX);
                float x2 = MathF.Min(other.MaxX, b.MaxX);
                if (x2 > x1 + 0.01f)
                {
                    if (other.MaxY < b.MaxY - 0.01f && other.MaxY > b.MinY + 0.01f)
                        EmitTessWallX(buf, x1, x2, other.MaxY, b.MaxY, b.MinZ, 0f, 0f, 1f, allBoxes);
                    if (other.MinY > b.MinY + 0.01f)
                        EmitTessWallX(buf, x1, x2, b.MinY, other.MinY, b.MinZ, 0f, 0f, 1f, allBoxes);
                }
            }

            if (MathF.Abs(other.MinZ - b.MaxZ) < 0.01f || MathF.Abs(other.MaxZ - b.MaxZ) < 0.01f)
            {
                float x1 = MathF.Max(other.MinX, b.MinX);
                float x2 = MathF.Min(other.MaxX, b.MaxX);
                if (x2 > x1 + 0.01f)
                {
                    if (other.MaxY < b.MaxY - 0.01f && other.MaxY > b.MinY + 0.01f)
                        EmitTessWallX(buf, x2, x1, other.MaxY, b.MaxY, b.MaxZ, 0f, 0f, -1f, allBoxes);
                    if (other.MinY > b.MinY + 0.01f)
                        EmitTessWallX(buf, x2, x1, b.MinY, other.MinY, b.MaxZ, 0f, 0f, -1f, allBoxes);
                }
            }

            if (MathF.Abs(other.MinX - b.MinX) < 0.01f || MathF.Abs(other.MaxX - b.MinX) < 0.01f)
            {
                float z1 = MathF.Max(other.MinZ, b.MinZ);
                float z2 = MathF.Min(other.MaxZ, b.MaxZ);
                if (z2 > z1 + 0.01f)
                {
                    if (other.MaxY < b.MaxY - 0.01f && other.MaxY > b.MinY + 0.01f)
                        EmitTessWallZ(buf, z2, z1, other.MaxY, b.MaxY, b.MinX, 1f, 0f, 0f, allBoxes);
                    if (other.MinY > b.MinY + 0.01f)
                        EmitTessWallZ(buf, z2, z1, b.MinY, other.MinY, b.MinX, 1f, 0f, 0f, allBoxes);
                }
            }

            if (MathF.Abs(other.MinX - b.MaxX) < 0.01f || MathF.Abs(other.MaxX - b.MaxX) < 0.01f)
            {
                float z1 = MathF.Max(other.MinZ, b.MinZ);
                float z2 = MathF.Min(other.MaxZ, b.MaxZ);
                if (z2 > z1 + 0.01f)
                {
                    if (other.MaxY < b.MaxY - 0.01f && other.MaxY > b.MinY + 0.01f)
                        EmitTessWallZ(buf, z1, z2, other.MaxY, b.MaxY, b.MaxX, -1f, 0f, 0f, allBoxes);
                    if (other.MinY > b.MinY + 0.01f)
                        EmitTessWallZ(buf, z1, z2, b.MinY, other.MinY, b.MaxX, -1f, 0f, 0f, allBoxes);
                }
            }
        }
    }

    // ── Сегментация стен ──────────────────────────────────────────────

    public void GetWallSegments(
        Box b, WallSide side, IReadOnlyList<Box> allBoxes, List<(float min, float max)> result)
    {
        result.Clear();

        float planeCoord, rangeMin, rangeMax;
        switch (side)
        {
            case WallSide.North:
                planeCoord = b.MinZ;
                rangeMin = b.MinX;
                rangeMax = b.MaxX;
                break;
            case WallSide.South:
                planeCoord = b.MaxZ;
                rangeMin = b.MinX;
                rangeMax = b.MaxX;
                break;
            case WallSide.West:
                planeCoord = b.MinX;
                rangeMin = b.MinZ;
                rangeMax = b.MaxZ;
                break;
            case WallSide.East:
                planeCoord = b.MaxX;
                rangeMin = b.MinZ;
                rangeMax = b.MaxZ;
                break;
            default: return;
        }

        bool isXPlane = side == WallSide.West || side == WallSide.East;
        _blockersBuf.Clear();

        foreach (var other in allBoxes)
        {
            if (NearlyEqual(other.MinX, b.MinX) &&
                NearlyEqual(other.MaxX, b.MaxX) &&
                NearlyEqual(other.MinY, b.MinY) &&
                NearlyEqual(other.MaxY, b.MaxY) &&
                NearlyEqual(other.MinZ, b.MinZ) &&
                NearlyEqual(other.MaxZ, b.MaxZ))
                continue;

            if (other.MinY >= b.MaxY - 0.01f || other.MaxY <= b.MinY + 0.01f) continue;

            float oMin, oMax;
            bool touches;
            if (isXPlane)
            {
                touches = MathF.Abs(other.MinX - planeCoord) < 0.01f
                    || MathF.Abs(other.MaxX - planeCoord) < 0.01f;
                oMin = other.MinZ;
                oMax = other.MaxZ;
            }
            else
            {
                touches = MathF.Abs(other.MinZ - planeCoord) < 0.01f
                    || MathF.Abs(other.MaxZ - planeCoord) < 0.01f;
                oMin = other.MinX;
                oMax = other.MaxX;
            }

            if (!touches) continue;

            float clampedMin = MathF.Max(oMin, rangeMin);
            float clampedMax = MathF.Min(oMax, rangeMax);
            if (clampedMin < clampedMax) _blockersBuf.Add((clampedMin, clampedMax));
        }

        SubtractIntervals(rangeMin, rangeMax, _blockersBuf, result);
    }

    // ── Vertex AO ─────────────────────────────────────────────────────

    private static float ComputeAO(float x, float y, float z, IReadOnlyList<Box> allBoxes)
    {
        float minDist = 100f;
        bool insideAny = false;

        for (int i = 0; i < allBoxes.Count; i++)
        {
            var b = allBoxes[i];
            if (x > b.MinX && x < b.MaxX && y > b.MinY && y < b.MaxY && z > b.MinZ && z < b.MaxZ)
            {
                insideAny = true;
                float dx = MathF.Min(x - b.MinX, b.MaxX - x);
                float dz = MathF.Min(z - b.MinZ, b.MaxZ - z);
                float dist = MathF.Min(dx, dz);
                minDist = MathF.Min(minDist, dist);
            }
            else
            {
                float cx = Math.Clamp(x, b.MinX, b.MaxX);
                float cz = Math.Clamp(z, b.MinZ, b.MaxZ);
                float cy = Math.Clamp(y, b.MinY, b.MaxY);
                float d = MathF.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz) + (y - cy) * (y - cy));
                minDist = MathF.Min(minDist, d);
            }
        }

        if (!insideAny) return 0.3f;

        float t = Math.Clamp(minDist / 4f, 0f, 1f);
        return 0.2f + 0.8f * t * t;
    }

    // ── Emit (9-float: pos3 + normal3 + tc2 + ao1) ───────────────────

    private static void Emit(List<float> buf, float px, float py, float pz,
        float nx, float ny, float nz, float s, float t, float ao)
    {
        buf.Add(px); buf.Add(py); buf.Add(pz);
        buf.Add(nx); buf.Add(ny); buf.Add(nz);
        buf.Add(s); buf.Add(t);
        buf.Add(ao);
    }

    // ── Тесселяция (single quad per surface) ──────────────────────────

    private static void EmitTessFloorCeil(List<float> buf, float xMin, float xMax, float zMin, float zMax,
        float height, float ny, float tf, IReadOnlyList<Box> allBoxes, bool flipY = false)
    {
        float ao00 = ComputeAO(xMin, height, zMin, allBoxes);
        float ao10 = ComputeAO(xMax, height, zMin, allBoxes);
        float ao01 = ComputeAO(xMin, height, zMax, allBoxes);
        float ao11 = ComputeAO(xMax, height, zMax, allBoxes);

        if (flipY)
        {
            Emit(buf, xMin, height, zMax, 0f, ny, 0f, 0f, tf, ao01);
            Emit(buf, xMax, height, zMax, 0f, ny, 0f, tf, tf, ao11);
            Emit(buf, xMin, height, zMin, 0f, ny, 0f, 0f, 0f, ao00);

            Emit(buf, xMax, height, zMax, 0f, ny, 0f, tf, tf, ao11);
            Emit(buf, xMax, height, zMin, 0f, ny, 0f, tf, 0f, ao10);
            Emit(buf, xMin, height, zMin, 0f, ny, 0f, 0f, 0f, ao00);
        }
        else
        {
            Emit(buf, xMin, height, zMin, 0f, ny, 0f, 0f, 0f, ao00);
            Emit(buf, xMax, height, zMin, 0f, ny, 0f, tf, 0f, ao10);
            Emit(buf, xMin, height, zMax, 0f, ny, 0f, 0f, tf, ao01);

            Emit(buf, xMax, height, zMin, 0f, ny, 0f, tf, 0f, ao10);
            Emit(buf, xMax, height, zMax, 0f, ny, 0f, tf, tf, ao11);
            Emit(buf, xMin, height, zMax, 0f, ny, 0f, 0f, tf, ao01);
        }
    }

    private static void EmitTessWallX(List<float> buf, float xFrom, float xTo, float yMin, float yMax,
        float z, float nx, float ny, float nz, IReadOnlyList<Box> allBoxes)
    {
        float aoBL = ComputeAO(xFrom, yMin, z, allBoxes);
        float aoBR = ComputeAO(xTo, yMin, z, allBoxes);
        float aoTL = ComputeAO(xFrom, yMax, z, allBoxes);
        float aoTR = ComputeAO(xTo, yMax, z, allBoxes);

        Emit(buf, xFrom, yMax, z, nx, ny, nz, xFrom / WallUvScale, yMax / WallUvScale, aoTL);
        Emit(buf, xFrom, yMin, z, nx, ny, nz, xFrom / WallUvScale, yMin / WallUvScale, aoBL);
        Emit(buf, xTo,   yMin, z, nx, ny, nz, xTo   / WallUvScale, yMin / WallUvScale, aoBR);

        Emit(buf, xFrom, yMax, z, nx, ny, nz, xFrom / WallUvScale, yMax / WallUvScale, aoTL);
        Emit(buf, xTo,   yMin, z, nx, ny, nz, xTo   / WallUvScale, yMin / WallUvScale, aoBR);
        Emit(buf, xTo,   yMax, z, nx, ny, nz, xTo   / WallUvScale, yMax / WallUvScale, aoTR);
    }

    private static void EmitTessWallZ(List<float> buf, float zFrom, float zTo, float yMin, float yMax,
        float x, float nx, float ny, float nz, IReadOnlyList<Box> allBoxes)
    {
        float aoBL = ComputeAO(x, yMin, zFrom, allBoxes);
        float aoBR = ComputeAO(x, yMin, zTo, allBoxes);
        float aoTL = ComputeAO(x, yMax, zFrom, allBoxes);
        float aoTR = ComputeAO(x, yMax, zTo, allBoxes);

        Emit(buf, x, yMax, zFrom, nx, ny, nz, zFrom / WallUvScale, yMax / WallUvScale, aoTL);
        Emit(buf, x, yMin, zFrom, nx, ny, nz, zFrom / WallUvScale, yMin / WallUvScale, aoBL);
        Emit(buf, x, yMin, zTo,   nx, ny, nz, zTo   / WallUvScale, yMin / WallUvScale, aoBR);

        Emit(buf, x, yMax, zFrom, nx, ny, nz, zFrom / WallUvScale, yMax / WallUvScale, aoTL);
        Emit(buf, x, yMin, zTo,   nx, ny, nz, zTo   / WallUvScale, yMin / WallUvScale, aoBR);
        Emit(buf, x, yMax, zTo,   nx, ny, nz, zTo   / WallUvScale, yMax / WallUvScale, aoTR);
    }

    // ── Светильники (8-float format, no AO) ───────────────────────────

    private static void EmitLightPanel(List<float> buf, LightFixture l)
    {
        float y = l.Y, hw = l.W * 0.5f, hd = l.D * 0.5f;
        float nx = 0f, ny = -1f, nz = 0f;

        EmitLight(buf, l.X - hw, y, l.Z - hd, nx, ny, nz, 0f, 0f);
        EmitLight(buf, l.X + hw, y, l.Z - hd, nx, ny, nz, 1f, 0f);
        EmitLight(buf, l.X + hw, y, l.Z + hd, nx, ny, nz, 1f, 1f);

        EmitLight(buf, l.X - hw, y, l.Z - hd, nx, ny, nz, 0f, 0f);
        EmitLight(buf, l.X + hw, y, l.Z + hd, nx, ny, nz, 1f, 1f);
        EmitLight(buf, l.X - hw, y, l.Z + hd, nx, ny, nz, 0f, 1f);
    }

    private static void EmitLightSides(List<float> buf, LightFixture l)
    {
        float y = l.Y, hw = l.W * 0.5f, hd = l.D * 0.5f, d = 0.15f;

        EmitQuadLight(buf,
            l.X - hw, y - d, l.Z + hd, 0f, 0f, 1f,
            l.X + hw, y - d, l.Z + hd,
            l.X + hw, y, l.Z + hd,
            l.X - hw, y, l.Z + hd);

        EmitQuadLight(buf,
            l.X + hw, y - d, l.Z - hd, 0f, 0f, -1f,
            l.X - hw, y - d, l.Z - hd,
            l.X - hw, y, l.Z - hd,
            l.X + hw, y, l.Z - hd);

        EmitQuadLight(buf,
            l.X - hw, y - d, l.Z - hd, -1f, 0f, 0f,
            l.X - hw, y - d, l.Z + hd,
            l.X - hw, y, l.Z + hd,
            l.X - hw, y, l.Z - hd);

        EmitQuadLight(buf,
            l.X + hw, y, l.Z - hd, 1f, 0f, 0f,
            l.X + hw, y, l.Z + hd,
            l.X + hw, y - d, l.Z + hd,
            l.X + hw, y - d, l.Z - hd);
    }

    private static void EmitLight(List<float> buf, float px, float py, float pz,
        float nx, float ny, float nz, float s, float t)
    {
        buf.Add(px); buf.Add(py); buf.Add(pz);
        buf.Add(nx); buf.Add(ny); buf.Add(nz);
        buf.Add(s); buf.Add(t);
    }

    private static void EmitQuadLight(List<float> buf,
        float x0, float y0, float z0, float nx, float ny, float nz,
        float x1, float y1, float z1,
        float x2, float y2, float z2,
        float x3, float y3, float z3)
    {
        EmitLight(buf, x0, y0, z0, nx, ny, nz, 0f, 0f);
        EmitLight(buf, x1, y1, z1, nx, ny, nz, 1f, 0f);
        EmitLight(buf, x2, y2, z2, nx, ny, nz, 1f, 1f);

        EmitLight(buf, x0, y0, z0, nx, ny, nz, 0f, 0f);
        EmitLight(buf, x2, y2, z2, nx, ny, nz, 1f, 1f);
        EmitLight(buf, x3, y3, z3, nx, ny, nz, 0f, 1f);
    }

    // ── Интервалы ─────────────────────────────────────────────────────

    private static void SubtractIntervals(
        float min, float max, List<(float min, float max)> blockers,
        List<(float min, float max)> result)
    {
        blockers.Sort((a, b) => a.min.CompareTo(b.min));

        float current = min;
        foreach (var (bMin, bMax) in blockers)
        {
            float cMin = MathF.Max(bMin, current);
            float cMax = MathF.Min(bMax, max);
            if (cMin >= cMax) continue;
            if (cMin > current + 0.01f) result.Add((current, cMin));
            current = MathF.Max(current, cMax);
        }

        if (current < max - 0.01f) result.Add((current, max));
    }

    // ── Helpers ───────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool NearlyEqual(float a, float b, float eps = 1e-5f)
        => MathF.Abs(a - b) < eps;

    internal static void BindOrDisable(GlTexture? tex)
    {
        if (tex == null)
        {
            GL.Disable(EnableCap.Texture2D);
            return;
        }

        GL.Enable(EnableCap.Texture2D);
        GL.BindTexture(TextureTarget.Texture2D, tex.Id);
    }

    // ── BufferData helper ────────────────────────────────────────────

    private static void BufferFloatData(BufferTarget target, float[] data, BufferUsageHint usage)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            GL.BufferData(target, data.Length * sizeof(float), handle.AddrOfPinnedObject(), usage);
        }
        finally
        {
            handle.Free();
        }
    }
}
