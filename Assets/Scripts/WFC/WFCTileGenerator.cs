using System.Collections.Generic;
using UnityEngine;

// Streamira WFC pločice oko viewera - isti obrazac kvadratnog prstena kao ChunkManager,
// samo na tile-grid rezoluciji (tileSize) umjesto chunk rezoluciji.
public class WFCTileGenerator : MonoBehaviour
{
    public TileSet tileSet;
    public Transform viewer;
    public float tileSize = 10f;
    public int viewDistance = 3;
    public int seed = 0;

    [Tooltip("Koliko ćelija se smije kolabirati po frameu - sprječava hitch kad se otvori velik novi frontier.")]
    public int collapsesPerFrame = 4;

    [Tooltip("Koordinata pločice koja se prisilno postavlja na cestu - tu igrač spawna.")]
    public Vector2Int spawnCoord = Vector2Int.zero;

    [Tooltip("TerrainChunk prefab (ili bilo koji TerrainGenerator) - čita se samo seed/noiseScale/heightMultiplier, da pločice znaju na kojoj visini terena stoje.")]
    public TerrainGenerator terrainSource;

    // Svjetska pozicija centra spawn pločice (y = visina terena tamo, vozač dodaje eyeHeight).
    public Vector3 SpawnPoint { get; private set; }

    WFCSolver solver;
    readonly Dictionary<Vector2Int, GameObject> spawned = new Dictionary<Vector2Int, GameObject>();
    readonly List<Vector2Int> frontier = new List<Vector2Int>();

    void Awake()
    {
        // U Awake (ne Start) da ChunkManager sigurno može zvati ResolveArea već u svom
        // prvom Update-u, i da ChunkMover ima gotov SpawnPoint u svom Start-u.
        var variants = TileVariant.BuildAll(tileSet);
        solver = new WFCSolver(variants, seed);

        var roadVariant = variants.Find(v => v.asset.prefab.category == TileCategory.Road && v.rotationSteps == 0);
        if (roadVariant.asset != null)
        {
            solver.ForceCollapse(spawnCoord, roadVariant);
            SpawnIfCollapsed(spawnCoord);
        }
        var (h00, h10, h01, h11) = SampleCorners(spawnCoord);
        Vector3 spawnCenter = CoordToWorldCenter(spawnCoord);
        spawnCenter.y = (h00 + h10 + h01 + h11) * 0.25f;
        SpawnPoint = spawnCenter;
    }

    void Update()
    {
        Vector2Int center = WorldToCoord(viewer.position);

        frontier.Clear();
        for (int z = -viewDistance; z <= viewDistance; z++)
            for (int x = -viewDistance; x <= viewDistance; x++)
                frontier.Add(center + new Vector2Int(x, z));

        for (int i = 0; i < collapsesPerFrame; i++)
        {
            if (!solver.CollapseLowestEntropy(frontier)) break;
        }

        foreach (var coord in frontier)
            SpawnIfCollapsed(coord);

        DespawnFar(center);
    }

    // Sinkrono kolabira i spawna sve ćelije u pravokutniku [min, max] - koristi ChunkManager
    // da bi ceste/trava oko novog terena bile odlučene PRIJE nego se generira heightmap ispod njih.
    public void ResolveArea(Vector2Int min, Vector2Int max)
    {
        var coords = new List<Vector2Int>();
        for (int z = min.y; z <= max.y; z++)
            for (int x = min.x; x <= max.x; x++)
                coords.Add(new Vector2Int(x, z));

        while (solver.CollapseLowestEntropy(coords)) { }

        foreach (var coord in coords)
            SpawnIfCollapsed(coord);
    }

    void SpawnIfCollapsed(Vector2Int coord)
    {
        var cell = solver.GetCell(coord);
        if (cell != null && cell.Collapsed && !spawned.ContainsKey(coord))
            Spawn(coord, cell.Result);
    }

    void Spawn(Vector2Int coord, TileVariant variant)
    {
        var (h00, h10, h01, h11) = SampleCorners(coord);

        Vector3 pos = CoordToWorldCenter(coord);
        pos.y = 0f; // visina se peče izravno u mesh vrhove (TileVisual), transform nosi samo XZ.

        // Objekt se više ne rotira - TileVisual gradi geometriju izravno u konačnim, već
        // rotiranim svjetskim smjerovima (iz variant.sockets), pa je rezultat identičan
        // bilo kojoj rotaciji bez rizika dvostruke rotacije/pogrešnog poravnanja.
        GameObject go = Instantiate(variant.asset.prefab.gameObject, pos, Quaternion.identity, transform);

        var visual = go.GetComponent<TileVisual>();
        if (visual != null)
        {
            bool north = variant.Get(Direction.North) == Socket.Cesta;
            bool east = variant.Get(Direction.East) == Socket.Cesta;
            bool south = variant.Get(Direction.South) == Socket.Cesta;
            bool west = variant.Get(Direction.West) == Socket.Cesta;
            visual.Build(h00, h10, h01, h11, tileSize, north, east, south, west);
        }

        spawned.Add(coord, go);
    }

    // Visina terena na danoj svjetskoj XZ poziciji - ista formula kao TerrainGenerator koristi za mesh.
    float SampleTerrainHeight(float worldX, float worldZ) => terrainSource != null
        ? TerrainGenerator.SampleHeight(worldX, worldZ, terrainSource.seed, terrainSource.noiseScale, terrainSource.heightMultiplier)
        : 0f;

    // Uzorkuje ista 4 ugla pločice koje TerrainGenerator.BilinearGridHeight koristi za tu istu
    // ćeliju (heightGridSize == tileSize) - TileVisual ih bilinearno interpolira po svakom vrhu
    // mesha, pa je svaki dijeljeni rub matematički identičan i terenu i susjednoj pločici.
    (float h00, float h10, float h01, float h11) SampleCorners(Vector2Int coord)
    {
        float h00 = SampleTerrainHeight(coord.x * tileSize, coord.y * tileSize);             // SW
        float h10 = SampleTerrainHeight((coord.x + 1) * tileSize, coord.y * tileSize);       // SE
        float h01 = SampleTerrainHeight(coord.x * tileSize, (coord.y + 1) * tileSize);       // NW
        float h11 = SampleTerrainHeight((coord.x + 1) * tileSize, (coord.y + 1) * tileSize); // NE
        return (h00, h10, h01, h11);
    }

    void DespawnFar(Vector2Int center)
    {
        List<Vector2Int> toRemove = null;
        foreach (var pair in spawned)
        {
            int distX = Mathf.Abs(pair.Key.x - center.x);
            int distZ = Mathf.Abs(pair.Key.y - center.y);
            if (distX <= viewDistance && distZ <= viewDistance) continue;
            (toRemove ??= new List<Vector2Int>()).Add(pair.Key);
        }
        if (toRemove == null) return;

        foreach (var coord in toRemove)
        {
            Destroy(spawned[coord]);
            spawned.Remove(coord);
        }
    }

    Vector2Int WorldToCoord(Vector3 pos) =>
        new Vector2Int(Mathf.FloorToInt(pos.x / tileSize), Mathf.FloorToInt(pos.z / tileSize));

    // Pločica coord pokriva svjetski raspon [coord*tileSize, (coord+1)*tileSize) - ovo vraća njen centar,
    // gdje prefab (centriran na svoj lokalni origin) mora biti postavljen da se poklopi s tim rasponom.
    Vector3 CoordToWorldCenter(Vector2Int coord) =>
        new Vector3((coord.x + 0.5f) * tileSize, 0f, (coord.y + 0.5f) * tileSize);
}
