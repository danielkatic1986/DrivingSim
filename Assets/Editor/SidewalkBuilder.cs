using UnityEditor;
using UnityEngine;

// Ručno pokretani alat (Tools > WFC > Add Sidewalks) koji dodaje pločnik uz ceste na ravnim
// pločicama (Straight/Cross/T/DeadEnd/Crosswalk). Zavoj i kružni tok imaju svoj pločnik ugrađen
// izravno u RoadCurveMeshBuilder/RoundaboutMeshBuilder (jer taj oblik ovisi o luku, ne o pravcu) -
// oba koriste PlaceCurbArc odavde. Ramp (kosina) nema pločnik - rijetka je pločica i nagib bi
// zahtijevao posebnu geometriju.
//
// Pločnik je pravi izdignuti rubnjak (kvadar, ne ravna oplata) - CurbHeight iznad ceste/trave,
// pa se stvarno vidi kao rub, ne samo kao druga boja na istoj ravnini.
public static class SidewalkBuilder
{
    public const string SidewalkMatPath = "Assets/Materials/Tile_SidewalkMat.mat";

    public const float RoadHalf = 3f; // pola širine ceste (roadWidth 6 / 2), isto u svim WFC alatima
    public const float SidewalkWidth = 1.5f;
    public const float CurbHeight = 0.15f; // realna visina rubnjaka (~15 cm)
    const float tileHalf = 10f; // pola veličine pločice (WFCTileGenerator.tileSize/2)

    struct TileSpec
    {
        public string path;
        public bool n, e, s, w;
    }

    static readonly TileSpec[] Specs =
    {
        new TileSpec { path = "Assets/Prefabs/Tiles/Tile_Road_Straight.prefab", n = true, s = true },
        new TileSpec { path = "Assets/Prefabs/Tiles/Tile_Road_Straight_Crosswalk.prefab", n = true, s = true },
        new TileSpec { path = "Assets/Prefabs/Tiles/Tile_Road_Cross.prefab", n = true, e = true, s = true, w = true },
        new TileSpec { path = "Assets/Prefabs/Tiles/Tile_Road_T.prefab", n = true, e = true, s = true },
        new TileSpec { path = "Assets/Prefabs/Tiles/Tile_Road_DeadEnd 1.prefab", n = true },
    };

