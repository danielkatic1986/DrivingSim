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
        var (spawnHeight, _) = ComputeTilePlane(spawnCoord);
        Vector3 spawnCenter = CoordToWorldCenter(spawnCoord);
        spawnCenter.y = spawnHeight;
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
        var (height, normal) = ComputeTilePlane(coord);

        Vector3 pos = CoordToWorldCenter(coord);
        pos.y = height;

        // Prvo yaw iz WFC rotacije (određuje smjer ceste/socketa), zatim projekcija tog smjera
        // na nagnutu ravninu - tako pločica i dalje "gleda" ispravno, samo nagnuta uz brdo.
        Vector3 yawForward = Quaternion.Euler(0f, variant.rotationSteps * 90f, 0f) * Vector3.forward;
        Vector3 tiltedForward = Vector3.ProjectOnPlane(yawForward, normal).normalized;
        Quaternion rot = Quaternion.LookRotation(tiltedForward, normal);

        GameObject go = Instantiate(variant.asset.prefab.gameObject, pos, rot, transform);
        spawned.Add(coord, go);
    }

    // Visina terena na danoj svjetskoj XZ poziciji - ista formula kao TerrainGenerator koristi za mesh.
    float SampleTerrainHeight(float worldX, float worldZ) => terrainSource != null
        ? TerrainGenerator.SampleHeight(worldX, worldZ, terrainSource.seed, terrainSource.noiseScale, terrainSource.heightMultiplier)
        : 0f;

    // Uzorkuje isti kutove kao TerrainGenerator.BilinearGridHeight (heightGridSize == tileSize),
    // pa se ravnina pločice matematički poklapa s terenom I sa susjednom pločicom na dijeljenom rubu -
    // ravnina kroz dvije dijeljene kutne točke je jednoznačna, bez obzira na nagib s druge strane.
    (float height, Vector3 normal) ComputeTilePlane(Vector2Int coord)
    {
        float h00 = SampleTerrainHeight(coord.x * tileSize, coord.y * tileSize);             // SW
        float h10 = SampleTerrainHeight((coord.x + 1) * tileSize, coord.y * tileSize);       // SE
        float h01 = SampleTerrainHeight(coord.x * tileSize, (coord.y + 1) * tileSize);       // NW
        float h11 = SampleTerrainHeight((coord.x + 1) * tileSize, (coord.y + 1) * tileSize); // NE

        float height = (h00 + h10 + h01 + h11) * 0.25f;

        float dHdX = ((h10 - h00) + (h11 - h01)) * 0.5f / tileSize;
        float dHdZ = ((h01 - h00) + (h11 - h10)) * 0.5f / tileSize;
        Vector3 normal = new Vector3(-dHdX, 1f, -dHdZ).normalized;

        return (height, normal);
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
