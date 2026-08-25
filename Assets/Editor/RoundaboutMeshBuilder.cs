using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Ručno pokretani alat (Tools > WFC > Build Roundabout Tile) koji gradi kružni tok - prsten
// (annulus) ceste oko trave u sredini pločice, s 4 kratka priključka prema rubovima pločice
// (sjever/istok/jug/zapad), i registrira ga u TileSet kao novu WFC pločicu (Cesta na sve
// 4 strane, spaja se s bilo kojom drugom cestom).
public static class RoundaboutMeshBuilder
{
    const string MeshFolder = "Assets/Prefabs/Tiles/Meshes";
    const string PrefabPath = "Assets/Prefabs/Tiles/Tile_Road_Roundabout.prefab";
    const string TileAssetPath = "Assets/Prefabs/Tiles/TileAsset_Roundabout.asset";
    const string TileSetPath = "Assets/Prefabs/Tiles/TileSet.asset";
    const string RoadMatPath = "Assets/Materials/Tile_RoadMat.mat";
    const string GroundMatPath = "Assets/Materials/Tile_GrassMat.mat";
    const string FlatQuadPath = "Assets/Prefabs/Tiles/Meshes/FlatLineQuad.asset";
    const string LineMatPath = "Assets/Materials/Tile_RoadLineMat.mat";

    const float half = 10f;
    const float roadWidth = 6f; // realan gradski dvosmjerni profil, usklađeno sa svim ostalim cestama

    // Pravi dvotračni kružni tok (pločica sad 20m, ne 10m) - s realnim autom (Car.prefab:
    // 1.8m široko, 4.5m dugo, međuosovinski razmak 2.6m) svaka traka mora izdržati i vozilov
    // "razvlak" prema van u zavoju (prednji prepust ide dalje od stvarnog radijusa staze), ne
    // samo statičku širinu auta - na staroj (10m) pločici za dvije takve trake jednostavno
    // nije bilo mjesta. Otočić u sredini radijusa 3, svaka traka ~3.5m (ringOuter-ringInner=7).
    const float ringInner = 3f;
    const float ringOuter = half;
    const float ringMid = (ringInner + ringOuter) * 0.5f; // granica unutarnje/vanjske trake, i radijus spoja prilaza
    const float laneLineWidth = 0.15f;
    const int segments = 48;
    const float roadY = 0.02f;
    const float groundY = 0f;

    [MenuItem("Tools/WFC/Build Roundabout Tile")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(MeshFolder))
            AssetDatabase.CreateFolder("Assets/Prefabs/Tiles", "Meshes");

        var roadMat = AssetDatabase.LoadAssetAtPath<Material>(RoadMatPath);
        var groundMat = AssetDatabase.LoadAssetAtPath<Material>(GroundMatPath);
        var lineMat = AssetDatabase.LoadAssetAtPath<Material>(LineMatPath);
        var flatQuad = AssetDatabase.LoadAssetAtPath<Mesh>(FlatQuadPath);
        if (roadMat == null || groundMat == null || lineMat == null || flatQuad == null)
        {
            Debug.LogError("RoundaboutMeshBuilder: nedostaje Tile_RoadMat, Tile_GrassMat, Tile_RoadLineMat ili FlatLineQuad.asset - provjeri putanje.");
            return;
        }

        Mesh ringMesh = LoadOrCreateMesh(MeshFolder + "/Roundabout_Ring.asset");
        FillRingMesh(ringMesh, ringInner, ringOuter, roadY, segments);

        // Tanka kružnica na sredini prstena - stvarno dijeli unutarnju i vanjsku traku (obje
        // dovoljno široke za auto, vidi komentar kod ringInner/ringOuter gore).
        Mesh laneLineMesh = LoadOrCreateMesh(MeshFolder + "/Roundabout_LaneLine.asset");
        FillRingMesh(laneLineMesh, ringMid - laneLineWidth * 0.5f, ringMid + laneLineWidth * 0.5f, roadY + 0.03f, segments);

        // Pločnik oko središnjeg otočića (vanjski pločnik ne stane - prsten već seže do ruba
        // pločice, vidi komentar kod ringOuter). Vanjski prilazi dobivaju svoj pločnik od
        // SidewalkBuilder-a na susjednim ravnim pločicama, pa se ovdje ne dupliciraju.
        var sidewalkMat = SidewalkBuilder.GetOrCreateMaterial();
        var cube = SidewalkBuilder.GetCubeMesh();

        var root = new GameObject("Tile_Road_Roundabout");

        // Ground - ista ravna zelena podloga cijele pločice kao i svaka druga cesta.
        var ground = new GameObject("Ground");
        ground.transform.SetParent(root.transform, false);
        ground.transform.localPosition = new Vector3(0f, groundY, 0f);
        ground.transform.localScale = new Vector3(half * 2f, 1f, half * 2f);
        ground.AddComponent<MeshFilter>().sharedMesh = flatQuad;
        ground.AddComponent<MeshRenderer>().sharedMaterial = groundMat;
        ground.AddComponent<BoxCollider>();

