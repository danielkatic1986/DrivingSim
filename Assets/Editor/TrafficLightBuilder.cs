using UnityEditor;
using UnityEngine;

// Ručno pokretani alati (Tools > WFC > ...) za semafore.
//
// "Remove Traffic Lights From Cross+T" čisti eventualnu staru grešku gdje su semafori bili
// zapečeni izravno u SVAKI Tile_Road_Cross/T (pa su se pojavljivali na baš svakom raskrižju).
//
// "Build Rare Traffic Light Intersection" gradi POSEBNU, rijetku varijantu raskrižja
// (Tile_Road_Cross_TrafficLights, kopija običnog Cross-a + semafori) i registrira je u
// TileSet s niskom težinom - obični Cross ostaje čest i bez semafora, a ova varijanta se
// pojavljuje tu i tamo, kako je i tražjeno.
public static class TrafficLightBuilder
{
    const string CrossPath = "Assets/Prefabs/Tiles/Tile_Road_Cross.prefab";
    const string TPath = "Assets/Prefabs/Tiles/Tile_Road_T.prefab";
    const string CrossWithLightsPath = "Assets/Prefabs/Tiles/Tile_Road_Cross_TrafficLights.prefab";
    const string TileAssetPath = "Assets/Prefabs/Tiles/TileAsset_CrossTrafficLights.asset";
    const string TileSetPath = "Assets/Prefabs/Tiles/TileSet.asset";
    const string RoadMatPath = "Assets/Materials/Tile_RoadMat.mat";
    const float roadHalf = 3f; // pola nove realne širine ceste (6m)

