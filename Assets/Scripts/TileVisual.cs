using UnityEngine;

// Generira ravni travnati mesh pločice (Y = groundLift, konstantno) - teren više nema
// proceduralnu visinu (čisti WFC, bez Perlin šuma), pa trava ne treba pratiti nikakav
// oblik ispod sebe. Uz travu, na dio pločica nasumično postavi i pokoji prefab iz treePrefabs
// (BuildTrees) - rijetko, ne na svakoj travnatoj pločici, da ne izgleda kao zasađena šuma.
//
// Drveće su OBIČNI PREFABOVI (Assets/Prefabs/Trees/) - ova skripta ih samo instancira i
// nasumično raspoređuje, ne gradi ih. Novu vrstu drveća dodaješ tako da njen prefab dodaš
// u polje "Tree Prefabs" ovdje na Tile_Grass.prefab-u - bez ikakve izmjene koda.
//
// Cesta/raskrižje/zavoj/itd. su kruti autorski prefabovi (vidi WFCTileGenerator.BuildTile) -
// ovo se koristi ISKLJUČIVO za travu, koja nema cestovnih rubova.
[RequireComponent(typeof(TileData))]
public class TileVisual : MonoBehaviour
{
    public Material groundMaterial;

    [Tooltip("Trava stoji na Y=0 (isto kao i sve ostale pločice - cesta je mrvicu iznad toga). Sam teren ispod je namjerno malo NIŽE od 0 (vidi TerrainGenerator.y), pa ne treba dizati travu da izbjegne z-fighting.")]
    public float groundLift = 0f;

    [Header("Drveće")]
    [Tooltip("Prefabovi drveća koji se mogu pojaviti na travi - nasumično se bira jedan od njih. Dodaj novi prefab ovdje da dodaš novu vrstu, bez diranja koda.")]
    public GameObject[] treePrefabs;
    [Tooltip("Vjerojatnost da travnata pločica uopće dobije drvo/drveće (0-1). Ostatak ostaje prazna trava.")]
    [Range(0f, 1f)] public float treeChance = 0.35f;
    [Tooltip("Koliko drveća stane na jednu pločicu kad je 'pogodi' (nasumično između Min i Max, uključivo).")]
    public int minTreesPerTile = 1;
    public int maxTreesPerTile = 2;
    [Tooltip("Razmak od ruba pločice koji drveće izbjegava, da ne strši u susjednu pločicu.")]
    public float treeEdgeMargin = 2.5f;

    static readonly int[] QuadTris = { 0, 2, 1, 1, 2, 3 };

    public void Build(float tileSize, Vector2Int coord, int seed)
    {
        float half = tileSize * 0.5f;

        var verts = new[]
        {
            new Vector3(-half, groundLift, -half),
            new Vector3(half, groundLift, -half),
            new Vector3(-half, groundLift, half),
            new Vector3(half, groundLift, half),
        };

        var go = new GameObject("Ground");
        go.transform.SetParent(transform, false);

        var mesh = new Mesh { name = "Ground" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(QuadTris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = groundMaterial;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;

        BuildTrees(half, coord, seed);
    }

    // Deterministički nasumičan izbor po koordinati pločice (+ seed) - ista pločica uvijek
    // dobije isto drveće, bez obzira koliko se puta streamalo unutra/van dok igrač luta okolo.
    // Namjerno System.Random (ne UnityEngine.Random) - potonji je globalno stanje koje dijeli
    // WFCSolver za vlastiti nasumičan odabir pločica; reseedanje njega ovdje bi mu pokvarilo niz.
    void BuildTrees(float half, Vector2Int coord, int seed)
    {
        if (treePrefabs == null || treePrefabs.Length == 0) return;

        int hash = coord.x * 92821 ^ coord.y * 689287499 ^ seed * 15485867;
        var rng = new System.Random(hash);

        if (rng.NextDouble() > treeChance) return;

        int count = rng.Next(minTreesPerTile, maxTreesPerTile + 1);
        float span = half - treeEdgeMargin;
        if (span <= 0f) return;

        for (int i = 0; i < count; i++)
        {
            float x = (float)(rng.NextDouble() * 2.0 - 1.0) * span;
            float z = (float)(rng.NextDouble() * 2.0 - 1.0) * span;
            float rotY = (float)rng.NextDouble() * 360f;
            float scale = 0.85f + (float)rng.NextDouble() * 0.4f;
            var prefab = treePrefabs[rng.Next(treePrefabs.Length)];
            if (prefab == null) continue;

            var tree = Instantiate(prefab, transform);
            tree.transform.localPosition = new Vector3(x, groundLift, z);
            tree.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
            tree.transform.localScale = Vector3.one * scale;
        }
    }
}
