using System.Collections.Generic;
using UnityEngine;

// Proceduralna autocesta 2+2 trake: beskonačna putanja s povremenim blagim
// skretanjima lijevo/desno i prolascima kroz tunele. Gradi se u chunkovima
// oko viewer-a (auta) i streama se kao i ostali teren - daleki chunkovi se brišu.
//
// Zalijepi na WFCGenerator GameObject, poveži viewer (auto) i materijale.
// Auto se spawna na SpawnPoint (desna sjeverna traka) preko CarController-a.

// Jedan korak putanje autoceste.
class HighwayPathPoint
{
    public Vector3 pos;
    public float headingRad;
    public bool inTunnel;
}

// Skuplja vrhove i trokute pa gradi Mesh na kraju (kao TileVisual).
class HighwayMeshBuilder
{
    public List<Vector3> verts = new List<Vector3>();
    public List<int> tris = new List<int>();

    // a-b je jedan rub (p0), c-d drugi rub (p1) - oba okomita na smjer ceste.
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int vertexStart = verts.Count;
        verts.Add(a);
        verts.Add(b);
        verts.Add(c);
        verts.Add(d);
        tris.Add(vertexStart);
        tris.Add(vertexStart + 2);
        tris.Add(vertexStart + 1);
        tris.Add(vertexStart + 1);
        tris.Add(vertexStart + 2);
        tris.Add(vertexStart + 3);
    }

    public Mesh Build(string name)
    {
        if (verts.Count == 0) return null;

        Vector3[] va = new Vector3[verts.Count];
        for (int i = 0; i < va.Length; i++)
            va[i] = verts[i];
        int[] ta = new int[tris.Count];
        for (int i = 0; i < ta.Length; i++)
            ta[i] = tris[i];

        var mesh = new Mesh { name = name };
        mesh.SetVertices(va);
        mesh.SetTriangles(ta, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}

public class HighwayGenerator : MonoBehaviour
{
    [Tooltip("Transform igrača (auto) - oko njega se streama cesta.")]
    public Transform viewer;

    [Header("Materijali")]
    public Material roadMaterial;
    public Material lineMaterial;
    public Material concreteMaterial;
    public Material grassMaterial;

    [Header("Geometrija")]
    [Tooltip("Pola širine ceste (m). 16 m = 2+2 trake.")]
    public float roadHalfWidth = 8f;
    [Tooltip("Širina medijane (m).")]
    public float medianWidth = 2f;
    [Tooltip("Visina betonske medijane (bloka) (m).")]
    public float medianHeight = 1f;
    [Tooltip("Širina pločnika (ramena) uz rub ceste (m).")]
    public float shoulderWidth = 1.5f;
    [Tooltip("Udaljenost ograde od centra ceste (m).")]
    public float guardrailOffset = 10.5f;
    [Tooltip("Visina ograde - cvrsti betonski zid (m).")]
    public float guardrailHeight = 1.1f;
    [Tooltip("Debljina ograde (m).")]
    public float guardrailThickness = 0.5f;
    [Tooltip("Širina bijele crte (m).")]
    public float lineWidth = 0.3f;
    [Tooltip("Visina asfalta (m).")]
    public float roadHeight = 0.03f;

    [Header("Putanja")]
    [Tooltip("Razmak točaka centrline (m).")]
    public float stepLength = 5f;
    [Tooltip("Vjerojatnost početka skretanja po koraku (0-1).")]
    public float turnChance = 0.015f;
    [Tooltip("Promjena kuta po koraku tijekom skretanja (stupnjevi).")]
    public float turnStep = 0.6f;
    [Tooltip("Raspon broja koraka u jednom skretanju (min, max).")]
    public Vector2Int curveLengthRange = new Vector2Int(20, 60);

    [Header("Tuneli")]
    [Tooltip("Dužina tunela (min, max m) - varijabilna, ne prekratka.")]
    public Vector2 tunnelLengthRange = new Vector2(300f, 900f);
    [Tooltip("Razmak između tunela - od kraja jednog do početka idućeg (min, max m).")]
    public Vector2 tunnelSpacingRange = new Vector2(600f, 1100f);
    [Tooltip("Visina tunela (m).")]
    public float tunnelHeight = 5.5f;
    [Tooltip("Koliko su zidovi tunela van ograde (m).")]
    public float tunnelWallOffset = 0.5f;

    [Header("Streamanje")]
    [Tooltip("Dužina ceste koja se drži ispred/iza igrača (m).")]
    public float halfLength = 400f;
    [Tooltip("Dužina jednog chunka (m).")]
    public float chunkLength = 125f;

    [Header("Spawn")]
    [Tooltip("Pomak desno od centra ceste za spawn (m). 6.25 = desna sjeverna traka.")]
    public float spawnLaneOffset = 6.25f;

    [Header("Pejzaž")]
    [Tooltip("Prefabovi drveća koji se stavljaju uz cestu (deterministički nasumično).")]
    public GameObject[] treePrefabs;
    [Tooltip("Vjerojatnost da na koraku putanje bude nešto sa strane (0-1).")]
    public float sceneryChance = 0.35f;
    [Tooltip("Udaljenost pejzaža od centra ceste (min, max m) - van ograde.")]
    public Vector2 sceneryOffsetRange = new Vector2(14f, 20f);
    [Tooltip("Udio drveća naspram kuća (0-1).")]
    public float treeWeight = 0.6f;

    List<HighwayPathPoint> path = new List<HighwayPathPoint>();
    List<Vector2> tunnels = new List<Vector2>(); // x = početak, y = kraj (metara)
    System.Random rng;
    bool curving;
    float curveDir;
    int curveStepsLeft;
    int viewerIdx;
    int chunkSize;
    Dictionary<int, GameObject> chunks = new Dictionary<int, GameObject>();

    public Vector3 SpawnPoint { get; private set; }
    public float SpawnHeading { get; private set; }

    void Awake()
    {
        chunkSize = Mathf.Max(1, Mathf.RoundToInt(chunkLength / stepLength));
        rng = new System.Random(0);

        var start = new HighwayPathPoint();
        start.pos = new Vector3(10f, 0f, 10f);
        start.headingRad = 0f;
        start.inTunnel = false;
        path.Add(start);

        EnsurePath(0);

        Vector3 right = new Vector3(Mathf.Cos(start.headingRad), 0f, -Mathf.Sin(start.headingRad));
        SpawnPoint = start.pos + right * spawnLaneOffset;
        SpawnHeading = start.headingRad;

        var wfc = GetComponent<WFCTileGenerator>();
        if (wfc != null)
            wfc.SetSpawnPoint(SpawnPoint);
    }

    void Update()
    {
        if (viewer == null) return;

        viewerIdx = FindNearest(viewerIdx, viewer.position);
        EnsurePath(viewerIdx);
        UpdateChunks();
    }

    int FindNearest(int fromIdx, Vector3 pos)
    {
        int best = fromIdx;
        float bestD = float.MaxValue;
        int start = Mathf.Max(0, fromIdx - 50);
        int end = Mathf.Min(path.Count - 1, fromIdx + 400);
        for (int i = start; i <= end; i++)
        {
            float dx = path[i].pos.x - pos.x;
            float dz = path[i].pos.z - pos.z;
            float d = dx * dx + dz * dz;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    void EnsurePath(int upToIndex)
    {
        int target = upToIndex + Mathf.RoundToInt(halfLength / stepLength) + chunkSize * 2;
        while (path.Count <= target)
            ExtendPath();
    }

    void ExtendPath()
    {
        HighwayPathPoint prev = path[path.Count - 1];

        if (!curving && !prev.inTunnel && rng.NextDouble() < turnChance)
        {
            curving = true;
            curveDir = rng.NextDouble() < 0.5f ? -1f : 1f;
            curveStepsLeft = rng.Next(curveLengthRange.x, curveLengthRange.y + 1);
        }

        float heading = prev.headingRad;
        if (curving)
        {
            heading += curveDir * turnStep * Mathf.Deg2Rad;
            curveStepsLeft--;
            if (curveStepsLeft <= 0)
                curving = false;
        }

        var next = new HighwayPathPoint();
        Vector3 dir = new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading));
        next.pos = prev.pos + dir * stepLength;
        next.headingRad = heading;
        next.inTunnel = IsInTunnel(path.Count);
        path.Add(next);
    }

    bool IsInTunnel(int index)
    {
        float len = index * stepLength;
        EnsureTunnels(len);
        for (int t = 0; t < tunnels.Count; t++)
            if (len >= tunnels[t].x && len < tunnels[t].y)
                return true;
        return false;
    }

    void EnsureTunnels(float len)
    {
        while (tunnels.Count == 0 || tunnels[tunnels.Count - 1].y <= len)
        {
            float start;
            if (tunnels.Count == 0)
                start = 300f + (float)rng.NextDouble() * 200f; // prvi tunel 300-500 m
            else
                start = tunnels[tunnels.Count - 1].y
                    + tunnelSpacingRange.x
                    + (float)rng.NextDouble() * (tunnelSpacingRange.y - tunnelSpacingRange.x);
            float end = start
                + tunnelLengthRange.x
                + (float)rng.NextDouble() * (tunnelLengthRange.y - tunnelLengthRange.x);
            tunnels.Add(new Vector2(start, end));
        }
    }

    void UpdateChunks()
    {
        int centerChunk = Mathf.Max(0, viewerIdx / chunkSize);
        int halfChunks = Mathf.CeilToInt(halfLength / chunkLength);

        List<int> toRemove = new List<int>();
        foreach (var pair in chunks)
        {
            if (Mathf.Abs(pair.Key - centerChunk) > halfChunks + 1)
                toRemove.Add(pair.Key);
        }
        foreach (int key in toRemove)
        {
            Destroy(chunks[key]);
            chunks.Remove(key);
        }

        for (int c = centerChunk - halfChunks - 1; c <= centerChunk + halfChunks + 1; c++)
        {
            if (c < 0 || chunks.ContainsKey(c))
                continue;
            GameObject chunk = BuildChunk(c);
            if (chunk != null)
                chunks.Add(c, chunk);
        }
    }

    GameObject BuildChunk(int chunkIndex)
    {
        int i0 = chunkIndex * chunkSize;
        int i1 = Mathf.Min(path.Count - 1, i0 + chunkSize);
        // Čekaj dok putanja POTPUNO ne pokrije chunk - inače izgrađeni "prednji"
        // chunk ostaje djelomičan (rupa u cesti!) i nikad se ne dovrši.
        if (i1 - i0 < chunkSize) return null;
        if (i1 <= i0) return null;

        var road = new HighwayMeshBuilder();
        var shoulders = new HighwayMeshBuilder();
        var median = new HighwayMeshBuilder();
        var guard = new HighwayMeshBuilder();
        var lines = new HighwayMeshBuilder();
        var walls = new HighwayMeshBuilder();
        var slab = new HighwayMeshBuilder();
        var houseWalls = new HighwayMeshBuilder();
        var houseRoofs = new HighwayMeshBuilder();

        var go = new GameObject("HighwayChunk_" + chunkIndex);
        go.transform.SetParent(transform, false);

        for (int i = i0; i < i1; i++)
        {
            AddSegment(road, shoulders, median, guard, lines, walls, slab, i);
            AddScenery(go, houseWalls, houseRoofs, i);
            AddBarrierColliders(go, i);
        }

        AttachMesh(go, "Road", road, roadMaterial, true);
        AttachMesh(go, "Shoulders", shoulders, concreteMaterial, true);
        AttachMesh(go, "Median", median, concreteMaterial, false);
        AttachMesh(go, "Guard", guard, concreteMaterial, false);
        AttachMesh(go, "Lines", lines, lineMaterial, false);
        AttachMesh(go, "TunnelWalls", walls, roadMaterial, false);
        AttachMesh(go, "TunnelSlab", slab, roadMaterial, false);
        AttachMesh(go, "HouseWalls", houseWalls, concreteMaterial, false);
        AttachMesh(go, "HouseRoofs", houseRoofs, roadMaterial, false);

        return go;
    }

    void AttachMesh(GameObject container, string name, HighwayMeshBuilder builder, Material material, bool withCollider)
    {
        Mesh mesh = builder.Build(name);
        if (mesh == null) return;

        var go = new GameObject(name);
        go.transform.SetParent(container.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        if (withCollider)
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    void AddSegment(HighwayMeshBuilder road, HighwayMeshBuilder shoulders, HighwayMeshBuilder median, HighwayMeshBuilder guard, HighwayMeshBuilder lines, HighwayMeshBuilder walls, HighwayMeshBuilder slab, int i)
    {
        HighwayPathPoint p0 = path[i];
        HighwayPathPoint p1 = path[i + 1];

        Vector3 r0 = new Vector3(Mathf.Cos(p0.headingRad), 0f, -Mathf.Sin(p0.headingRad));
        Vector3 r1 = new Vector3(Mathf.Cos(p1.headingRad), 0f, -Mathf.Sin(p1.headingRad));

        float h = roadHeight;
        float mw = medianWidth * 0.5f;

        // Asfalt (2+2 trake).
        AddStrip(road, p0, p1, r0, r1, -roadHalfWidth, roadHalfWidth, h, false);

        // Pločnici (ramena) uz oba ruba ceste.
        float shw = roadHalfWidth + shoulderWidth;
        AddStrip(shoulders, p0, p1, r0, r1, -shw, -roadHalfWidth, h + 0.005f, false);
        AddStrip(shoulders, p0, p1, r0, r1, roadHalfWidth, shw, h + 0.005f, false);

        // Betonska medijana (blok) između suprotnih smjerova - zatvorena kutija.
        // Zidovi imaju normalu prema VAN (cesti) da se vide s ceste.
        AddWall(median, p0, p1, r0, r1, mw, medianHeight, true);
        AddWall(median, p0, p1, r0, r1, -mw, medianHeight, false);
        AddStrip(median, p0, p1, r0, r1, -(mw + 0.1f), mw + 0.1f, medianHeight, false);
        AddStrip(median, p0, p1, r0, r1, -(mw + 0.1f), mw + 0.1f, -0.02f, true); // dno - volumen

        // Ograde - cvrsti betonski zidovi na vanjskim rubovima.
        AddGuard(guard, p0, p1, r0, r1, guardrailOffset, guardrailHeight);
        AddGuard(guard, p0, p1, r0, r1, -guardrailOffset, guardrailHeight);

        // Bijele crte - razdvajaju dvije trake u svakom smjeru.
        float laneLineOffset = (roadHalfWidth + mw) * 0.5f;
        AddLine(lines, p0, p1, r0, r1, laneLineOffset, h + 0.02f);
        AddLine(lines, p0, p1, r0, r1, -laneLineOffset, h + 0.02f);

        // Tunel: tamni zidovi + ploča iznad + portal na ulazu/izlazu.
        // Tunelski zidovi imaju normalu prema UNUTRA (tunelu) da se vide iznutra.
        if (p0.inTunnel || p1.inTunnel)
        {
            float w = guardrailOffset + tunnelWallOffset;
            float top = tunnelHeight;
            AddWall(walls, p0, p1, r0, r1, w, top, false);
            AddWall(walls, p0, p1, r0, r1, -w, top, true);

            float sw = w + 1.5f;
            AddStrip(slab, p0, p1, r0, r1, -sw, sw, top, true);

            // Portal (zid s rupom za cestu) na prijelazu u/iz tunela.
            if (p0.inTunnel != p1.inTunnel)
                AddPortal(walls, p0, r0, sw, w - 0.5f, top, 4.5f);
        }
    }

    // Traka (ravni quad) od pomaka oa do ob (može biti i negativno).
    // flipY=true okreće normalu prema DOLJE (-Y) - za krov tunela da se vidi iznutra.
    void AddStrip(HighwayMeshBuilder b, HighwayPathPoint p0, HighwayPathPoint p1, Vector3 r0, Vector3 r1, float oa, float ob, float y, bool flipY)
    {
        Vector3 a0 = p0.pos + r0 * oa;
        Vector3 b0 = p0.pos + r0 * ob;
        Vector3 a1 = p1.pos + r1 * oa;
        Vector3 b1 = p1.pos + r1 * ob;
        if (flipY)
            b.Quad(new Vector3(b0.x, y, b0.z), new Vector3(a0.x, y, a0.z), new Vector3(b1.x, y, b1.z), new Vector3(a1.x, y, a1.z));
        else
            b.Quad(new Vector3(a0.x, y, a0.z), new Vector3(b0.x, y, b0.z), new Vector3(a1.x, y, a1.z), new Vector3(b1.x, y, b1.z));
    }

    // Cvrsti betonski zid uz rub ceste (ograda) - ZATVORENA kutija (volumen)
    // da MeshCollider pouzdano zaustavlja auto, čak i pri velikoj brzini.
    void AddGuard(HighwayMeshBuilder b, HighwayPathPoint p0, HighwayPathPoint p1, Vector3 r0, Vector3 r1, float offset, float height)
    {
        float half = guardrailThickness * 0.5f;
        float near = offset - half; // prema centru
        float far = offset + half;  // prema travi

        // unutarnja ploha (prema cesti): normala prema centru
        AddWall(b, p0, p1, r0, r1, near, height, false);
        // vanjska ploha (prema travi): normala prema van
        AddWall(b, p0, p1, r0, r1, far, height, true);
        // vrh
        AddStrip(b, p0, p1, r0, r1, Mathf.Min(near, far), Mathf.Max(near, far), height, false);
        // dno (skriveno) - zatvara kutiju za volumen
        AddStrip(b, p0, p1, r0, r1, Mathf.Min(near, far), Mathf.Max(near, far), -0.02f, true);
    }

    // Fizičke prepreke (BoxCollider) - pouzdano zaustavljaju auto, za razliku od
    // MeshCollidera na tankim plohama. Po segmentu: medijana + dvije ograde.
    void AddBarrierColliders(GameObject chunk, int i)
    {
        HighwayPathPoint p0 = path[i];
        HighwayPathPoint p1 = path[i + 1];

        Vector3 mid = (p0.pos + p1.pos) * 0.5f;
        float heading = p0.headingRad;
        float segLen = stepLength + 1f; // +1 preklapanje - bez pukotina

        AddBarrierBox(chunk, mid, heading, new Vector3(medianWidth + 0.2f, medianHeight, segLen), 0f);
        AddBarrierBox(chunk, mid, heading, new Vector3(guardrailThickness, guardrailHeight, segLen), guardrailOffset);
        AddBarrierBox(chunk, mid, heading, new Vector3(guardrailThickness, guardrailHeight, segLen), -guardrailOffset);
    }

    void AddBarrierBox(GameObject chunk, Vector3 mid, float headingRad, Vector3 size, float offset)
    {
        Vector3 r = new Vector3(Mathf.Cos(headingRad), 0f, -Mathf.Sin(headingRad));
        Vector3 pos = mid + r * offset;

        var go = new GameObject("Barrier");
        go.transform.SetParent(chunk.transform, false);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.Euler(0f, headingRad * Mathf.Rad2Deg, 0f);
        go.transform.localScale = size;
        go.AddComponent<BoxCollider>(); // BoxCollider 1,1,1 * localScale = veličina
    }

    void AddLine(HighwayMeshBuilder lines, HighwayPathPoint p0, HighwayPathPoint p1, Vector3 r0, Vector3 r1, float offset, float h)
    {
        float half = lineWidth * 0.5f;
        Vector3 a0 = p0.pos - r0 * (offset + half);
        Vector3 b0 = p0.pos - r0 * (offset - half);
        Vector3 a1 = p1.pos - r1 * (offset + half);
        Vector3 b1 = p1.pos - r1 * (offset - half);
        lines.Quad(new Vector3(a0.x, h, a0.z), new Vector3(b0.x, h, b0.z), new Vector3(a1.x, h, a1.z), new Vector3(b1.x, h, b1.z));
    }

    // Okomiti zid (od y=0 do y=top) uz putanju na pomaku offset.
    // flip=false -> normala -r (vidljivo s +r strane, npr. tunel), flip=true -> normala +r.
    void AddWall(HighwayMeshBuilder walls, HighwayPathPoint p0, HighwayPathPoint p1, Vector3 r0, Vector3 r1, float offset, float top, bool flip)
    {
        Vector3 a0 = p0.pos + r0 * offset;
        Vector3 a1 = p1.pos + r1 * offset;
        if (flip)
        {
            walls.Quad(
                new Vector3(a0.x, 0f, a0.z),
                new Vector3(a1.x, 0f, a1.z),
                new Vector3(a0.x, top, a0.z),
                new Vector3(a1.x, top, a1.z));
        }
        else
        {
            walls.Quad(
                new Vector3(a0.x, 0f, a0.z),
                new Vector3(a0.x, top, a0.z),
                new Vector3(a1.x, 0f, a1.z),
                new Vector3(a1.x, top, a1.z));
        }
    }

    // Portal tunela: okomiti zid s rupom za cestu, na prijelazu u/iz tunela.
    // Normala gleda prema -f (prema vozaču koji se približava).
    void AddPortal(HighwayMeshBuilder b, HighwayPathPoint p, Vector3 r, float tw, float hw, float top, float holeTop)
    {
        // lijeva strana rupe
        b.Quad(
            new Vector3(p.pos.x + r.x * (-tw), 0f, p.pos.z + r.z * (-tw)),
            new Vector3(p.pos.x + r.x * (-hw), 0f, p.pos.z + r.z * (-hw)),
            new Vector3(p.pos.x + r.x * (-tw), top, p.pos.z + r.z * (-tw)),
            new Vector3(p.pos.x + r.x * (-hw), top, p.pos.z + r.z * (-hw)));
        // desna strana rupe
        b.Quad(
            new Vector3(p.pos.x + r.x * hw, 0f, p.pos.z + r.z * hw),
            new Vector3(p.pos.x + r.x * tw, 0f, p.pos.z + r.z * tw),
            new Vector3(p.pos.x + r.x * hw, top, p.pos.z + r.z * hw),
            new Vector3(p.pos.x + r.x * tw, top, p.pos.z + r.z * tw));
        // vrh iznad rupe
        b.Quad(
            new Vector3(p.pos.x + r.x * (-hw), holeTop, p.pos.z + r.z * (-hw)),
            new Vector3(p.pos.x + r.x * hw, holeTop, p.pos.z + r.z * hw),
            new Vector3(p.pos.x + r.x * (-hw), top, p.pos.z + r.z * (-hw)),
            new Vector3(p.pos.x + r.x * hw, top, p.pos.z + r.z * hw));
    }

    // Pejzaž uz cestu: deterministički po indeksu koraka - drvo ili kuća sa strane.
    void AddScenery(GameObject chunk, HighwayMeshBuilder houseWalls, HighwayMeshBuilder houseRoofs, int i)
    {
        int bits = Mix((int)(i * 73856093 + 19349663)) & 0x7FFFFFFF; // pozitivan, dobro izmiješan
        double r = bits / (double)0x7FFFFFFF;
        if (r > sceneryChance) return;

        HighwayPathPoint p = path[i];
        float dir = ((bits >> 15) & 1) == 0 ? -1f : 1f;
        float off = sceneryOffsetRange.x + (float)r * (sceneryOffsetRange.y - sceneryOffsetRange.x);
        Vector3 rvec = new Vector3(Mathf.Cos(p.headingRad), 0f, -Mathf.Sin(p.headingRad));
        Vector3 pos = p.pos + rvec * (dir * off);

        // Drvo ili kuća: podjela unutar [0, sceneryChance] (r <= sceneryChance).
        if (r < sceneryChance * treeWeight && treePrefabs != null && treePrefabs.Length > 0)
        {
            GameObject prefab = treePrefabs[(bits >> 5) % treePrefabs.Length];
            if (prefab == null) return;
            GameObject tree = Instantiate(prefab, chunk.transform);
            tree.transform.localPosition = pos;
            tree.transform.localRotation = Quaternion.Euler(0f, (float)(bits % 360), 0f);
            float s = 0.8f + ((bits >> 9) % 40) / 100f;
            tree.transform.localScale = new Vector3(s, s, s);
        }
        else
        {
            BuildHouse(houseWalls, houseRoofs, pos, p.headingRad, dir);
        }
    }

    // Dobar deterministički hash (splitmix32) - da se drveća/kuće ne gomilaju u liniju.
    int Mix(int x)
    {
        x ^= x >> 16;
        x = (int)(x * -2149168083); // 0x7feb352d
        x ^= x >> 15;
        x = (int)(x * -2073254261); // 0x846ca68b
        x ^= x >> 16;
        return x;
    }

    // Jednostavna kuća: kutija (zidovi) + ravni krov. Pročelje gleda prema cesti.
    void BuildHouse(HighwayMeshBuilder houseWalls, HighwayMeshBuilder houseRoofs, Vector3 pos, float headingRad, float dir)
    {
        Vector3 f = new Vector3(Mathf.Sin(headingRad), 0f, Mathf.Cos(headingRad));
        Vector3 front = new Vector3(Mathf.Cos(headingRad), 0f, -Mathf.Sin(headingRad)) * -dir;

        float hx = 3.2f;
        float hz = 2.4f;
        float wallH = 2.4f;

        Vector3 fl = pos + f * (-hx) + front * hz;
        Vector3 fr = pos + f * ( hx) + front * hz;
        Vector3 bl = pos + f * (-hx) + front * (-hz);
        Vector3 br = pos + f * ( hx) + front * (-hz);

        WallQuad(houseWalls, fl, fr, wallH, false);
        WallQuad(houseWalls, bl, br, wallH, true);
        WallQuad(houseWalls, bl, fl, wallH, false);
        WallQuad(houseWalls, br, fr, wallH, true);

        float ex = hx + 0.4f;
        float ez = hz + 0.4f;
        Vector3 r1 = pos + f * ( ex) + front * ez;
        Vector3 r2 = pos + f * (-ex) + front * ez;
        Vector3 r3 = pos + f * ( ex) + front * (-ez);
        Vector3 r4 = pos + f * (-ex) + front * (-ez);
        houseRoofs.Quad(r4, r3, r2, r1);
    }

    // Okomiti zid kuće između dviju donjih točaka a,b do visine h.
    // flip=true -> normala prema +strani, flip=false -> prema -strani (vanjski zidovi).
    void WallQuad(HighwayMeshBuilder b, Vector3 a, Vector3 c, float h, bool flip)
    {
        if (flip)
            b.Quad(a, c, new Vector3(a.x, h, a.z), new Vector3(c.x, h, c.z));
        else
            b.Quad(a, new Vector3(a.x, h, a.z), c, new Vector3(c.x, h, c.z));
    }
}