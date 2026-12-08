using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Gustoća prometa - koristi ju scenarij (ScenarioManager) i može se mijenjati u hodu.
public enum TrafficLevel
{
    Off = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

// Upravitelj prometa: spawna AI vozila oko igrača na slobodna mjesta u trakama,
// uklanja ona koja izađu iz područja i održava zadanu gustoću. Odabir vozila i
// traka ide iz seeda scenarija; trenutak pojave ovisi o vožnji igrača, pa raspored
// prometa nije potpuno jednak u svakoj vožnji (kritični događaji jesu - vezani su uz put).
//
// Komponenta se postavlja sama na početku scene (Bootstrap) ako je u sceni
// prisutna autocesta i auto igrača - nije potrebno ručno povezivanje.
public class TrafficManager : MonoBehaviour
{
    [Header("Reference (postavlja Bootstrap)")]
    public HighwayGenerator highway;
    public Transform player;

    [Header("Gustoća")]
    public TrafficLevel level = TrafficLevel.Low;
    [Tooltip("Deterministički seed - isti seed = isti promet.")]
    public int seed = 20261;

    [Header("Spawn / despawn")]
    [Tooltip("Koliko ispred igrača se pojavljuju nova vozila (m).")]
    public Vector2 spawnAheadRange = new Vector2(350f, 390f);
    [Tooltip("Na početku scene (prvih par sekundi) vozila se mogu pojaviti i bliže - da cesta nije prazna.")]
    public Vector2 initialSpawnRange = new Vector2(60f, 390f);
    [Tooltip("Iza koje udaljenosti od igrača se vozilo uklanja (m).")]
    public float despawnRange = 450f;
    [Tooltip("Najmanji razmak između dva vozila u istoj traci (m).")]
    public float minSpacing = 32f;
    [Tooltip("Koliko vozila najviše nastane u jednom frameu (izbjegava štucanje).")]
    public int maxSpawnsPerFrame = 2;
    [Tooltip("Šansa da novo vozilo vozi u suprotnom smjeru (0-1).")]
    [Range(0f, 1f)]
    public float oncomingChance = 0.3f;

    [Header("Modeli")]
    [Tooltip("Tipovi vozila koji se pojavljuju - težine su u PickType().")]
    public bool spawnTrucks = true;
    [Tooltip("Zakret modela ako FBX nije orijentiran naprijed (+Z). 0 = kako je izvezeno.")]
    public float modelYawOffset = 0f;

    [Header("Svjetla noću")]
    [Tooltip("Sunce niže od ovoga (°) = vozila voze s upaljenim svjetlima.")]
    public float lightsOnSunElevation = 8f;
    [Tooltip("Jačina pravog svjetla (spot) ispred svakog vozila - osvjetljava cestu ispred njega.")]
    public float nightLightIntensity = 200f;
    public float nightLightRange = 50f;
    [Range(1f, 179f)] public float nightLightAngle = 75f;
    [Tooltip("Samo vozila bliže od ovoga (m) imaju pravo svjetlo (dalja samo svijetle).")]
    public float nightLightDistance = 300f;
    [Tooltip("Dodatno pojačanje sjaja prednjih/stražnjih svjetala noću (1 = koliko i danju na ekranu).")]
    public float nightGlowBoost = 1.5f;

    static readonly Color HeadlightEmission = new Color(1f, 0.93f, 0.7f) * 2f;
    static readonly Color TaillightEmission = new Color(0.8f, 0.05f, 0.05f) * 1.5f;
    static readonly Color BrakeLightEmission = new Color(1f, 0.06f, 0.04f) * 6f;
    Material brakeLightMaterial;
    TimeOfDay tod;
    float lastGlowScale = -1f;

    readonly List<TrafficVehicle> vehicles = new List<TrafficVehicle>();
    System.Random rng;
    Transform carRoot;
    TrafficCarFactory.Materials materials;
    Material[] bodyMaterials;
    int counter;

    public static TrafficManager Instance { get; private set; }

    [Header("Scenarij")]
    [Tooltip("Gustoću i seed prometa uzmi iz odabranog scenarija (ScenarioCatalog).")]
    public bool useScenarioSettings = true;

    void Awake()
    {
        Instance = this;
        if (useScenarioSettings)
        {
            var sc = ScenarioCatalog.Current;
            level = sc.traffic;
            seed = sc.trafficSeed;
        }
        rng = new System.Random(seed);

        carRoot = new GameObject("TrafficCars").transform;
        carRoot.SetParent(transform, false);

        BuildMaterials();
    }