    [MenuItem("Tools/WFC/Remove Traffic Lights From Cross+T")]
    public static void RemoveFromCrossAndT()
    {
        RemoveGroup(CrossPath);
        RemoveGroup(TPath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("TrafficLightBuilder: 'TrafficLights' grupa uklonjena iz Cross i T (ako je postojala).");
    }

    static void RemoveGroup(string prefabPath)
    {
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        var group = root.transform.Find("TrafficLights");
        if (group != null)
        {
            Object.DestroyImmediate(group.gameObject);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        PrefabUtility.UnloadPrefabContents(root);
    }

    [MenuItem("Tools/WFC/Build Rare Traffic Light Intersection")]
    public static void BuildRareIntersection()
    {
        // Prvo makni eventualnu staru grešku iz Cross/T (siguran no-op ako je već čisto).
        RemoveGroup(CrossPath);
        RemoveGroup(TPath);

        var poleMesh = GetPrimitiveMesh(PrimitiveType.Cylinder);
        var headMesh = GetPrimitiveMesh(PrimitiveType.Cube);
        var lampMesh = GetPrimitiveMesh(PrimitiveType.Sphere);

        var poleMat = AssetDatabase.LoadAssetAtPath<Material>(RoadMatPath);
        if (poleMat == null)
        {
            Debug.LogError("TrafficLightBuilder: nije pronađen Tile_RoadMat - provjeri putanju.");
            return;
        }

        var redMat = GetOrCreateLampMaterial("Assets/Materials/Semafor_RedMat.mat", new Color(0.9f, 0.05f, 0.05f));
        var yellowMat = GetOrCreateLampMaterial("Assets/Materials/Semafor_YellowMat.mat", new Color(0.95f, 0.75f, 0.05f));
        var greenMat = GetOrCreateLampMaterial("Assets/Materials/Semafor_GreenMat.mat", new Color(0.1f, 0.85f, 0.2f));

        // Napravi POSEBNU kopiju Cross-a (ne dira original) i doda semafore na kopiju.
        AssetDatabase.DeleteAsset(CrossWithLightsPath);
        if (!AssetDatabase.CopyAsset(CrossPath, CrossWithLightsPath))
        {
            Debug.LogError("TrafficLightBuilder: kopiranje Tile_Road_Cross.prefab nije uspjelo.");
            return;
        }

        var root = PrefabUtility.LoadPrefabContents(CrossWithLightsPath);
        var old = root.transform.Find("TrafficLights");
        if (old != null) Object.DestroyImmediate(old.gameObject);

        var group = new GameObject("TrafficLights");
        group.transform.SetParent(root.transform, false);

        float c = roadHalf + 0.6f;
        TrafficLight ne = BuildTrafficLightProp(group.transform, new Vector3(c, 0, c), "TrafficLight_NE", poleMesh, headMesh, lampMesh, poleMat, redMat, yellowMat, greenMat);
        TrafficLight sw = BuildTrafficLightProp(group.transform, new Vector3(-c, 0, -c), "TrafficLight_SW", poleMesh, headMesh, lampMesh, poleMat, redMat, yellowMat, greenMat);
        TrafficLight nw = BuildTrafficLightProp(group.transform, new Vector3(-c, 0, c), "TrafficLight_NW", poleMesh, headMesh, lampMesh, poleMat, redMat, yellowMat, greenMat);
        TrafficLight se = BuildTrafficLightProp(group.transform, new Vector3(c, 0, -c), "TrafficLight_SE", poleMesh, headMesh, lampMesh, poleMat, redMat, yellowMat, greenMat);

        var controller = group.AddComponent<TrafficLightController>();
        controller.northSouth = new TrafficLight[] { ne, sw };
        controller.eastWest = new TrafficLight[] { nw, se };

        PrefabUtility.SaveAsPrefabAsset(root, CrossWithLightsPath);
        PrefabUtility.UnloadPrefabContents(root);

        // Registriraj kao NOVU, zasebnu (rijetku) TileAsset varijantu - obični Cross ostaje čest.
        var prefabGO = AssetDatabase.LoadAssetAtPath<GameObject>(CrossWithLightsPath);
        var tileData = prefabGO.GetComponent<TileData>();

        var tileAsset = AssetDatabase.LoadAssetAtPath<TileAsset>(TileAssetPath);
        if (tileAsset == null)
        {
            tileAsset = ScriptableObject.CreateInstance<TileAsset>();
            AssetDatabase.CreateAsset(tileAsset, TileAssetPath);
        }
        tileAsset.prefab = tileData;
        tileAsset.allowRotation = true;
        EditorUtility.SetDirty(tileAsset);

        var tileSet = AssetDatabase.LoadAssetAtPath<TileSet>(TileSetPath);
        if (tileSet != null && !tileSet.tiles.Contains(tileAsset))
        {
            tileSet.tiles.Add(tileAsset);
            EditorUtility.SetDirty(tileSet);
        }

        // Nisko naspram običnog Cross-a (weight 1) - pojavljuje se rijetko.
        tileData.weight = 0.08f;
        EditorUtility.SetDirty(tileData);
        PrefabUtility.SavePrefabAsset(prefabGO);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("TrafficLightBuilder: rijetka varijanta 'Tile_Road_Cross_TrafficLights' dodana u TileSet (weight 0.08).");
    }

    static Material GetOrCreateLampMaterial(string path, Color color)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var mat = new Material(shader);
        mat.SetColor("_BaseColor", color);
        mat.EnableKeyword("_EMISSION");
        mat.SetColor("_EmissionColor", color * 2.5f);
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    static TrafficLight BuildTrafficLightProp(Transform parent, Vector3 localPos, string name,
        Mesh poleMesh, Mesh headMesh, Mesh lampMesh, Material poleMat, Material redMat, Material yellowMat, Material greenMat)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;
        root.transform.localRotation = Quaternion.LookRotation((-localPos).normalized, Vector3.up);

        var pole = new GameObject("Pole");
        pole.transform.SetParent(root.transform, false);
        pole.transform.localPosition = new Vector3(0f, 1.25f, 0f);
        pole.transform.localScale = new Vector3(0.08f, 1.25f, 0.08f); // ugrađeni cilindar je visok 2 -> 2.5m
        pole.AddComponent<MeshFilter>().sharedMesh = poleMesh;
        pole.AddComponent<MeshRenderer>().sharedMaterial = poleMat;

        var head = new GameObject("Head");
        head.transform.SetParent(root.transform, false);
        head.transform.localPosition = new Vector3(0f, 2.7f, 0f);
        head.transform.localScale = new Vector3(0.35f, 0.9f, 0.25f);
        head.AddComponent<MeshFilter>().sharedMesh = headMesh;
        head.AddComponent<MeshRenderer>().sharedMaterial = poleMat;

        GameObject redLamp = MakeLamp(root.transform, "Lamp_Red", 0.28f, lampMesh, redMat);
        GameObject yellowLamp = MakeLamp(root.transform, "Lamp_Yellow", 0f, lampMesh, yellowMat);
        GameObject greenLamp = MakeLamp(root.transform, "Lamp_Green", -0.28f, lampMesh, greenMat);
        redLamp.SetActive(true);

        var tl = root.AddComponent<TrafficLight>();
        tl.redLamp = redLamp;
        tl.yellowLamp = yellowLamp;
        tl.greenLamp = greenLamp;
        return tl;
    }

    static GameObject MakeLamp(Transform parent, string name, float yOffset, Mesh lampMesh, Material mat)
    {
        var lamp = new GameObject(name);
        lamp.transform.SetParent(parent, false);
        lamp.transform.localPosition = new Vector3(0f, 2.7f + yOffset, 0.18f);
        lamp.transform.localScale = Vector3.one * 0.22f;
        lamp.AddComponent<MeshFilter>().sharedMesh = lampMesh;
        lamp.AddComponent<MeshRenderer>().sharedMaterial = mat;
        lamp.SetActive(false);
        return lamp;
    }

    static Mesh GetPrimitiveMesh(PrimitiveType type)
    {
        var go = GameObject.CreatePrimitive(type);
        var mesh = go.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(go);
        return mesh;
    }
}