    [MenuItem("Tools/WFC/Add Sidewalks")]
    public static void Build()
    {
        var mat = GetOrCreateMaterial();
        var cube = GetCubeMesh();

        foreach (var spec in Specs)
        {
            var root = PrefabUtility.LoadPrefabContents(spec.path);

            var old = root.transform.Find("Sidewalks");
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var group = new GameObject("Sidewalks");
            group.transform.SetParent(root.transform, false);
            AddArmSidewalks(group.transform, cube, mat, spec.n, spec.e, spec.s, spec.w);

            PrefabUtility.SaveAsPrefabAsset(root, spec.path);
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("SidewalkBuilder: pločnici dodani na ravne pločice.");
    }

    // Za svaku otvorenu stranu (N/E/S/W) doda DVA pločnika - lijevi i desni bok te ceste - svaki
    // od ruba središnje "raskrižne" kutije (RoadHalf) do ruba pločice (tileHalf). Ako susjedna
    // okomita strana NIJE otvorena (npr. Straight nema I/Z), taj bok slobodno produžuje SVE do
    // sredine pločice (0) umjesto da stane na RoadHalf - inače bi na Straight/Crosswalk pločicama
    // (koje nemaju okomiti krak koji bi tu trebao prostor) ostala prazna rupa točno na sredini,
    // baš tamo gdje je kod Crosswalk-a pješački prijelaz.
    static void AddArmSidewalks(Transform parent, Mesh mesh, Material mat, bool north, bool east, bool south, bool west)
    {
        float flank = RoadHalf + SidewalkWidth * 0.5f;
        float y = CurbHeight * 0.5f;

        if (north)
        {
            MakeZStrip(parent, "Sidewalk_N_E", mesh, mat, flank, east ? RoadHalf : 0f, tileHalf, y);
            MakeZStrip(parent, "Sidewalk_N_W", mesh, mat, -flank, west ? RoadHalf : 0f, tileHalf, y);
        }
        if (south)
        {
            MakeZStrip(parent, "Sidewalk_S_E", mesh, mat, flank, -tileHalf, east ? -RoadHalf : 0f, y);
            MakeZStrip(parent, "Sidewalk_S_W", mesh, mat, -flank, -tileHalf, west ? -RoadHalf : 0f, y);
        }
        if (east)
        {
            MakeXStrip(parent, "Sidewalk_E_N", mesh, mat, flank, north ? RoadHalf : 0f, tileHalf, y);
            MakeXStrip(parent, "Sidewalk_E_S", mesh, mat, -flank, south ? RoadHalf : 0f, tileHalf, y);
        }
        if (west)
        {
            MakeXStrip(parent, "Sidewalk_W_N", mesh, mat, flank, -tileHalf, north ? -RoadHalf : 0f, y);
            MakeXStrip(parent, "Sidewalk_W_S", mesh, mat, -flank, -tileHalf, south ? -RoadHalf : 0f, y);
        }
    }

    // Traka uz N/S krak - fiksni X (bok), proteže se po Z od z0 do z1.
    static void MakeZStrip(Transform parent, string name, Mesh mesh, Material mat, float x, float z0, float z1, float y)
    {
        MakePiece(parent, name, mesh, mat, new Vector3(x, y, (z0 + z1) * 0.5f), new Vector3(SidewalkWidth, CurbHeight, Mathf.Abs(z1 - z0)));
    }

    // Traka uz I/Z krak - fiksni Z (bok), proteže se po X od x0 do x1.
    static void MakeXStrip(Transform parent, string name, Mesh mesh, Material mat, float z, float x0, float x1, float y)
    {
        MakePiece(parent, name, mesh, mat, new Vector3((x0 + x1) * 0.5f, y, z), new Vector3(Mathf.Abs(x1 - x0), CurbHeight, SidewalkWidth));
    }

    static void MakePiece(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // Aproksimira zaobljeni pločnik (kod zavoja/kružnog toka) nizom malih kvadara duž luka -
    // isti trik kao TrafficLightBuilder.GetPrimitiveMesh (GameObject.CreatePrimitive), bez rizika
    // ručnog računanja normala/winding-a za pravu zaobljenu 3D geometriju. Susjedni kvadri se
    // namjerno malo preklope (faktor 1.2 na duljini) da na spojevima ne ostane vidljiva praznina.
    public static void PlaceCurbArc(Transform parent, string namePrefix, Mesh cubeMesh, Material mat,
        Vector3 centerOffset, float innerR, float outerR, float angleStart, float angleEnd, int segs)
    {
        float midR = (innerR + outerR) * 0.5f;
        float radialWidth = outerR - innerR;
        float angStep = (angleEnd - angleStart) / segs;
        float arcLen = Mathf.Abs(2f * Mathf.PI * midR * (angStep / 360f)) * 1.2f;

        for (int i = 0; i < segs; i++)
        {
            float ang = Mathf.Deg2Rad * (angleStart + angStep * (i + 0.5f));
            var dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
            var tangent = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang));

            var go = new GameObject($"{namePrefix}_{i}");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = centerOffset + dir * midR + Vector3.up * (CurbHeight * 0.5f);
            go.transform.localRotation = Quaternion.LookRotation(tangent, Vector3.up);
            go.transform.localScale = new Vector3(radialWidth, CurbHeight, arcLen);
            go.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }

    public static Mesh GetCubeMesh()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var mesh = go.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(go);
        return mesh;
    }

    public static Material GetOrCreateMaterial()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(SidewalkMatPath);
        if (existing != null) return existing;

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var mat = new Material(shader);
        mat.SetColor("_BaseColor", new Color(0.62f, 0.6f, 0.56f));
        AssetDatabase.CreateAsset(mat, SidewalkMatPath);
        return mat;
    }
}