    // Ako u sceni nema TrafficManager-a, postavi ga automatski - nakon SVAKOG učitavanja
    // scene (igra kreće iz glavnog izbornika, pa AfterSceneLoad sam ne bi bio dovoljan:
    // on se pokreće samo za prvu scenu).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Bootstrap();

    static void Bootstrap()
    {
        if (FindAnyObjectByType<TrafficManager>() != null) return;

        var highway = FindAnyObjectByType<HighwayGenerator>();
        var car = FindAnyObjectByType<CarController>();
        if (highway == null || car == null) return; // nije gameplay scena

        var go = new GameObject("TrafficSystem");
        var manager = go.AddComponent<TrafficManager>();
        manager.highway = highway;
        manager.player = car.transform;
    }

    public void SetLevel(TrafficLevel newLevel) => level = newLevel;

    public void SetSeed(int newSeed)
    {
        seed = newSeed;
        rng = new System.Random(seed);
    }

    public int VehicleCount => vehicles.Count;

    int TargetCount()
    {
        switch (level)
        {
            case TrafficLevel.Off: return 0;
            case TrafficLevel.Low: return 6;
            case TrafficLevel.Medium: return 14;
            case TrafficLevel.High: return 26;
            default: return 0;
        }
    }

    void Update()
    {
        if (highway == null || player == null) return;

        float playerDistance = PlayerDistance();

        // 1) Ukloni vozila koja su izašla iz područja ili s rute.
        for (int i = vehicles.Count - 1; i >= 0; i--)
        {
            if (!IsStillValid(vehicles[i], playerDistance))
                DestroyVehicleAt(i);
        }

        // 2) Dopuni do ciljane gustoće.
        int target = TargetCount();
        int spawned = 0;
        int attempts = 0;
        while (vehicles.Count < target && spawned < maxSpawnsPerFrame && attempts < 30)
        {
            attempts++;
            if (TrySpawnOne(playerDistance)) spawned++;
        }

        // 3) Ako je gustoća smanjena, ukloni višak (najdalja vozila, ne ona iz događaja).
        while (vehicles.Count > target)
        {
            int farthest = -1;
            float best = -1f;
            for (int i = 0; i < vehicles.Count; i++)
            {
                if (vehicles[i].EventControlled) continue;
                float d = Mathf.Abs(vehicles[i].Distance - playerDistance);
                if (d > best) { best = d; farthest = i; }
            }
            if (farthest < 0) break;
            DestroyVehicleAt(farthest);
        }

        // 4) Svjetla noću.
        UpdateNightLights(playerDistance);

        // 5) Igrač trubi vozilu ispred sebe - vozilo se makne.
        UpdatePlayerHorn();
    }

    // Noću TimeOfDay zatamni cijelu sliku (postExposure < 0), pa bi sjaj svjetala vozila
    // pao na ~1/8 i ne bi se vidjela. Zato se emisija (dijeljeni materijali) pojača za
    // isto toliko, a bliža vozila dobiju i pravo spot svjetlo koje osvjetljava cestu.
    void UpdateNightLights(float playerDistance)
    {
        if (tod == null) tod = FindAnyObjectByType<TimeOfDay>();
        bool dark = tod != null && tod.SunElevation < lightsOnSunElevation;
        float comp = tod != null && tod.PostExposure < 0f ? Mathf.Pow(2f, -tod.PostExposure) : 1f;

        float glow = dark ? comp * nightGlowBoost : 1f;
        if (Mathf.Abs(glow - lastGlowScale) > 0.01f)
        {
            lastGlowScale = glow;
            if (materials.headlight != null) materials.headlight.SetColor("_EmissionColor", HeadlightEmission * glow);
            if (materials.taillight != null) materials.taillight.SetColor("_EmissionColor", TaillightEmission * glow);
            if (brakeLightMaterial != null) brakeLightMaterial.SetColor("_EmissionColor", BrakeLightEmission * Mathf.Max(1f, comp));
        }

        for (int i = 0; i < vehicles.Count; i++)
        {
            var v = vehicles[i];
            if (v == null) continue;
            var l = v.GetComponentInChildren<Light>(true);
            if (l == null) continue;
            bool on = dark && Mathf.Abs(v.Distance - playerDistance) < nightLightDistance;
            if (l.enabled != on) l.enabled = on;
            if (!on) continue;
            l.intensity = nightLightIntensity * comp;
            l.range = nightLightRange;
            l.spotAngle = nightLightAngle;
        }
    }

