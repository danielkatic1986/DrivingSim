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

    // Trokut s normalom okrenutom prema 'outward' - ako je namotaj krivi, b/c se
    // zamijene da ploha uvijek gleda prema van (npr. prema cesti).
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
    {
        Vector3 n = Vector3.Cross(b - a, c - a);
        if (Vector3.Dot(n, outward) < 0f)
        {
            Vector3 t = b;
            b = c;
            c = t;
        }
        int vertexStart = verts.Count;
        verts.Add(a);
        verts.Add(b);
        verts.Add(c);
        tris.Add(vertexStart);
        tris.Add(vertexStart + 1);
        tris.Add(vertexStart + 2);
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
    public float medianHeight = 0.8f;
    [Tooltip("Širina pločnika (ramena) uz rub ceste (m).")]
    public float shoulderWidth = 1.5f;
    [Tooltip("Udaljenost ograde od centra ceste (m).")]
    public float guardrailOffset = 10.5f;
    [Tooltip("Visina ograde - cvrsti betonski zid (m).")]
    public float guardrailHeight = 0.8f;
    [Tooltip("Debljina ograde (m).")]
    public float guardrailThickness = 0.5f;
    [Tooltip("Za koliko su rezervni BoxCollideri ograda/medijane uvučeni iza vidljive plohe (m). " +
             "Glavni sudar ide preko glatkog MeshCollidera ograde; boxevi samo sprečavaju prolazak kroz zid.")]
    public float barrierRecess = 0.12f;
    [Tooltip("Širina bijele crte (m).")]
    public float lineWidth = 0.3f;
    [Tooltip("Visina asfalta (m).")]
    public float roadHeight = 0.03f;
    [Tooltip("Koliko se trava (tlo) širi od ograde prema van (m). Drži tlo ispod pejzaža i kuća.")]
    public float grassWidth = 80f;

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

    [Header("Ograničenja brzine i znakovi")]
    [Tooltip("Postavljaj prometne znakove uz cestu.")]
    public bool buildSigns = true;
    [Tooltip("Ograničenje na autocesti (km/h).")]
    public int limitDefault = 130;
    [Tooltip("Ograničenje u zavoju i ispred njega (km/h).")]
    public int limitCurve = 110;
    [Tooltip("Ograničenje u tunelu i ispred njega (km/h).")]
    public int limitTunnel = 100;
    [Tooltip("Koliko prije zavoja vrijedi ograničenje (m) - tu stoje znakovi.")]
    public float curveLeadMeters = 150f;
    [Tooltip("Koliko nakon zavoja još vrijedi ograničenje (m).")]
    public float curveTrailMeters = 50f;
    [Tooltip("Koliko prije tunela vrijedi ograničenje (m) - tu stoje znakovi.")]
    public float tunnelLeadMeters = 200f;
    [Tooltip("Koliko nakon tunela još vrijedi ograničenje (m).")]
    public float tunnelTrailMeters = 20f;
    [Tooltip("Ponovi znak ograničenja svakih toliko metara (ako se ne mijenja).")]
    public float signRepeatMeters = 1500f;
    [Tooltip("Udaljenost desnih znakova od centra ceste (m) - iza ograde.")]
    public float signSideOffset = 11.3f;
    [Tooltip("Ponovi znakove i lijevo, na srednjem zidu (na nekim autocestama se tako stavljaju).")]
    public bool signsOnMedian = false;
    [Tooltip("Zone ograničenja razmaknute manje od ovoga (m) se spajaju (bez 130 između).")]
    public float mergeGapMeters = 400f;
    [Tooltip("Ploča 'tunel + duljina + upali svjetla' toliko metara prije ulaza u tunel.")]
    public float tunnelInfoMeters = 450f;
    [Tooltip("Zaustavna crta i semafor toliko metara prije ulaza u tunel.")]
    public float tunnelStopLineMeters = 25f;

    [Header("Streamanje")]
    [Tooltip("Dužina ceste koja se drži ispred/iza igrača (m).")]
    public float halfLength = 400f;
    [Tooltip("Dužina jednog chunka (m).")]
    public float chunkLength = 125f;

    [Header("Spawn")]
    [Tooltip("Pomak desno od centra ceste za spawn (m). 6.25 = desna sjeverna traka.")]
    public float spawnLaneOffset = 6.25f;
    [Tooltip("Na kojem koraku putanje auto počinje. Mora biti > 0 da cesta postoji i IZA auta (inače stražnji kotači vise u praznini).")]
    public int spawnPathIndex = 12;

    [Header("Pejzaž")]
    [Tooltip("Prefabovi drveća koji se stavljaju uz cestu (deterministički nasumično).")]
    public GameObject[] treePrefabs;
    [Tooltip("Vjerojatnost da na koraku putanje bude nešto sa strane (0-1).")]
    public float sceneryChance = 0.35f;
    [Tooltip("Udaljenost pejzaža od centra ceste (min, max m) - van ograde.")]
    public Vector2 sceneryOffsetRange = new Vector2(14f, 20f);
    [Tooltip("Udio drveća naspram kuća (0-1).")]
    public float treeWeight = 0.6f;

    [Header("Kuće - materijali")]
    [Tooltip("Materijal zidova kuća.")]
    public Material houseWallMaterial;
    [Tooltip("Materijal krova kuća (dvostrešni).")]
    public Material houseRoofMaterial;
    [Tooltip("Materijal vrata kuća.")]
    public Material houseDoorMaterial;
    [Tooltip("Materijal prozora kuća (stakla).")]
    public Material houseWindowMaterial;

    List<HighwayPathPoint> path = new List<HighwayPathPoint>();
    List<Vector2> tunnels = new List<Vector2>(); // x = početak, y = kraj (metara)
    System.Random rng;
    bool curving;
    float curveDir;
    int curveStepsLeft;
    int viewerIdx;
    int chunkSize;
    Dictionary<int, GameObject> chunks = new Dictionary<int, GameObject>();
    // Meshevi koje je chunk izgradio (cesta, ograde, kuće...). Destroy(GameObject) ih ne briše -
    // bez ovoga ostaju u memoriji do sljedećeg učitavanja scene i memorija raste tijekom vožnje.
    Dictionary<int, List<Mesh>> chunkMeshes = new Dictionary<int, List<Mesh>>();
    List<Mesh> buildingMeshes;
    RoadSigns signs;

    public Vector3 SpawnPoint { get; private set; }

    [Header("Scenarij")]
    [Tooltip("Seed i učestalost zavoja uzmi iz odabranog scenarija (ScenarioCatalog). Isključeno = seed 0.")]
    public bool useScenarioSeed = true;
    // Seed kojim je generirana putanja (upisuje se u dnevnik vožnje).
    public int RoadSeed { get; private set; }

    // Zakret generatora oko osi Y (rad) - za pretvorbu smjera putanje u svjetski.
    float WorldYawRad => transform.eulerAngles.y * Mathf.Deg2Rad;
    public float SpawnHeading { get; private set; }

    // ------------------------------------------------------------------
    // Trake (javni API za promet i bilježenje podataka)
    // Cesta je 2+2: po dvije trake u svakom smjeru, razdvojene medijanom.
    //   traka 0 = desna unutarnja, 1 = desna vanjska (+ smjer putanje)
    //   traka 2 = lijeva unutarnja, 3 = lijeva vanjska (- smjer putanje)
    // ------------------------------------------------------------------
    public const int LanesPerDirection = 2;
    public int LaneCount => LanesPerDirection * 2;

    // Širina jedne trake (m) - od ruba medijane do ruba asfalta, podijeljeno na 2.
    public float LaneWidth => (roadHalfWidth - medianWidth * 0.5f) / LanesPerDirection;

    // Koliko je ruta trenutno dugačka (m) - krajevi se generiraju tijekom vožnje.
    public float PathLength => Mathf.Max(0, path.Count - 1) * stepLength;

    // +1 = vozi u smjeru putanje, -1 = suprotni smjer.
    public int GetLaneDirection(int lane) => lane < LanesPerDirection ? 1 : -1;

    // Pomak sredine trake od centra ceste (m). Predznak prati GetLaneDirection.
    public float GetLaneOffset(int lane)
    {
        int idx = Mathf.Clamp(lane % LanesPerDirection, 0, LanesPerDirection - 1); // 0 = unutarnja
        float inner = medianWidth * 0.5f;
        float offset = inner + LaneWidth * (idx + 0.5f);
        return GetLaneDirection(lane) * offset;
    }

    // Točka na sredini trake za (indeks koraka putanje, t 0..1 unutar koraka).
    public bool TryGetLanePoint(int index, float t, int lane, out Vector3 pos, out float headingRad)
    {
        if (!TryGetPathPoint(index, t, out Vector3 center, out headingRad))
        {
            pos = Vector3.zero;
            return false;
        }
        Vector3 right = new Vector3(Mathf.Cos(headingRad), 0f, -Mathf.Sin(headingRad));
        pos = center + right * GetLaneOffset(lane);
        pos.y = transform.position.y + roadHeight; // vozila stoje na asfaltu, ne na sredini putanje
        return true;
    }

    // Isto, ali po prijeđenoj udaljenosti (m) od početka rute - praktičnije za promet.
    public bool TryGetLanePointByDistance(float distance, int lane, out Vector3 pos, out float headingRad)
    {
        float steps = Mathf.Max(0f, distance) / stepLength;
        int index = Mathf.FloorToInt(steps);
        return TryGetLanePoint(index, steps - index, lane, out pos, out headingRad);
    }

    // Točka i smjer centra ceste (bez pomaka trake).
    public bool TryGetPathPoint(int index, float t, out Vector3 pos, out float headingRad)
    {
        pos = Vector3.zero;
        headingRad = 0f;
        if (path.Count == 0) return false;

        index = Mathf.Clamp(index, 0, path.Count - 1);
        HighwayPathPoint a = path[index];
        HighwayPathPoint b = path[Mathf.Min(index + 1, path.Count - 1)];
        float u = Mathf.Clamp01(t);

        pos = Vector3.Lerp(a.pos, b.pos, u);
        float aDeg = a.headingRad * Mathf.Rad2Deg;
        float bDeg = b.headingRad * Mathf.Rad2Deg;
        headingRad = Mathf.LerpAngle(aDeg, bDeg, u) * Mathf.Deg2Rad;

        // Putanja je u lokalnom prostoru generatora - van dajemo svjetske koordinate.
        pos = transform.TransformPoint(pos);
        headingRad += WorldYawRad;
        return true;
    }

    // ------------------------------------------------------------------
    // Ograničenja brzine (javni API za SpeedMonitor, navigaciju i znakove)
    // Zona počinje točno na znaku: curveLeadMeters prije zavoja, tunnelLeadMeters prije
    // tunela; tunel ima prednost pred zavojem. Ovisi samo o putanji (deterministički).
    // ------------------------------------------------------------------
    public enum LimitReason { None, Curve, Tunnel }

    public int GetSpeedLimit(int index) => GetSpeedLimit(index, out _);

    // Ograničenje na koraku: kao RawLimit, ali kratki "procjepi" od 130 između dvije zone
    // (npr. dva zavoja ili zavoj i tunel na manje od mergeGapMeters) se spajaju - inače se
    // znakovi 110 / 130 / 110 izmjenjuju svakih par stotina metara i nemaju smisla.
    public int GetSpeedLimit(int index, out LimitReason reason)
    {
        reason = LimitReason.None;
        if (path.Count == 0) return limitDefault;
        index = Mathf.Clamp(index, 0, path.Count - 1);
        int raw = RawLimit(index, out reason);
        if (raw != limitDefault) return raw;

        int m = Mathf.CeilToInt(mergeGapMeters / stepLength);
        int back = -1, fwd = -1;
        LimitReason rb = LimitReason.None, rf = LimitReason.None;
        for (int j = index - 1; j >= Mathf.Max(0, index - m); j--)
        {
            int l = RawLimit(j, out rb);
            if (l != limitDefault) { back = l; break; }
        }
        if (back < 0) return limitDefault;
        for (int j = index + 1; j <= index + m && j < path.Count; j++)
        {
            int l = RawLimit(j, out rf);
            if (l != limitDefault) { fwd = l; break; }
        }
        if (fwd < 0) return limitDefault;
        // Između zona vrijedi blaže od dva ograničenja (npr. 110 između zavoja i tunela).
        if (back >= fwd) { reason = rb; return back; }
        reason = rf;
        return fwd;
    }

    readonly Dictionary<int, (int limit, LimitReason reason)> rawLimitCache = new Dictionary<int, (int, LimitReason)>();

    int RawLimit(int index, out LimitReason reason)
    {
        if (rawLimitCache.TryGetValue(index, out var c)) { reason = c.reason; return c.limit; }
        int l = ComputeRawLimit(index, out reason);
        // Konačno je tek kad putanja postoji dovoljno daleko naprijed.
        if (index + Mathf.CeilToInt(Mathf.Max(curveLeadMeters, tunnelLeadMeters) / stepLength) + 2 < path.Count)
            rawLimitCache[index] = (l, reason);
        return l;
    }

    int ComputeRawLimit(int index, out LimitReason reason)
    {
        reason = LimitReason.None;

        int tLead = Mathf.CeilToInt(tunnelLeadMeters / stepLength);
        int tTrail = Mathf.CeilToInt(tunnelTrailMeters / stepLength);
        for (int j = Mathf.Max(0, index - tTrail); j <= index + tLead && j < path.Count; j++)
            if (path[j].inTunnel) { reason = LimitReason.Tunnel; return limitTunnel; }

        int cLead = Mathf.CeilToInt(curveLeadMeters / stepLength);
        int cTrail = Mathf.CeilToInt(curveTrailMeters / stepLength);
        for (int j = Mathf.Max(0, index - cTrail); j <= index + cLead && j + 1 < path.Count; j++)
            if (CurveTurn(j) != 0) { reason = LimitReason.Curve; return limitCurve; }

        return limitDefault;
    }

    // Ograničenje na mjestu (npr. auto igrača).
    public int GetSpeedLimitAt(Vector3 worldPos) => GetSpeedLimit(GetNearestPathIndex(worldPos));

    // +1 = putanja na koraku j skreće desno, -1 lijevo, 0 ravno.
    int CurveTurn(int j)
    {
        float d = Mathf.DeltaAngle(path[j].headingRad * Mathf.Rad2Deg, path[j + 1].headingRad * Mathf.Rad2Deg);
        return d > 0.01f ? 1 : d < -0.01f ? -1 : 0;
    }

    // Koliko koraka putanje unaprijed treba postojati da je ograničenje konačno.
    int SignLeadSteps => Mathf.CeilToInt((Mathf.Max(Mathf.Max(curveLeadMeters, tunnelLeadMeters), tunnelInfoMeters)
                                          + mergeGapMeters) / stepLength) + 4;

    // Ulaz u tunel (u smjeru putanje) na koraku j: j je prvi korak u tunelu.
    bool IsPortal(int j) => j > 0 && j < path.Count && path[j].inTunnel && !path[j - 1].inTunnel;

    // Duljina tunela koji počinje na koraku j (m).
    float TunnelLengthAt(int j)
    {
        float len = j * stepLength;
        foreach (var t in tunnels)
            if (len >= t.x - stepLength && len < t.y) return t.y - t.x;
        return 0f;
    }

    // Zaustavna crta prvog tunela čiji je ulaz u [from, to] (m po ruti). Za događaj "tunel zatvoren".
    public bool TryGetNextTunnelStopLine(float from, float to, out float stopLine)
    {
        stopLine = 0f;
        int a = Mathf.Max(1, Mathf.CeilToInt(from / stepLength));
        int b = Mathf.Min(path.Count - 1, Mathf.FloorToInt(to / stepLength));
        for (int j = a; j <= b; j++)
            if (IsPortal(j)) { stopLine = j * stepLength - tunnelStopLineMeters; return true; }
        return false;
    }

    // Znakovi na koraku i: na početku (autocesta), na svakoj promjeni ograničenja
    // (uz upozorenje na zavoj ili znak tunela) i ponovljeno svakih signRepeatMeters.
    // Znak stoji desno, iza ograde (po želji i lijevo na srednjem zidu - signsOnMedian).
    void AddSigns(GameObject chunk, int i)
    {
        HighwayPathPoint p = path[i];
        if (p.inTunnel || i < 1) return;   // u tunelu nema stupova
        if (signs == null) signs = new RoadSigns();
        Vector3 rightDir = new Vector3(Mathf.Cos(p.headingRad), 0f, -Mathf.Sin(p.headingRad));
        Quaternion signRot = Quaternion.Euler(0f, p.headingRad * Mathf.Rad2Deg, 0f);

        // Pred tunelom: ploča s duljinom tunela i "upali svjetla".
        int infoSteps = Mathf.RoundToInt(tunnelInfoMeters / stepLength);
        if (IsPortal(i + infoSteps))
        {
            float len = TunnelLengthAt(i + infoSteps);
            signs.CreateInfo(chunk.transform, p.pos + rightDir * signSideOffset, signRot, -0.05f,
                             $"TUNEL\n{Mathf.RoundToInt(len / 10f) * 10} m\n<size=70%>UPALI SVJETLA</size>");
            return;
        }

        // Zaustavna crta i semafor na ulazu u tunel (normalno zeleno; crveno = tunel zatvoren).
        int lineSteps = Mathf.RoundToInt(tunnelStopLineMeters / stepLength);
        if (IsPortal(i + lineSteps))
        {
            float lineDist = i * stepLength;
            TunnelSignal.Create(chunk.transform, p.pos, signRot, rightDir, signSideOffset - 1.6f,
                                medianWidth * 0.5f, medianHeight, roadHalfWidth, roadHeight, lineDist);
            return;
        }

        int limit = GetSpeedLimit(i, out LimitReason reason);
        int startIdx = spawnPathIndex + 6;   // ~30 m ispred auta na startu
        var extra = RoadSigns.Extra.None;
        bool place = false;

        if (i == startIdx)
        {
            place = true;
            extra = RoadSigns.Extra.Motorway;
        }
        else if (i > startIdx)
        {
            if (GetSpeedLimit(i - 1) != limit)
            {
                place = true;
                if (reason == LimitReason.Tunnel) extra = RoadSigns.Extra.Tunnel;
                else if (reason == LimitReason.Curve)
                {
                    int dir = 0;
                    for (int j = i; j + 1 < path.Count && dir == 0 && j < i + SignLeadSteps; j++) dir = CurveTurn(j);
                    extra = dir < 0 ? RoadSigns.Extra.CurveLeft : RoadSigns.Extra.CurveRight;
                }
            }
            else
            {
                int rep = Mathf.Max(20, Mathf.RoundToInt(signRepeatMeters / stepLength));
                if (i % rep == 0 && GetSpeedLimit(i - 10) == limit && GetSpeedLimit(i + 10) == limit)
                    place = true;
            }
        }
        if (!place) return;

        Vector3 right = rightDir;
        Quaternion rot = signRot;
        signs.Create(chunk.transform, p.pos + right * signSideOffset, rot, -0.05f, limit, extra);
        if (signsOnMedian)
            signs.Create(chunk.transform, p.pos, rot, medianHeight, limit, extra);
    }

    // Indeks koraka najbliži zadanoj svjetskoj poziciji (grubo + fino pretraživanje
    // cijele rute - ruta raste tijekom vožnje, pa se ne smije tražiti samo lokalno).
    public int GetNearestPathIndex(Vector3 worldPos)
    {
        if (path.Count == 0) return 0;
        worldPos = transform.InverseTransformPoint(worldPos);   // putanja je u lokalnom prostoru

        int best = 0;
        float bestDist = float.MaxValue;
        int stride = Mathf.Max(1, path.Count / 256); // ~256 uzoraka preko cijele rute
        for (int i = 0; i < path.Count; i += stride)
        {
            float d = FlatSqrDistance(path[i].pos, worldPos);
            if (d < bestDist) { bestDist = d; best = i; }
        }

        int from = Mathf.Max(0, best - stride);
        int to = Mathf.Min(path.Count - 1, best + stride);
        for (int i = from; i <= to; i++)
        {
            float d = FlatSqrDistance(path[i].pos, worldPos);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    // Položaj na ruti: prijeđeni put do točke (m, kao TrafficVehicle.Distance) i bočni
    // pomak od sredine ceste (m, + = desno u smjeru putanje, tj. trake 0 i 1).
    public bool TryGetRoutePosition(Vector3 worldPos, out float routeDistance, out float lateral)
    {
        routeDistance = 0f;
        lateral = 0f;
        if (path.Count < 2) return false;
        int idx = GetNearestPathIndex(worldPos);
        if (!TryGetPathPoint(idx, 0f, out Vector3 c, out float h)) return false;
        Vector3 d = worldPos - c;
        float along = d.x * Mathf.Sin(h) + d.z * Mathf.Cos(h);
        lateral = d.x * Mathf.Cos(h) - d.z * Mathf.Sin(h);
        routeDistance = Mathf.Max(0f, idx * stepLength + along);
        return true;
    }

    // Traka na zadanom bočnom pomaku (-1 = izvan ceste u smjeru vožnje / suprotni kolnik).
    public int LaneAtLateral(float lateral)
    {
        if (lateral <= 0f || lateral > roadHalfWidth + 0.5f)
            return lateral <= 0f && lateral >= -(roadHalfWidth + 0.5f)
                ? (Mathf.Abs(lateral) < medianWidth * 0.5f + LaneWidth ? 2 : 3)
                : -1;
        return lateral < medianWidth * 0.5f + LaneWidth ? 0 : 1;
    }

    static float FlatSqrDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    void Awake()
    {
        chunkSize = Mathf.Max(1, Mathf.RoundToInt(chunkLength / stepLength));
        // Izgled ceste ovisi o odabranom scenariju (seed + učestalost zavoja) - isti
        // scenarij uvijek daje istu cestu. Pejzaž (kuće, drveće) ovisi o indeksu koraka.
        var scenario = ScenarioCatalog.Current;
        RoadSeed = useScenarioSeed ? scenario.roadSeed : 0;
        if (useScenarioSeed && scenario.turnChance > 0f) turnChance = scenario.turnChance;
        rng = new System.Random(RoadSeed);

        // Fallback materijali za kuće ako nisu dodijeljeni u Inspectoru.
        if (houseWallMaterial == null) houseWallMaterial = concreteMaterial;
        if (houseRoofMaterial == null) houseRoofMaterial = roadMaterial;
        if (houseDoorMaterial == null) houseDoorMaterial = roadMaterial;
        if (houseWindowMaterial == null) houseWindowMaterial = roadMaterial;

        var start = new HighwayPathPoint();
        start.pos = new Vector3(10f, 0f, 10f);
        start.headingRad = 0f;
        start.inTunnel = false;
        path.Add(start);

        EnsurePath(0);

        // Auto ne smije stajati na samom početku ceste - inače su stražnji kotači iza
        // prvog segmenta, u praznini, i auto se prevrne čim krene.
        int spawnIdx = Mathf.Clamp(spawnPathIndex, 0, path.Count - 1);
        HighwayPathPoint spawnStep = path[spawnIdx];
        Vector3 right = new Vector3(Mathf.Cos(spawnStep.headingRad), 0f, -Mathf.Sin(spawnStep.headingRad));
        SpawnPoint = transform.TransformPoint(spawnStep.pos + right * spawnLaneOffset);
        SpawnHeading = spawnStep.headingRad + WorldYawRad;

        var wfc = GetComponent<WFCTileGenerator>();
        if (wfc != null)
            wfc.SetSpawnPoint(SpawnPoint);
    }

    void Update()
    {
        if (viewer == null) return;

        viewerIdx = FindNearest(viewerIdx, transform.InverseTransformPoint(viewer.position));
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
        int target = upToIndex + Mathf.RoundToInt(halfLength / stepLength) + chunkSize * 2
                     + (buildSigns ? SignLeadSteps : 0);   // znakovi trebaju putanju ~200 m dalje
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
            DestroyMeshes(key);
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
        // Za znakove: ograničenje ovisi o putanji do ~200 m unaprijed - čekaj da postoji.
        if (buildSigns && path.Count <= i1 + SignLeadSteps) return null;

        var road = new HighwayMeshBuilder();
        var shoulders = new HighwayMeshBuilder();
        var median = new HighwayMeshBuilder();
        var guard = new HighwayMeshBuilder();
        var lines = new HighwayMeshBuilder();
        var walls = new HighwayMeshBuilder();
        var slab = new HighwayMeshBuilder();
        var houseWalls = new HighwayMeshBuilder();
        var houseRoofs = new HighwayMeshBuilder();
        var houseDoors = new HighwayMeshBuilder();
        var houseWindows = new HighwayMeshBuilder();
        var ground = new HighwayMeshBuilder();

        var go = new GameObject("HighwayChunk_" + chunkIndex);
        go.transform.SetParent(transform, false);
        DestroyMeshes(chunkIndex);
        buildingMeshes = new List<Mesh>();
        chunkMeshes[chunkIndex] = buildingMeshes;

        for (int i = i0; i < i1; i++)
        {
            AddSegment(road, shoulders, median, guard, lines, walls, slab, ground, i);
            AddScenery(go, houseWalls, houseRoofs, houseDoors, houseWindows, i);
            AddBarrierColliders(go, i);
            if (buildSigns) AddSigns(go, i);
        }

        AttachMesh(go, "Ground", ground, grassMaterial, false);
        AttachMesh(go, "Road", road, roadMaterial, false);
        AttachMesh(go, "Shoulders", shoulders, concreteMaterial, false);
        // Medijana i ograde imaju i MeshCollider: jedna neprekinuta ploha po chunku, pa
        // auto glatko klizi uz zid (spojevi BoxCollidera su znali zakačiti auto i zaustaviti ga).
        AttachMesh(go, "Median", median, concreteMaterial, true);
        AttachMesh(go, "Guard", guard, concreteMaterial, true);
        AttachMesh(go, "Lines", lines, lineMaterial, false);
        AttachMesh(go, "TunnelWalls", walls, roadMaterial, false);
        AttachMesh(go, "TunnelSlab", slab, roadMaterial, false);
        AttachMesh(go, "HouseWalls", houseWalls, houseWallMaterial, false);
        AttachMesh(go, "HouseRoofs", houseRoofs, houseRoofMaterial, false);
        AttachMesh(go, "HouseDoors", houseDoors, houseDoorMaterial, false);
        AttachMesh(go, "HouseWindows", houseWindows, houseWindowMaterial, false);

        buildingMeshes = null;
        return go;
    }

    void DestroyMeshes(int chunkIndex)
    {
        if (!chunkMeshes.TryGetValue(chunkIndex, out var meshes)) return;
        foreach (var m in meshes)
            if (m != null) Destroy(m);
        chunkMeshes.Remove(chunkIndex);
    }

    void OnDestroy()
    {
        foreach (var key in new List<int>(chunkMeshes.Keys)) DestroyMeshes(key);
    }

    void AttachMesh(GameObject container, string name, HighwayMeshBuilder builder, Material material, bool withCollider)
    {
        Mesh mesh = builder.Build(name);
        if (mesh == null) return;
        buildingMeshes?.Add(mesh);

        var go = new GameObject(name);
        go.transform.SetParent(container.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        if (withCollider)
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    void AddSegment(HighwayMeshBuilder road, HighwayMeshBuilder shoulders, HighwayMeshBuilder median, HighwayMeshBuilder guard, HighwayMeshBuilder lines, HighwayMeshBuilder walls, HighwayMeshBuilder slab, HighwayMeshBuilder ground, int i)
    {
        HighwayPathPoint p0 = path[i];
        HighwayPathPoint p1 = path[i + 1];

        Vector3 r0 = new Vector3(Mathf.Cos(p0.headingRad), 0f, -Mathf.Sin(p0.headingRad));
        Vector3 r1 = new Vector3(Mathf.Cos(p1.headingRad), 0f, -Mathf.Sin(p1.headingRad));

        float h = roadHeight;
        float mw = medianWidth * 0.5f;

        // Asfalt (2+2 trake).
        AddStrip(road, p0, p1, r0, r1, -roadHalfWidth, roadHalfWidth, h, false);

        // Tlo (trava) iza ograda - bez njega svijet izvan ceste nema podlogu.
        float groundInner = guardrailOffset + guardrailThickness * 0.5f;
        AddStrip(ground, p0, p1, r0, r1, groundInner, grassWidth, -0.05f, false);
        AddStrip(ground, p0, p1, r0, r1, -grassWidth, -groundInner, -0.05f, false);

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

        // Rubne crte (pune) uz vanjski rub asfalta - vozač vidi gdje prestaje cesta.
        float edgeOffset = roadHalfWidth - 0.25f;
        AddLine(lines, p0, p1, r0, r1, edgeOffset, h + 0.02f);
        AddLine(lines, p0, p1, r0, r1, -edgeOffset, h + 0.02f);

        // Srednja crta između dvije trake u smjeru - isprekidana (10 m crta, 5 m razmak).
        float laneLineOffset = medianWidth * 0.5f + LaneWidth;
        if (i % 3 != 2)
        {
            AddLine(lines, p0, p1, r0, r1, laneLineOffset, h + 0.02f);
            AddLine(lines, p0, p1, r0, r1, -laneLineOffset, h + 0.02f);
        }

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

    // Fizičke prepreke (BoxCollider). Površina ceste je box (stabilno za kotače).
    // Medijana i ograde: glavni sudar je MeshCollider vidljivog zida (glatko klizanje);
    // ovi boxevi su rezerva protiv prolaska kroz zid pri velikoj brzini - poravnati s
    // tetivom segmenta (iste točke kao vidljivi zid) i uvučeni za barrierRecess, da se
    // u normalnom struganju uopće ne dodiruju.
    // (Prije su bili zakrenuti po smjeru p0 i produženi 1 m: u zavoju je početak svakog
    // boxa virio par cm prema cesti i auto se na njemu naglo zaustavljao.)
    void AddBarrierColliders(GameObject chunk, int i)
    {
        HighwayPathPoint p0 = path[i];
        HighwayPathPoint p1 = path[i + 1];

        Vector3 mid = (p0.pos + p1.pos) * 0.5f;
        float heading = p0.headingRad;
        float segLen = stepLength + 1f; // +1 preklapanje - bez pukotina

        // Površina ceste (asfalt + pločnik) kao BoxCollider. Tanki MeshCollider je znao
        // propustiti kotače i jitterati; box je stabilan i jeftin za WheelCollidere.
        float surfaceHalf = guardrailOffset + 0.5f;
        AddBarrierBox(chunk, mid, heading, new Vector3(surfaceHalf * 2f, 0.2f, segLen), 0f, roadHeight - 0.2f, "RoadSurface");

        Vector3 r0 = new Vector3(Mathf.Cos(p0.headingRad), 0f, -Mathf.Sin(p0.headingRad));
        Vector3 r1 = new Vector3(Mathf.Cos(p1.headingRad), 0f, -Mathf.Sin(p1.headingRad));
        float rc = Mathf.Max(0f, barrierRecess);
        AddBarrierSpan(chunk, p0, p1, r0, r1, 0f, Mathf.Max(0.1f, medianWidth - 2f * rc), medianHeight);
        AddBarrierSpan(chunk, p0, p1, r0, r1, guardrailOffset + rc, guardrailThickness, guardrailHeight);
        AddBarrierSpan(chunk, p0, p1, r0, r1, -(guardrailOffset + rc), guardrailThickness, guardrailHeight);
    }

    // Box od točke p0+r0*offset do p1+r1*offset (kao vidljivi zid), poravnat s tom tetivom.
    void AddBarrierSpan(GameObject chunk, HighwayPathPoint p0, HighwayPathPoint p1, Vector3 r0, Vector3 r1,
                        float offset, float width, float height, float yBottom = 0f, string goName = "Barrier")
    {
        Vector3 a = p0.pos + r0 * offset;
        Vector3 b = p1.pos + r1 * offset;
        Vector3 d = b - a;
        d.y = 0f;
        float len = d.magnitude;
        if (len < 0.001f) return;

        Vector3 pos = (a + b) * 0.5f;
        pos.y = yBottom + height * 0.5f;

        var go = new GameObject(goName);
        go.transform.SetParent(chunk.transform, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.LookRotation(d / len, Vector3.up);
        go.transform.localScale = new Vector3(width, height, len);
        go.AddComponent<BoxCollider>();
    }

    void AddBarrierBox(GameObject chunk, Vector3 mid, float headingRad, Vector3 size, float offset, float yBottom = 0f, string goName = "Barrier")
    {
        Vector3 r = new Vector3(Mathf.Cos(headingRad), 0f, -Mathf.Sin(headingRad));
        Vector3 pos = mid + r * offset;
        pos.y = yBottom + size.y * 0.5f; // donji rub boxa je na yBottom, inače centriran na y=0 -> pola ukopan

        // Lokalne koordinate (kao i meshevi ceste i zidova). Generator ne mora biti u
        // ishodištu svijeta - npr. objekt "World" u sceni je na (0.5, 0, 0.5); sa
        // svjetskim koordinatama collider je bio pola metra pored vidljivog zida.
        var go = new GameObject(goName);
        go.transform.SetParent(chunk.transform, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(0f, headingRad * Mathf.Rad2Deg, 0f);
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
    void AddScenery(GameObject chunk, HighwayMeshBuilder houseWalls, HighwayMeshBuilder houseRoofs, HighwayMeshBuilder houseDoors, HighwayMeshBuilder houseWindows, int i)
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
            BuildHouse(houseWalls, houseRoofs, houseDoors, houseWindows, pos, p.headingRad, dir, bits);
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

    // Kuća s dvostrešnim (zabatnim) krovom, vratima na pročelju i prozorima.
    // Pročelje (vrata + prozori) gleda prema cesti. Sve plohe se generiraju
    // s normalama okrenutim prema van, a kuća se malo varira po veličini
    // (deterministički) da ne izgledaju sve identično.
    void BuildHouse(HighwayMeshBuilder houseWalls, HighwayMeshBuilder houseRoofs, HighwayMeshBuilder houseDoors, HighwayMeshBuilder houseWindows, Vector3 pos, float headingRad, float dir, int bits)
    {
        Vector3 f = new Vector3(Mathf.Sin(headingRad), 0f, Mathf.Cos(headingRad));
        Vector3 front = new Vector3(Mathf.Cos(headingRad), 0f, -Mathf.Sin(headingRad)) * -dir;

        // Determinističke varijacije dimenzija kuće.
        float scale = 0.9f + ((bits >> 4) & 3) * 0.06f;            // 0.9 - 1.08
        float wallH = (2.3f + ((bits >> 6) & 2) * 0.2f) * scale;   // visina zidova
        float roofSlope = 0.55f + ((bits >> 8) & 1) * 0.08f;       // nagib krova (viši/niži)
        float hx = (3.2f + ((bits >> 10) & 2) * 0.4f) * scale;     // pola širine (uz cestu)
        float hz = (2.4f + ((bits >> 12) & 1) * 0.4f) * scale;     // pola dubine (od ceste)

        // Glavne točke tlocrta (y = 0).
        Vector3 fl = pos + f * (-hx) + front * hz;
        Vector3 fr = pos + f * ( hx) + front * hz;
        Vector3 bl = pos + f * (-hx) + front * (-hz);
        Vector3 br = pos + f * ( hx) + front * (-hz);

        // Vanjski zidovi - obod oko tlocrta, svaki s normalom prema van
        // (pročelje uvijek prema cesti, bez obzira na stranu na kojoj je kuća).
        WallFace(houseWalls, fl, fr, wallH, front);   // pročelje (prema cesti)
        WallFace(houseWalls, bl, br, wallH, -front);  // stražnja strana
        WallFace(houseWalls, bl, fl, wallH, -f);      // lijeva strana
        WallFace(houseWalls, br, fr, wallH, f);       // desna strana

        // Krov: dvostrešni s prevjesom. Sljeme ide uzduž ceste (duž f osi).
        float eave = 0.45f;                                        // prevjes krova preko zidova
        float ridgeH = wallH + (1.2f * roofSlope + 0.9f) * scale;  // visina sljemena
        float ex = hx + eave;
        float ez = hz + eave;

        // Rubovi prevjesa na visini vrha zida.
        Vector3 efl = pos + f * (-ex) + front * ez;   // prednji lijevi rub krova
        Vector3 efr = pos + f * ( ex) + front * ez;
        Vector3 ebl = pos + f * (-ex) + front * (-ez);
        Vector3 ebr = pos + f * ( ex) + front * (-ez);

        // Sljeme (greben) - vrh krova, u sredini (front = 0).
        Vector3 ridgeL = pos + f * (-ex);
        Vector3 ridgeR = pos + f * ( ex);

        // Dvije krovne ravnine (prednja i stražnja kosina).
        SlopeQuad(houseRoofs, efl, efr, ridgeR, ridgeL, wallH, ridgeH, front);
        SlopeQuad(houseRoofs, ebl, ebr, ridgeL, ridgeR, wallH, ridgeH, -front);

        // Zabatni trokuti na krajevima sljemena (uz cestu, uz bokove kuće).
        GableTri(houseRoofs, ridgeL, efl, ebl, wallH, ridgeH, -f);
        GableTri(houseRoofs, ridgeR, efr, ebr, wallH, ridgeH, f);

        // Soffit - vodoravna ravnina na visini vrha zida koja zatvara šupljinu
        // ispod prevjesa krova (da se odozdo kroz nju ne vidi nebo). Jedan
        // veliki kvad preko cijelog tlocrta prevjesa, normala prema dolje.
        float soffitY = wallH - 0.02f;
        SoffitQuad(houseRoofs, efl, efr, ebr, ebl, soffitY);

        // Vrata na pročelju (prema cesti), malo iznad tla.
        float doorW = 1.0f;
        float doorH = wallH - 0.2f;              // vrh vrata malo ispod vrha zida
        float doorLift = wallH * 0.06f;          // prag vrata
        Vector3 dCenter = pos + front * hz + Vector3.up * doorLift;
        PanelQuad(houseDoors, dCenter, f, doorW, doorH, front);

        // Prozori na pročelju - po jedan sa svake strane vrata.
        float winW = 1.1f;
        float winH = wallH * 0.38f;              // visina prozora razmjerna zidu
        float winLift = wallH * 0.48f;           // donji rub prozora
        float winX = hx * 0.52f;
        Vector3 wl = pos + f * (-winX) + front * hz + Vector3.up * winLift;
        Vector3 wr = pos + f * ( winX) + front * hz + Vector3.up * winLift;
        WindowQuad(houseWindows, wl, f, winW, winH, front);
        WindowQuad(houseWindows, wr, f, winW, winH, front);

        // Prozori na bočnim zidovima (lijevo/desno), po jedan svaki.
        Vector3 swl = pos + f * (-hx) + front * 0f + Vector3.up * winLift;
        Vector3 swr = pos + f * ( hx) + front * 0f + Vector3.up * winLift;
        WindowQuad(houseWindows, swl, front, winW * 0.9f, winH, -f);
        WindowQuad(houseWindows, swr, front, winW * 0.9f, winH, f);
    }

    // Okomiti zid kuće između dviju donjih točaka a,b do visine h,
    // s normalom okrenutom prema 'outward'.
    void WallFace(HighwayMeshBuilder b, Vector3 a, Vector3 c, float h, Vector3 outward)
    {
        Vector3 aT = new Vector3(a.x, h, a.z);
        Vector3 cT = new Vector3(c.x, h, c.z);
        b.Tri(a, aT, c, outward);
        b.Tri(aT, cT, c, outward);
    }

    // Krovna kosina (ravnina) od dva donja ruba prevjesa (a,b), preko sljemena
    // (c,d) - normala okrenuta prema van (front/up ili -front/up). 'front' je
    // vodoravni smjer kojim kosina "gleda" prema van.
    void SlopeQuad(HighwayMeshBuilder b, Vector3 aEave, Vector3 bEave, Vector3 cRidge, Vector3 dRidge, float wallH, float ridgeH, Vector3 front)
    {
        Vector3 a0 = new Vector3(aEave.x, wallH, aEave.z);
        Vector3 b0 = new Vector3(bEave.x, wallH, bEave.z);
        Vector3 c1 = new Vector3(cRidge.x, ridgeH, cRidge.z);
        Vector3 d1 = new Vector3(dRidge.x, ridgeH, dRidge.z);
        Vector3 outward = (front + Vector3.up).normalized;
        b.Tri(a0, b0, c1, outward);
        b.Tri(a0, c1, d1, outward);
    }

    // Trokut zabata (na kraju krova) između sljemena i dva ruba prevjesa.
    void GableTri(HighwayMeshBuilder b, Vector3 ridge, Vector3 aEave, Vector3 bEave, float wallH, float ridgeH, Vector3 outward)
    {
        Vector3 r = new Vector3(ridge.x, ridgeH, ridge.z);
        Vector3 a = new Vector3(aEave.x, wallH, aEave.z);
        Vector3 c = new Vector3(bEave.x, wallH, bEave.z);
        b.Tri(r, a, c, outward);
    }

    // Vodoravni kvadrat (soffit, strop prevjesa) na visini y - normala prema dolje.
    void SoffitQuad(HighwayMeshBuilder b, Vector3 a, Vector3 c, Vector3 d, Vector3 e, float y)
    {
        Vector3 A = new Vector3(a.x, y, a.z);
        Vector3 C = new Vector3(c.x, y, c.z);
        Vector3 D = new Vector3(d.x, y, d.z);
        Vector3 E = new Vector3(e.x, y, e.z);
        b.Tri(A, C, D, Vector3.down);
        b.Tri(A, D, E, Vector3.down);
    }

    // Okomiti pravokutnik (vrata/prozor/panel) na zidu kuće.
    // 'center' je donje-središte plohe na ravnini zida (y = dno), 'axis' je
    // vodoravna os širine, a 'outward' vanjska normala zida.
    // Ploha se lagano izdiže od zida (0.04) da ne z-fighta sa zidom.
    void PanelQuad(HighwayMeshBuilder b, Vector3 center, Vector3 axis, float w, float h, Vector3 outward)
    {
        float lift = 0.04f;
        Vector3 origin = center + outward * lift;
        Vector3 a = origin - axis * (w * 0.5f);
        Vector3 c = origin + axis * (w * 0.5f);
        Vector3 aT = a + Vector3.up * h;
        Vector3 cT = c + Vector3.up * h;
        b.Tri(a, aT, c, outward);
        b.Tri(aT, cT, c, outward);
    }

    // Prozor podijeljen na 2x2 panela (izgleda kao okvir s križem).
    // 'center' je donje-središte prozora na zidu, 'axis' vodoravna os širine.
    void WindowQuad(HighwayMeshBuilder b, Vector3 center, Vector3 axis, float w, float h, Vector3 outward)
    {
        float frame = 0.12f;
        float pw = (w - frame * 3f) * 0.5f;  // širina jednog panela
        float ph = (h - frame * 3f) * 0.5f;  // visina jednog panela
        float cx0 = -w * 0.5f + frame + pw * 0.5f;
        float cx1 =  w * 0.5f - frame - pw * 0.5f;
        float cy0 = frame + ph * 0.5f;
        float cy1 = h - frame - ph * 0.5f;

        for (int row = 0; row < 2; row++)
        {
            float cy = row == 0 ? cy0 : cy1;
            for (int col = 0; col < 2; col++)
            {
                float cx = col == 0 ? cx0 : cx1;
                Vector3 pane = center + axis * cx + Vector3.up * cy;
                PanelQuad(b, pane, axis, pw, ph, outward);
            }
        }
    }
}