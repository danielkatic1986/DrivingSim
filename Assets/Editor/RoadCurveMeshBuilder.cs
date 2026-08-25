using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Ručno pokretani alat (Tools > WFC > Rebuild Curve Road Mesh) koji zamjenjuje isprekidanu
// (segmentiranu box) geometriju zavoja pravim glatkim lukom - ista matematika koju je stari
// TileVisual.BuildArc koristio za proceduralno generirane zavoje, samo sad jednom zapečena
// u pravi Mesh asset unutar Tile_Road_Curve.prefab-a.
public static class RoadCurveMeshBuilder
{
    const string MeshFolder = "Assets/Prefabs/Tiles/Meshes";
    const string PrefabPath = "Assets/Prefabs/Tiles/Tile_Road_Curve.prefab";
    const string RoadMatPath = "Assets/Materials/Tile_RoadMat.mat";
    const string LineMatPath = "Assets/Materials/Tile_RoadLineMat.mat";

    const float half = 10f; // pola nove veličine pločice (20m), usklađeno s tileSize u WFCTileGenerator/ChunkManager
    const float roadWidth = 6f; // realan gradski dvosmjerni profil (~3m po traci), usklađeno sa svim ostalim cestama
    const float lineWidth = 0.3f;
    const float sidewalkWidth = SidewalkBuilder.SidewalkWidth;
    const int segments = 16;

    [MenuItem("Tools/WFC/Rebuild Curve Road Mesh")]
    public static void Rebuild()
    {
        if (!AssetDatabase.IsValidFolder(MeshFolder))
            AssetDatabase.CreateFolder("Assets/Prefabs/Tiles", "Meshes");

        // Visine usklađene sa svim ostalim pločicama (Straight/Ramp/Cross/T/DeadEnd): Ground=0
        // (isto kao Tile_Grass/TileVisual - sve počinje na Y=0, teren ispod je namjerno malo
        // niže da izbjegne z-fighting), Road=0.02, Line=0.05 - identično posvuda.
        Mesh roadMesh = LoadOrCreateMesh(MeshFolder + "/Curve_Road.asset");
        FillArcMesh(roadMesh, roadWidth, 0.02f);
        Mesh lineMesh = LoadOrCreateMesh(MeshFolder + "/Curve_Line.asset");
        FillArcMesh(lineMesh, lineWidth, 0.05f);

        var roadMat = AssetDatabase.LoadAssetAtPath<Material>(RoadMatPath);
        var lineMat = AssetDatabase.LoadAssetAtPath<Material>(LineMatPath);
        var sidewalkMat = SidewalkBuilder.GetOrCreateMaterial();
        var cube = SidewalkBuilder.GetCubeMesh();
        if (roadMat == null || lineMat == null)
        {
            Debug.LogError("RoadCurveMeshBuilder: nije pronađen Tile_RoadMat ili Tile_RoadLineMat - provjeri putanje.");
            return;
        }

        var root = PrefabUtility.LoadPrefabContents(PrefabPath);

        // Hvata i staru segmentiranu geometriju (Road_0.., Line_0..) i rezultat prijašnjeg pokretanja
        // ovog alata (obično imenovan samo "Road"/"Line") - da se pri ponovnom pokretanju ne nagomilaju duplikati.
        var toRemove = new List<GameObject>();
        foreach (Transform child in root.transform)
            if (child.name == "Road" || child.name == "Line" || child.name.StartsWith("Road_") || child.name.StartsWith("Line_") || child.name == "Sidewalks")
                toRemove.Add(child.gameObject);
        foreach (var go in toRemove) Object.DestroyImmediate(go);

        MakePiece(root.transform, "Road_NE", roadMesh, roadMat);
        MakePiece(root.transform, "Line_NE", lineMesh, lineMat);

        // Pločnik uz obje strane luka - isti izdignuti rubnjak kao na ravnim pločicama, samo
        // aproksimiran nizom malih kvadara duž luka (PlaceCurbArc), jer luk nije ravan.
        var sidewalks = new GameObject("Sidewalks");
        sidewalks.transform.SetParent(root.transform, false);
        var arcCenter = new Vector3(half, 0f, half);
        SidewalkBuilder.PlaceCurbArc(sidewalks.transform, "Sidewalk_Inner", cube, sidewalkMat, arcCenter,
            half - roadWidth * 0.5f - sidewalkWidth, half - roadWidth * 0.5f, 180f, 270f, 10);
        SidewalkBuilder.PlaceCurbArc(sidewalks.transform, "Sidewalk_Outer", cube, sidewalkMat, arcCenter,
            half + roadWidth * 0.5f, half + roadWidth * 0.5f + sidewalkWidth, 180f, 270f, 10);

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        PrefabUtility.UnloadPrefabContents(root);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("RoadCurveMeshBuilder: zavoj presvučen glatkim lukom, pločnik dodan (Curve_Road.asset / Curve_Line.asset).");
    }