    // Spot svjetlo na prednjem kraju vozila (ugašeno dok ne padne mrak).
    static void AddNightLight(TrafficVehicle vehicle, TrafficCarSpec spec)
    {
        var go = new GameObject("NightLight");
        go.transform.SetParent(vehicle.transform, false);
        go.transform.localPosition = new Vector3(0f, Mathf.Clamp(spec.height * 0.45f, 0.6f, 1.2f), spec.length * 0.5f + 0.05f);
        go.transform.localRotation = Quaternion.Euler(4.5f, 0f, 0f);
        var l = go.AddComponent<Light>();
        l.type = LightType.Spot;
        l.color = new Color(1f, 0.95f, 0.85f);
        l.innerSpotAngle = 30f;
        l.shadows = LightShadows.None;
        l.renderingLayerMask = 1;     // ne osvjetljava kabinu igrača (Cockpit.CabinRenderingLayer)
        l.enabled = false;
    }

    public float PlayerDistance()
    {
        float step = Mathf.Max(0.01f, highway.stepLength);
        return highway.GetNearestPathIndex(player.position) * step;
    }

    bool IsStillValid(TrafficVehicle v, float playerDistance)
    {
        if (v == null) return false;
        if (v.Distance < 10f) return false;                              // početak rute
        if (v.Distance > highway.PathLength - 40f) return false;          // kraj generirane rute
        if (Mathf.Abs(v.Distance - playerDistance) > despawnRange) return false;
        return true;
    }

    bool TrySpawnOne(float playerDistance)
    {
        bool oncoming = rng.NextDouble() < oncomingChance;
        TrafficVehicleType type = PickType();
        TrafficCarSpec spec = TrafficCarFactory.Spec(type);

        // Teretna vozila i kombiji voze vanjskom (desnom) trakom - kao u stvarnom prometu.
        bool slowLane = type == TrafficVehicleType.Truck || type == TrafficVehicleType.Van;
        int laneIndex = slowLane ? 1 : rng.Next(0, HighwayGenerator.LanesPerDirection);
        int lane = oncoming
            ? HighwayGenerator.LanesPerDirection + laneIndex
            : laneIndex;

        // Nova vozila nastaju daleko ispred (u magli / na rubu vidljivosti), da se ne vidi
        // kako "iskoče". Samo na početku scene smiju i bliže.
        Vector2 range = Time.timeSinceLevelLoad < 3f ? initialSpawnRange : spawnAheadRange;
        float min = Mathf.Max(10f, playerDistance + range.x);
        float max = playerDistance + range.y;
        if (max > highway.PathLength - 80f) return false;                 // još nema ceste

        float distance = min + (float)rng.NextDouble() * (max - min);

        // Ne smije se pojaviti preblizu drugom vozilu u istoj traci (razmak + duljine).
        if (!LaneFree(lane, distance, spec.length, minSpacing)) return false;
        // Ni u dijelu trake koji je rezerviran za kritični događaj.
        if (IsReserved(lane, distance)) return false;

        // Ni preblizu autu igrača (ako je ista traka).
        if (!oncoming && Mathf.Abs(distance - playerDistance) < minSpacing + spec.length * 0.5f)
            return false;

        float speed = Mathf.Lerp(SpeedRange(type).x, SpeedRange(type).y, (float)rng.NextDouble());
        if (oncoming) speed *= 0.95f; // suprotni smjer malo sporiji

        Material body = bodyMaterials[rng.Next(bodyMaterials.Length)];
        CreateVehicle(type, body, lane, distance, speed);
        return true;
    }

    TrafficVehicle CreateVehicle(TrafficVehicleType type, Material body, int lane, float distance, float speed)
    {
        counter++;
        var vehicle = TrafficCarFactory.Create(
            carRoot, $"{type}_{counter:000}", type, body, materials, modelYawOffset);
        vehicle.Init(highway, lane, distance, speed); // odmah ga postavi na traku
        vehicle.SetLightMaterials(materials.taillight, brakeLightMaterial);
        AddNightLight(vehicle, TrafficCarFactory.Spec(type));
        vehicles.Add(vehicle);
        return vehicle;
    }

    bool playerHornDown;