        // Prsten - puni krug, trava u sredini ostaje vidljiva (Ground) jer prsten nema unutarnji disk.
        var ring = new GameObject("Ring");
        ring.transform.SetParent(root.transform, false);
        ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
        ring.AddComponent<MeshRenderer>().sharedMaterial = roadMat;

        var laneLine = new GameObject("LaneLine");
        laneLine.transform.SetParent(root.transform, false);
        laneLine.AddComponent<MeshFilter>().sharedMesh = laneLineMesh;
        laneLine.AddComponent<MeshRenderer>().sharedMaterial = lineMat;

        var sidewalks = new GameObject("Sidewalks");
        sidewalks.transform.SetParent(root.transform, false);
        SidewalkBuilder.PlaceCurbArc(sidewalks.transform, "Sidewalk_Inner", cube, sidewalkMat, Vector3.zero,
            ringInner - SidewalkBuilder.SidewalkWidth, ringInner, 0f, 360f, 32);

        // 4 priključka od ruba pločice - preklapaju se DUBOKO u prsten (do sredine trake, ne
        // samo do vanjskog ruba) da ravni rub priključka uvijek padne unutar zaobljenog prstena
        // (inače uglovi ravnog kraka vire izvan/unutar kružnice i vidi se šav na spoju).
        float approachInner = ringMid;
        float approachLen = half - approachInner;
        float approachCenter = approachInner + approachLen * 0.5f;
        MakeApproach(root.transform, "Approach_N", flatQuad, roadMat, new Vector3(0f, roadY, approachCenter), new Vector3(roadWidth, 1f, approachLen));
        MakeApproach(root.transform, "Approach_S", flatQuad, roadMat, new Vector3(0f, roadY, -approachCenter), new Vector3(roadWidth, 1f, approachLen));
        MakeApproach(root.transform, "Approach_E", flatQuad, roadMat, new Vector3(approachCenter, roadY, 0f), new Vector3(approachLen, 1f, roadWidth));
        MakeApproach(root.transform, "Approach_W", flatQuad, roadMat, new Vector3(-approachCenter, roadY, 0f), new Vector3(approachLen, 1f, roadWidth));

        var tileData = root.AddComponent<TileData>();
        tileData.north = Socket.Cesta;
        tileData.east = Socket.Cesta;
        tileData.south = Socket.Cesta;
        tileData.west = Socket.Cesta;
        tileData.category = TileCategory.Intersection;
        tileData.weight = 1f;

        var savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        RegisterTileAsset(savedPrefab);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("RoundaboutMeshBuilder: kružni tok stvoren i dodan u TileSet.");
    }

    static void MakeApproach(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // Puni prsten (annulus) - dvije trake vrhova (unutarnji/vanjski radijus) obiđene 360°,
    // ista trokutna shema kao RoadCurveMeshBuilder.FillArcMesh, samo za puni krug.
    static void FillRingMesh(Mesh mesh, float innerR, float outerR, float y, int segs)
    {
        mesh.Clear();
        var verts = new List<Vector3>();
        var tris = new List<int>();

        for (int i = 0; i <= segs; i++)
        {
            float ang = Mathf.Deg2Rad * (360f * i / segs);
            float cx = Mathf.Cos(ang);
            float cz = Mathf.Sin(ang);
            verts.Add(new Vector3(cx * innerR, y, cz * innerR));
            verts.Add(new Vector3(cx * outerR, y, cz * outerR));
        }

        for (int i = 0; i < segs; i++)
        {
            int b = i * 2;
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

        var mesh = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(path) };
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static void RegisterTileAsset(GameObject prefab)
    {
        var tileData = prefab.GetComponent<TileData>();

        var existingAsset = AssetDatabase.LoadAssetAtPath<TileAsset>(TileAssetPath);
        if (existingAsset == null)
        {
            existingAsset = ScriptableObject.CreateInstance<TileAsset>();
            AssetDatabase.CreateAsset(existingAsset, TileAssetPath);
        }
        existingAsset.prefab = tileData;
        existingAsset.allowRotation = false; // prsten je simetričan na sve 4 strane, rotacija ne mijenja ništa
        existingAsset.preventAdjacentSelf = true; // kružni tok se ne smije naslanjati izravno na drugi kružni tok
        EditorUtility.SetDirty(existingAsset);

        var tileSet = AssetDatabase.LoadAssetAtPath<TileSet>(TileSetPath);
        if (tileSet == null)
        {
            Debug.LogError("RoundaboutMeshBuilder: nije pronađen TileSet.asset - dodaj TileAsset_Roundabout ručno.");
            return;
        }
        if (!tileSet.tiles.Contains(existingAsset))
        {
            tileSet.tiles.Add(existingAsset);
            EditorUtility.SetDirty(tileSet);
        }
    }
}
