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

    const float half = 5f;
    const float roadWidth = 4f;
    const float lineWidth = 0.3f;
    const int segments = 16;

    [MenuItem("Tools/WFC/Rebuild Curve Road Mesh")]
    public static void Rebuild()
    {
        if (!AssetDatabase.IsValidFolder(MeshFolder))
            AssetDatabase.CreateFolder("Assets/Prefabs/Tiles", "Meshes");

        // Visine usklađene s Road/Line komadima na Straight/Ramp/Cross/T/DeadEnd - svi dijele isti
        // 0.05 bazni "groundLift" koji Tile_Grass (TileVisual) već koristi da izbjegne z-fighting s
        // kontinuiranim terenom ispod, plus tanak sloj iznad tla bez "rubnjaka" efekta.
        Mesh roadMesh = LoadOrCreateMesh(MeshFolder + "/Curve_Road.asset");
        FillArcMesh(roadMesh, roadWidth, 0.17f);
        Mesh lineMesh = LoadOrCreateMesh(MeshFolder + "/Curve_Line.asset");
        FillArcMesh(lineMesh, lineWidth, 0.19f);

        var roadMat = AssetDatabase.LoadAssetAtPath<Material>(RoadMatPath);
        var lineMat = AssetDatabase.LoadAssetAtPath<Material>(LineMatPath);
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
            if (child.name == "Road" || child.name == "Line" || child.name.StartsWith("Road_") || child.name.StartsWith("Line_"))
                toRemove.Add(child.gameObject);
        foreach (var go in toRemove) Object.DestroyImmediate(go);

        MakePiece(root.transform, "Road", roadMesh, roadMat);
        MakePiece(root.transform, "Line", lineMesh, lineMat);

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        PrefabUtility.UnloadPrefabContents(root);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("RoadCurveMeshBuilder: zavoj presvučen glatkim lukom (Curve_Road.asset / Curve_Line.asset).");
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
    static void FillArcMesh(Mesh mesh, float width, float y)
    {
        mesh.Clear();

        var verts = new List<Vector3>();
        var tris = new List<int>();
        float inner = half - width * 0.5f;
        float outer = half + width * 0.5f;
        var center = new Vector3(half, 0f, half);
        const float a0 = 180f, a1 = 270f;

        for (int i = 0; i < segments; i++)
        {
            float ang0 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (float)i / segments);
            float ang1 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (float)(i + 1) / segments);
            var dir0 = new Vector3(Mathf.Cos(ang0), 0f, Mathf.Sin(ang0));
            var dir1 = new Vector3(Mathf.Cos(ang1), 0f, Mathf.Sin(ang1));

            Vector3 pIn0 = center + dir0 * inner, pOut0 = center + dir0 * outer;
            Vector3 pIn1 = center + dir1 * inner, pOut1 = center + dir1 * outer;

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