    void UpdatePlayerHorn()
    {
        bool horn = Time.timeScale > 0f && DriverInput.Horn;
        bool pressed = horn && !playerHornDown;
        playerHornDown = horn;
        if (!pressed || highway == null) return;
        if (!highway.TryGetRoutePosition(player.position, out float pDist, out float lat)) return;
        int lane = highway.LaneAtLateral(lat);
        if (lane != 0 && lane != 1) return;

        // Najbliže vozilo ispred u istoj traci, do 70 m.
        TrafficVehicle target = null;
        float best = 70f;
        foreach (var v in vehicles)
        {
            if (v == null || v.Lane != lane || v.Direction < 0) continue;
            float gap = v.Distance - v.Length * 0.5f - pDist - 2.3f;
            if (gap > -1f && gap < best) { best = gap; target = v; }
        }
        if (target == null) return;
        bool moved = target.YieldTo(lane == 0 ? 1 : 0, this);
        var sm = ScenarioManager.Active;
        if (sm != null && sm.Current == ScenarioManager.State.Driving)
            SessionLog.Event("truba_vozilu", player.GetComponent<CarController>() is CarController pc ? pc.SpeedKmh : 0f, sm.CurrentLimit, sm.DistanceMeters,
                $"vozilo={target.name}; razmak_m={best:0.0}; maknulo_se={(moved ? "da" : "ne")}".Replace(',', '.'));
    }

    // ------------------------------------------------------------------
    // API za kritične događaje (CriticalEventManager)
    // ------------------------------------------------------------------
    public IReadOnlyList<TrafficVehicle> Vehicles => vehicles;

    // Je li traka slobodna oko zadane udaljenosti (razmak + pola duljina oba vozila).
    public bool LaneFree(int lane, float distance, float length, float spacing, TrafficVehicle ignore = null)
    {
        for (int i = 0; i < vehicles.Count; i++)
        {
            var other = vehicles[i];
            if (other == null || other == ignore || other.Lane != lane) continue;
            float needed = spacing + (length + other.Length) * 0.5f;
            if (Mathf.Abs(other.Distance - distance) < needed) return false;
        }
        return true;
    }

    // Rezervirani dio trake: tu se ne pojavljuju nova vozila (npr. između igrača i
    // vozila iz događaja ili ispred prepreke).
    int reservedLane = -1;
    float reservedFrom, reservedTo;

    public void Reserve(int lane, float from, float to)
    {
        reservedLane = lane;
        reservedFrom = Mathf.Min(from, to);
        reservedTo = Mathf.Max(from, to);
    }

    public void ClearReservation() => reservedLane = -1;

    // Zatvoreni dio ceste u smjeru putanje (sve trake, npr. tunel zatvoren): bez novih vozila.
    public float blockForwardFrom = -1f, blockForwardTo = -1f;

    bool IsReserved(int lane, float distance) =>
        (lane == reservedLane && distance >= reservedFrom - 20f && distance <= reservedTo + 20f) ||
        (lane < HighwayGenerator.LanesPerDirection && blockForwardFrom >= 0f &&
         distance >= blockForwardFrom && distance <= blockForwardTo);

    // Vozilo za kritični događaj (osobni auto, ne kamion) na zadanom mjestu.
    // Vraća null ako je mjesto zauzeto ili ceste još nema.
    public TrafficVehicle SpawnEventVehicle(int lane, float distance, float speed)
    {
        if (highway == null || distance < 10f || distance > highway.PathLength - 80f) return null;
        double r = rng.NextDouble();
        TrafficVehicleType type = r < 0.35 ? TrafficVehicleType.Sedan
                                : r < 0.7 ? TrafficVehicleType.Hatchback : TrafficVehicleType.Suv;
        if (!LaneFree(lane, distance, TrafficCarFactory.Spec(type).length, minSpacing * 0.5f)) return null;
        var v = CreateVehicle(type, bodyMaterials[rng.Next(bodyMaterials.Length)], lane, distance, speed);
        v.EventControlled = true;
        return v;
    }

