using System.Collections.Generic;
using UnityEngine;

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

    [Header("Brzine (m/s)")]
    public Vector2 sameDirectionSpeed = new Vector2(25f, 33f);   // 90-119 km/h
    public Vector2 oncomingSpeed = new Vector2(24f, 31f);

    [Header("Modeli")]
    public float carLength = 4.5f;
    public float carWidth = 1.8f;
    public float carHeight = 1.5f;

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

    // Ako u sceni nema TrafficManager-a, postavi ga automatski.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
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
        int lane = oncoming
            ? HighwayGenerator.LanesPerDirection + rng.Next(0, HighwayGenerator.LanesPerDirection)
            : rng.Next(0, HighwayGenerator.LanesPerDirection);

        float min = Mathf.Max(10f, playerDistance + spawnAheadRange.x);
        float max = playerDistance + spawnAheadRange.y;
        if (max > highway.PathLength - 80f) return false;                 // još nema ceste

        float distance = min + (float)rng.NextDouble() * (max - min);

        // Ne smije se pojaviti preblizu drugom vozilu u istoj traci.
        for (int i = 0; i < vehicles.Count; i++)
        {
            var other = vehicles[i];
            if (other == null || other.Lane != lane) continue;
            if (Mathf.Abs(other.Distance - distance) < minSpacing) return false;
        }

        // Ni preblizu autu igrača (ako je ista traka).
        if (lane < HighwayGenerator.LanesPerDirection && Mathf.Abs(distance - playerDistance) < minSpacing)
            return false;

        Vector2 speedRange = oncoming ? oncomingSpeed : sameDirectionSpeed;
        float speed = Mathf.Lerp(speedRange.x, speedRange.y, (float)rng.NextDouble());

        Material body = bodyMaterials[rng.Next(bodyMaterials.Length)];
        counter++;
        var vehicle = TrafficCarFactory.Create(
            carRoot, $"TrafficCar_{counter:000}", body, materials, carLength, carWidth, carHeight);
        vehicle.transform.position = new Vector3(0f, -1000f, 0f); // sakrij dok se ne postavi
        vehicle.Init(highway, lane, distance, speed);
        vehicles.Add(vehicle);
        return true;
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
        materials.wheel = Lit(new Color(0.08f, 0.08f, 0.09f));
        materials.glass = Lit(new Color(0.18f, 0.22f, 0.28f));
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
        if (materials.glass != null) Destroy(materials.glass);
        if (materials.headlight != null) Destroy(materials.headlight);
        if (materials.taillight != null) Destroy(materials.taillight);
    }
}
