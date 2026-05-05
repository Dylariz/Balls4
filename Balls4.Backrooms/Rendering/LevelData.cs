namespace Balls4.Backrooms.Rendering;

internal enum BoxType
{
    Room,
    Corridor
}

internal enum WallSide
{
    North,
    South,
    East,
    West
}

internal struct Box
{
    public float MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
    public BoxType Type;
}

internal struct LightFixture
{
    public float X, Z, Y, W, D;
}

internal class CellData
{
    public Box Room;
    public bool FullyGenerated;
    public Box? CorridorN;
    public Box? CorridorE;
    public readonly List<LightFixture> Lights = [];
    public uint VboId;
    public int VaoId;
    public int VertexCount;

    // Секции VBO для разных материалов (offset = кол-во вершин, count = кол-во вершин)
    public int FloorStart, FloorCount;
    public int CeilStart, CeilCount;
    public int WallStart, WallCount;

    // VBO светильников (отдельный буфер — другая material state)
    public uint LightVboId;
    public int LightVaoId;
    public int LightVertexCount;
    public int LightPanelStart, LightPanelCount; // emissive панели (текстурированные)
    public int LightSideStart, LightSideCount; // боковины (нетекстурированные)

    public int OwnedBoxCount => 1 + (CorridorN.HasValue ? 1 : 0) + (CorridorE.HasValue ? 1 : 0);

    public Box GetOwnedBox(int i) => i switch
    {
        0 => Room,
        1 => CorridorN ?? Room, // не должно вызываться при null
        _ => CorridorE ?? Room
    };
}