    // Isprazni dio trake (npr. ispred prepreke): vozila prijeđu u drugu traku istog
    // smjera ako ima mjesta; ona koja ne mogu, a daleko su od igrača, nestanu.
    public void ClearLane(int lane, float from, float to, float playerDistance)
    {
        int other = lane < LanesPerDirectionSafe ? (lane == 0 ? 1 : 0) : (lane == 2 ? 3 : 2);
        for (int i = vehicles.Count - 1; i >= 0; i--)
        {
            var v = vehicles[i];
            if (v == null || v.Lane != lane || v.EventControlled) continue;
            if (v.Distance < from || v.Distance > to) continue;
            if (LaneFree(other, v.Distance, v.Length, minSpacing * 0.6f, v)) v.ChangeLane(other, 3f);
            else if (Mathf.Abs(v.Distance - playerDistance) > 160f) DestroyVehicleAt(i);
        }
    }

    static int LanesPerDirectionSafe => HighwayGenerator.LanesPerDirection;

    // Tip vozila po težinama: najviše osobnih auta, kamiona najmanje.
    TrafficVehicleType PickType()
    {
        double r = rng.NextDouble();
        if (r < 0.28) return TrafficVehicleType.Hatchback;
        if (r < 0.62) return TrafficVehicleType.Sedan;
        if (r < 0.80) return TrafficVehicleType.Suv;
        if (r < 0.92) return TrafficVehicleType.Van;
        return spawnTrucks ? TrafficVehicleType.Truck : TrafficVehicleType.Sedan;
    }

    // Brzine po tipu vozila (m/s).
    static Vector2 SpeedRange(TrafficVehicleType type)
    {
        switch (type)
        {
            case TrafficVehicleType.Truck: return new Vector2(19f, 23f);   // 68-83 km/h
            case TrafficVehicleType.Van: return new Vector2(24f, 29f);     // 86-104 km/h
            case TrafficVehicleType.Suv: return new Vector2(26f, 32f);     // 94-115 km/h
            default: return new Vector2(27f, 33f);                          // 97-119 km/h
        }
    }

    void DestroyVehicleAt(int index)
    {
        var v = vehicles[index];
        vehicles.RemoveAt(index);
        if (v != null) Destroy(v.gameObject);
    }

    // Materijali se stvaraju jednom i dijele - nema alokacije po vozilu.
    void BuildMaterials()
    {
        materials.wheel = Lit(new Color(0.07f, 0.07f, 0.08f));
        materials.hub = Lit(new Color(0.62f, 0.63f, 0.65f));
        materials.glass = Lit(new Color(0.16f, 0.20f, 0.26f));
        materials.chassis = Lit(new Color(0.13f, 0.13f, 0.14f));
        materials.cargo = Lit(new Color(0.86f, 0.87f, 0.88f));
        materials.plate = Lit(new Color(0.92f, 0.92f, 0.90f));
        materials.headlight = Lit(new Color(1f, 0.97f, 0.85f), HeadlightEmission);
        materials.taillight = Lit(new Color(0.65f, 0.05f, 0.05f), TaillightEmission);
        brakeLightMaterial = Lit(new Color(0.9f, 0.08f, 0.06f), BrakeLightEmission);

        var palette = new[]
        {
            new Color(0.72f, 0.72f, 0.74f),  // srebrna
            new Color(0.10f, 0.12f, 0.16f),  // tamna
            new Color(0.55f, 0.10f, 0.10f),  // crvena
            new Color(0.12f, 0.20f, 0.42f),  // plava
            new Color(0.80f, 0.80f, 0.78f),  // bijela
            new Color(0.25f, 0.30f, 0.25f),  // zelena
        };
        bodyMaterials = new Material[palette.Length];
        for (int i = 0; i < palette.Length; i++)
            bodyMaterials[i] = Lit(palette[i]);
    }

    static Material Lit(Color color, Color? emission = null)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var mat = new Material(shader) { color = color };
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
        }
        return mat;
    }

    void OnDestroy()
    {
        // Materijali su runtime instancе - počisti ih sa sobom.
        if (bodyMaterials != null)
            foreach (var m in bodyMaterials)
                if (m != null) Destroy(m);
        if (materials.wheel != null) Destroy(materials.wheel);
        if (materials.hub != null) Destroy(materials.hub);
        if (materials.chassis != null) Destroy(materials.chassis);
        if (materials.cargo != null) Destroy(materials.cargo);
        if (materials.plate != null) Destroy(materials.plate);
        if (materials.glass != null) Destroy(materials.glass);
        if (materials.headlight != null) Destroy(materials.headlight);
        if (materials.taillight != null) Destroy(materials.taillight);
        if (brakeLightMaterial != null) Destroy(brakeLightMaterial);
        if (Instance == this) Instance = null;
    }
}
