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
// uklanja ona koja izađu iz područja i održava zadanu gustoću. Sve je
// deterministički (seed), pa isti scenarij izgleda jednako svaki put.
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
    public Vector2 spawnAheadRange = new Vector2(90f, 340f);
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

    readonly List<TrafficVehicle> vehicles = new List<TrafficVehicle>();
    System.Random rng;
    Transform carRoot;
    TrafficCarFactory.Materials materials;
    Material[] bodyMaterials;
    int counter;

    void Awake()
    {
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

        // 3) Ako je gustoća smanjena, ukloni višak (najdalja vozila).
        while (vehicles.Count > target)
        {
            int farthest = 0;
            float best = -1f;
            for (int i = 0; i < vehicles.Count; i++)
            {
                float d = Mathf.Abs(vehicles[i].Distance - playerDistance);
                if (d > best) { best = d; farthest = i; }
            }
            DestroyVehicleAt(farthest);
        }
    }

    float PlayerDistance()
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

        float min = Mathf.Max(10f, playerDistance + spawnAheadRange.x);
        float max = playerDistance + spawnAheadRange.y;
        if (max > highway.PathLength - 80f) return false;                 // još nema ceste

        float distance = min + (float)rng.NextDouble() * (max - min);

        // Ne smije se pojaviti preblizu drugom vozilu u istoj traci (razmak + duljine).
        for (int i = 0; i < vehicles.Count; i++)
        {
            var other = vehicles[i];
            if (other == null || other.Lane != lane) continue;
            float needed = minSpacing + (spec.length + other.Length) * 0.5f;
            if (Mathf.Abs(other.Distance - distance) < needed) return false;
        }

        // Ni preblizu autu igrača (ako je ista traka).
        if (!oncoming && Mathf.Abs(distance - playerDistance) < minSpacing + spec.length * 0.5f)
            return false;

        float speed = Mathf.Lerp(SpeedRange(type).x, SpeedRange(type).y, (float)rng.NextDouble());
        if (oncoming) speed *= 0.95f; // suprotni smjer malo sporiji

        Material body = bodyMaterials[rng.Next(bodyMaterials.Length)];
        counter++;
        var vehicle = TrafficCarFactory.Create(
            carRoot, $"{type}_{counter:000}", type, body, materials, modelYawOffset);
        vehicle.Init(highway, lane, distance, speed); // odmah ga postavi na traku
        vehicles.Add(vehicle);
        return true;
    }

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
        materials.headlight = Lit(new Color(1f, 0.97f, 0.85f), new Color(1f, 0.93f, 0.7f) * 2f);
        materials.taillight = Lit(new Color(0.65f, 0.05f, 0.05f), new Color(0.8f, 0.05f, 0.05f) * 1.5f);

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
    }
}