    static void MakePiece(Transform parent, string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // Ista geometrija kao stari TileVisual.BuildArc: četvrtina kružnice oko NE kuta pločice
    // (sjever+istok susjedstvo), od sredine sjevernog do sredine istočnog ruba.
    //
    // Piše IZRAVNO u postojeći (perzistentni) mesh asset umjesto da gradi novi privremeni Mesh i
    // kopira ga preko - EditorUtility.CopySerialized je nepouzdan za Mesh objekte (Mesh ima interno
    // native stanje koje se ne prenosi čisto), pa je drugo pokretanje alata znalo ostaviti napola
    // stare/napola nove vrhove u istom meshu (otud "razmazan"/nazubljen izgled ceste u igri).
    // Clear() prvo potpuno prazni postojeći mesh, pa se sve piše ispočetka, svaki put.
    static void FillArcMesh(Mesh mesh, float width, float y) =>
        FillArcBand(mesh, half - width * 0.5f, half + width * 0.5f, y);

    // Generička verzija FillArcMesh-a - traka između proizvoljnog innerR/outerR (ne nužno
    // centrirana na half) po istom luku (180°-270° oko NE kuta pločice). Koristi je i cesta/linija
    // (centrirano na half) i pločnik uz nju (pomaknuto prema unutra/van).
    static void FillArcBand(Mesh mesh, float innerR, float outerR, float y)
    {
        mesh.Clear();

        var verts = new List<Vector3>();
        var tris = new List<int>();
        var center = new Vector3(half, 0f, half);
        const float a0 = 180f, a1 = 270f;

        for (int i = 0; i < segments; i++)
        {
            float ang0 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (float)i / segments);
            float ang1 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (float)(i + 1) / segments);
            var dir0 = new Vector3(Mathf.Cos(ang0), 0f, Mathf.Sin(ang0));
            var dir1 = new Vector3(Mathf.Cos(ang1), 0f, Mathf.Sin(ang1));

            Vector3 pIn0 = center + dir0 * innerR, pOut0 = center + dir0 * outerR;
            Vector3 pIn1 = center + dir1 * innerR, pOut1 = center + dir1 * outerR;

            int b = verts.Count;
            verts.Add(new Vector3(pIn0.x, y, pIn0.z));
            verts.Add(new Vector3(pOut0.x, y, pOut0.z));
            verts.Add(new Vector3(pIn1.x, y, pIn1.z));
            verts.Add(new Vector3(pOut1.x, y, pOut1.z));

            tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
            tris.Add(b + 1); tris.Add(b + 2); tris.Add(b + 3);
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
    }

    static Mesh LoadOrCreateMesh(string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null) return existing;

        var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(path) };
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    // Straight/Cross/T/DeadEnd/Ramp-ove "Line_*" pločice su i dalje skalirane Unity Cube - i uz
    // vrlo tanak scale.y, kocka ima 6 stranica (uključujući bočne "krajeve"), koje bacaju vidljivu
    // sjenu/rub tamo gdje se dvije susjedne pločice dodiruju. Zavoj to nema jer je njegova linija
    // već prava ravna 2D ploha (BuildArcMesh). Ovo isto radi za sve ostale: jedan dijeljeni ravni
    // "quad" mesh (bez debljine, bez bočnih stranica) umjesto Cube-a, transform (pozicija/scale.x/z)
    // ostaje isti - samo se mijenja koji mesh MeshFilter pokazuje.
    const string FlatLineMeshPath = "Assets/Prefabs/Tiles/Meshes/FlatLineQuad.asset";
    static readonly string[] FlatLinePrefabPaths =
    {
        "Assets/Prefabs/Tiles/Tile_Road_Straight.prefab",
        "Assets/Prefabs/Tiles/Tile_Road_Straight_Ramp.prefab",
        "Assets/Prefabs/Tiles/Tile_Road_Cross.prefab",
        "Assets/Prefabs/Tiles/Tile_Road_T.prefab",
        "Assets/Prefabs/Tiles/Tile_Road_DeadEnd 1.prefab",
    };

    [MenuItem("Tools/WFC/Flatten Straight Line Markings")]
    public static void FlattenStraightLineMarkings()
    {
        if (!AssetDatabase.IsValidFolder(MeshFolder))
            AssetDatabase.CreateFolder("Assets/Prefabs/Tiles", "Meshes");

        Mesh flatQuad = LoadOrCreateMesh(FlatLineMeshPath);
        FillFlatQuad(flatQuad);

        int touched = 0;
        foreach (var path in FlatLinePrefabPaths)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            bool changed = false;
            foreach (Transform child in root.transform)
            {
                if (!child.name.StartsWith("Line_")) continue;
                var mf = child.GetComponent<MeshFilter>();
                if (mf == null) continue;
                mf.sharedMesh = flatQuad;
                changed = true;
                touched++;
            }
            if (changed) PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"FlattenStraightLineMarkings: presvučeno {touched} Line komada ravnom pločom (FlatLineQuad.asset).");
    }

    // Jedinični ravni quad u lokalnoj XZ ravnini (Y=0, bez debljine) - iste veličine kao Unity Cube-ova
    // gornja ploha, pa postojeći Transform (scale.x = širina, scale.z = duljina) i dalje radi identično.
    static void FillFlatQuad(Mesh mesh)
    {
        mesh.Clear();
        var verts = new[]
        {
            new Vector3(-0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, -0.5f),
            new Vector3(-0.5f, 0f, 0.5f),
            new Vector3(0.5f, 0f, 0.5f),
        };
        var tris = new[] { 0, 2, 1, 1, 2, 3 };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
    }
}
