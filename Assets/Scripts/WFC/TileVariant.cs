using System.Collections.Generic;

// Jedna moguća orijentacija jednog TileAsseta - (tile, rotacija) kombinacija sa socketima nakon rotacije.
public struct TileVariant
{
    public TileAsset asset;
    public int rotationSteps; // broj koraka od 90° u smjeru kazaljke na satu (0-3)
    public Socket[] sockets;  // N,E,S,W nakon rotacije (indeksirano preko Direction enuma)

    public Socket Get(Direction dir) => sockets[(int)dir];
    public float Weight => asset.prefab.weight;

    // Generira sve (tile, rotacija) varijante iz danog TileSeta.
    public static List<TileVariant> BuildAll(TileSet set)
    {
        var variants = new List<TileVariant>();
        foreach (var asset in set.tiles)
        {
            if (asset == null || asset.prefab == null) continue;
            int steps = asset.allowRotation ? 4 : 1;
            for (int r = 0; r < steps; r++)
            {
                variants.Add(new TileVariant
                {
                    asset = asset,
                    rotationSteps = r,
                    sockets = SocketUtility.GetRotatedSockets(asset.prefab, r)
                });
            }
        }
        return variants;
    }
}
