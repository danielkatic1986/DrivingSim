using UnityEngine;

// Generira ravni travnati mesh pločice (Y = groundLift, konstantno) - teren više nema
// proceduralnu visinu (čisti WFC, bez Perlin šuma), pa trava ne treba pratiti nikakav
// oblik ispod sebe. Uz travu, na dio pločica doda i pokoje drvo (BuildTrees) - rijetko i
// nasumično, ne na svakoj travnatoj pločici, da ne izgleda kao zasađena šuma u redovima.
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
    [Tooltip("Vjerojatnost da travnata pločica uopće dobije drvo/drveće (0-1). Ostatak ostaje prazna trava.")]
    [Range(0f, 1f)] public float treeChance = 0.35f;
    [Tooltip("Koliko drveća stane na jednu pločicu kad je 'pogodi' (nasumično između Min i Max, uključivo).")]
    public int minTreesPerTile = 1;
    public int maxTreesPerTile = 2;
    [Tooltip("Razmak od ruba pločice koji drveće izbjegava, da ne strši u susjednu pločicu.")]
    public float treeEdgeMargin = 2.5f;

    static readonly int[] QuadTris = { 0, 2, 1, 1, 2, 3 };

    static Mesh cylinderMesh, sphereMesh;
    static Material barkMat, leafRoundMat, leafPineMat;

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
        int hash = coord.x * 92821 ^ coord.y * 689287499 ^ seed * 15485867;
        var rng = new System.Random(hash);

        if (rng.NextDouble() > treeChance) return;

        EnsureAssets();

        int count = rng.Next(minTreesPerTile, maxTreesPerTile + 1);
        float span = half - treeEdgeMargin;
        if (span <= 0f) return;

        for (int i = 0; i < count; i++)
        {
            float x = (float)(rng.NextDouble() * 2.0 - 1.0) * span;
            float z = (float)(rng.NextDouble() * 2.0 - 1.0) * span;
            float rotY = (float)rng.NextDouble() * 360f;
            float scale = 0.85f + (float)rng.NextDouble() * 0.4f;
            bool pine = rng.NextDouble() < 0.5;

            BuildTree(new Vector3(x, groundLift, z), rotY, scale, pine, i);
        }
    }

    static void EnsureAssets()
    {
        if (cylinderMesh != null) return;

        cylinderMesh = GetPrimitiveMesh(PrimitiveType.Cylinder);
        sphereMesh = GetPrimitiveMesh(PrimitiveType.Sphere);

        barkMat = MakeMaterial(new Color(0.32f, 0.22f, 0.14f));
        leafRoundMat = MakeMaterial(new Color(0.28f, 0.48f, 0.18f));
        leafPineMat = MakeMaterial(new Color(0.14f, 0.32f, 0.2f));
    }

    void BuildTree(Vector3 localPos, float rotY, float scale, bool pine, int index)
    {
        var root = new GameObject(pine ? $"Tree_Pine_{index}" : $"Tree_Round_{index}");
        root.transform.SetParent(transform, false);
        root.transform.localPosition = localPos;
        root.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
        root.transform.localScale = Vector3.one * scale;

        float trunkHeight = pine ? 2f : 1.6f;
        float trunkRadius = pine ? 0.15f : 0.18f;
        MakePart(root.transform, "Trunk", cylinderMesh, barkMat,
            new Vector3(0f, trunkHeight * 0.5f, 0f),
            new Vector3(trunkRadius * 2f, trunkHeight * 0.5f, trunkRadius * 2f));

        if (pine)
        {
            float y1 = trunkHeight + 0.56f;
            MakePart(root.transform, "Foliage_Lower", sphereMesh, leafPineMat, new Vector3(0f, y1, 0f), new Vector3(2f, 1.6f, 2f));
            float y2 = y1 + 0.87f;
            MakePart(root.transform, "Foliage_Upper", sphereMesh, leafPineMat, new Vector3(0f, y2, 0f), new Vector3(1.3f, 1.3f, 1.3f));
        }
        else
        {
            float y = trunkHeight + 0.77f;
            MakePart(root.transform, "Foliage", sphereMesh, leafRoundMat, new Vector3(0f, y, 0f), new Vector3(2.6f, 1.8f, 2.6f));
        }
    }

    static void MakePart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    static Mesh GetPrimitiveMesh(PrimitiveType type)
    {
        var go = GameObject.CreatePrimitive(type);
        var mesh = go.GetComponent<MeshFilter>().sharedMesh;
        Destroy(go);
        return mesh;
    }

    static Material MakeMaterial(Color color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var mat = new Material(shader);
        mat.SetColor("_BaseColor", color);
        return mat;
    }
}
