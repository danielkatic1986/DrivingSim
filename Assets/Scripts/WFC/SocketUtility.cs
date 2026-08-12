using UnityEngine;

// Kardinalni smjerovi u istom poretku kao TileData (N, E, S, W), u smjeru kazaljke na satu gledano odozgo.
// Poredak mora odgovarati Unityjevoj konvenciji rotacije oko Y osi (pozitivan kut N -> E).
public enum Direction
{
    North = 0,
    East = 1,
    South = 2,
    West = 3
}

public static class SocketUtility
{
    // Socketi pločice kao da je rotirana za rotationSteps * 90° oko Y osi.
    public static Socket[] GetRotatedSockets(TileData tile, int rotationSteps)
    {
        Socket[] local = { tile.north, tile.east, tile.south, tile.west };
        Socket[] rotated = new Socket[4];
        for (int d = 0; d < 4; d++)
            rotated[d] = local[Mod(d - rotationSteps, 4)];
        return rotated;
    }

    public static Direction Opposite(Direction dir) => (Direction)(((int)dir + 2) % 4);

    public static Vector2Int ToGridOffset(Direction dir)
    {
        switch (dir)
        {
            case Direction.North: return new Vector2Int(0, 1);
            case Direction.East: return new Vector2Int(1, 0);
            case Direction.South: return new Vector2Int(0, -1);
            default: return new Vector2Int(-1, 0);
        }
    }

    public static bool AreCompatible(Socket a, Socket b) => a == b;

    static int Mod(int a, int m) => (a % m + m) % m;
}
