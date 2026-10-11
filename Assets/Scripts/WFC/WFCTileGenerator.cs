using System.Collections.Generic;
using UnityEngine;

// Streamira WFC pločice oko viewera - isti obrazac kvadratnog prstena kao ChunkManager,
// samo na tile-grid rezoluciji (tileSize) umjesto chunk rezoluciji.
public class WFCTileGenerator : MonoBehaviour
{
    public TileSet tileSet;
    public Transform viewer;
    public float tileSize = 20f;
    public int viewDistance = 3;
    public int seed = 0;

    [Tooltip("Koliko ćelija se smije kolabirati po frameu - sprječava hitch kad se otvori velik novi frontier.")]
    public int collapsesPerFrame = 4;

    [Tooltip("Koordinata pločice koja se prisilno postavlja na cestu - tu igrač spawna.")]
    public Vector2Int spawnCoord = Vector2Int.zero;

    // Svjetska pozicija centra spawn pločice (y = 0, vozač dodaje eyeHeight).
    public Vector3 SpawnPoint { get; private set; }

    // HighwayGenerator (proceduralna autocesta) može namjestiti pravi spawn
    // (desna traka, ne centar ceste) nakon što se putanja izgradi.
    public void SetSpawnPoint(Vector3 p) => SpawnPoint = p;

    WFCSolver solver;
    readonly Dictionary<Vector2Int, GameObject> spawned = new Dictionary<Vector2Int, GameObject>();
    readonly List<Vector2Int> frontier = new List<Vector2Int>();

    void Awake()
    {
        // U Awake (ne Start) da ChunkManager sigurno može zvati ResolveArea već u svom
        // prvom Update-u, i da ChunkMover ima gotov SpawnPoint u svom Start-u.
        var variants = TileVariant.BuildAll(tileSet);
        var grassVariant = variants.Find(v => v.asset.prefab.category == TileCategory.Nature && v.rotationSteps == 0);
        solver = new WFCSolver(variants, seed, grassVariant);

        var roadVariant = variants.Find(v => v.asset.prefab.category == TileCategory.Road && v.rotationSteps == 0);
        if (roadVariant.asset != null)
        {
            solver.ForceCollapse(spawnCoord, roadVariant);
            SpawnIfCollapsed(spawnCoord);
        }
        SpawnPoint = CoordToWorldCenter(spawnCoord);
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
            BuildTile(coord, cell.Result);
    }

    void BuildTile(Vector2Int coord, TileVariant variant)
    {
        Vector3 pos = CoordToWorldCenter(coord);
        var prefab = variant.asset.prefab;

        var visual = prefab.GetComponent<TileVisual>();
        if (visual != null)
        {
            // Trava - ravni proceduralni mesh (vidi TileVisual).
            GameObject goVisual = Instantiate(prefab.gameObject, new Vector3(pos.x, 0f, pos.z), Quaternion.identity, transform);
            goVisual.GetComponent<TileVisual>().Build(tileSize, coord, seed);
            spawned.Add(coord, goVisual);
            return;
        }

        // Kruti autorski prefab (cesta/raskrižje/T/slijepa ulica/zavoj) - fiksni mesh na ravnom Y=0,
        // pa se MORA stvarno rotirati oko Y da odgovara solverovoj rotiranoj varijanti sockets-a.
        Quaternion rot = Quaternion.Euler(0f, variant.rotationSteps * 90f, 0f);
        GameObject go = Instantiate(prefab.gameObject, new Vector3(pos.x, 0f, pos.z), rot, transform);
        spawned.Add(coord, go);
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
