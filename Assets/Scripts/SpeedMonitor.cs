using UnityEngine;

// Prati brzinu auta igrača u odnosu na ograničenje na cesti (HighwayGenerator) i broji
// prekršaje. Dodaje ga ScenarioManager; radi samo dok traje vožnja (State.Driving).
//
// Prekršaj = brzina > ograničenje + tolerancija, neprekidno barem minDuration sekundi.
// Kad se ograničenje SMANJI (znak), vozač ima gracePeriod sekundi da uspori - kao da
// je kočio prije znaka. Svaki prekršaj se upisuje u dnevnik vožnje (SessionLog):
// prekoracenje_pocetak (kad je prešao granicu) i prekoracenje_kraj (trajanje, najveće
// prekoračenje, prijeđeni put).
public class SpeedMonitor : MonoBehaviour
{
    [Tooltip("Dopušteno prekoračenje (km/h) prije nego što se broji prekršaj.")]
    public float toleranceKmh = 3f;
    [Tooltip("Koliko dugo (s) brzina mora biti iznad granice da se računa kao prekršaj.")]
    public float minDuration = 1f;
    [Tooltip("Vrijeme (s) za usporavanje nakon znaka koji smanjuje ograničenje.")]
    public float gracePeriod = 3f;

    public int CurrentLimit { get; private set; }
    public bool IsOver { get; private set; }          // trenutno iznad ograničenja (+ tolerancija)
    public int Violations { get; private set; }
    public float SecondsOverLimit { get; private set; }
    public float MaxExcessKmh { get; private set; }

    CarController car;
    HighwayGenerator highway;
    ScenarioManager scenario;
    float graceUntil;

    // Trenutni (mogući) prekršaj.
    bool tracking, counted;
    float trackStart, trackStartDistance, trackMaxExcess;
    long trackStartMs;

    public void Init(CarController car, ScenarioManager scenario)
    {
        this.car = car;
        this.scenario = scenario;
        highway = FindAnyObjectByType<HighwayGenerator>();
        CurrentLimit = highway != null ? highway.GetSpeedLimitAt(car.transform.position) : 0;
    }

    void Update()
    {
        if (car == null || highway == null) return;

        int limit = highway.GetSpeedLimitAt(car.transform.position);
        if (limit != CurrentLimit)
        {
            if (CurrentLimit > 0 && limit < CurrentLimit) graceUntil = Time.time + gracePeriod;
            if (scenario != null && scenario.Current == ScenarioManager.State.Driving)
                SessionLog.Event("ogranicenje", car.SpeedKmh, limit, scenario.DistanceMeters, $"prije={CurrentLimit}");
            CurrentLimit = limit;
        }

        float speed = car.SpeedKmh;
        float excess = speed - CurrentLimit;
        IsOver = CurrentLimit > 0 && excess > toleranceKmh;

        bool driving = scenario != null && scenario.Current == ScenarioManager.State.Driving;
        bool counts = driving && IsOver && Time.time >= graceUntil;

        if (counts)
        {
            if (!tracking)
            {
                tracking = true;
                counted = false;
                trackStart = Time.time;
                trackStartMs = SessionLog.ElapsedMs;
                trackStartDistance = scenario.DistanceMeters;
                trackMaxExcess = 0f;
            }
            trackMaxExcess = Mathf.Max(trackMaxExcess, excess);

            if (!counted && Time.time - trackStart >= minDuration)
            {
                counted = true;
                Violations++;
                SessionLog.Event("prekoracenje_pocetak", speed, CurrentLimit, trackStartDistance,
                                 $"pocetak_t_ms={trackStartMs}");
                Debug.Log($"[Brzina] prekršaj #{Violations}: {speed:F0} km/h na ograničenju {CurrentLimit}");
            }
            if (counted)
            {
                SecondsOverLimit += Time.deltaTime;
                MaxExcessKmh = Mathf.Max(MaxExcessKmh, excess);
            }
        }
        else if (tracking)
        {
            EndTracking(speed);
        }
    }

    void EndTracking(float speed)
    {
        if (counted)
        {
            float duration = Time.time - trackStart;
            float dist = scenario != null ? scenario.DistanceMeters - trackStartDistance : 0f;
            SessionLog.Event("prekoracenje_kraj", speed, CurrentLimit, scenario != null ? scenario.DistanceMeters : 0f,
                $"trajanje_s={duration:0.0}; najvece_prekoracenje_kmh={trackMaxExcess:0.0}; put_m={dist:0}"
                    .Replace(',', '.'));
        }
        tracking = false;
        counted = false;
    }

    // Kraj vožnje: zatvori otvoreni prekršaj.
    public void Flush()
    {
        if (tracking && car != null) EndTracking(car.SpeedKmh);
    }
}
