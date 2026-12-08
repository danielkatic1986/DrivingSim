using UnityEngine;

// Vozilo kojim upravlja računalo: vozi svoju traku autoceste, drži zadanu
// brzinu, usporava i zaustavlja se iza vozila ispred te nastavlja kad se put
// oslobodi. Gibanje je kinematičko (Rigidbody.isKinematic) - stabilno i jeftino
// za veći broj vozila, a sudari s autom igrača i dalje djeluju.
//
// "distance" = prijeđeni put po ruti (m, isti sustav kao HighwayGenerator API).
public class TrafficVehicle : MonoBehaviour
{
    [Header("Vožnja")]
    [Tooltip("Željena (slobodna) brzina u m/s - određuje ju TrafficManager pri spawnu.")]
    public float desiredSpeed = 27f;
    [Tooltip("Najveće ubrzanje (m/s^2).")]
    public float maxAccel = 2.5f;
    [Tooltip("Najveće kočenje (m/s^2).")]
    public float maxBrake = 6f;
    [Tooltip("Kočenje u nuždi kad je vozilo ispred preblizu (m/s^2).")]
    public float emergencyBrake = 9f;

    [Header("Praćenje vozila ispred")]
    [Tooltip("Duljina senzora ispred vozila (m). Mora biti veća od razmaka koji vozilo treba pri najvećoj brzini.")]
    public float sensorLength = 80f;
    [Tooltip("Minimalni razmak do vozila ispred kad oba stoje (m).")]
    public float safeDistance = 6f;
    [Tooltip("Vremenski razmak do vozila ispred (s) - razmak raste s brzinom.")]
    public float timeGap = 1.4f;

    [Header("Sudari")]
    [Tooltip("Koliko dugo nakon sudara fizika preuzima vozilo (s) prije nego se vrati u traku.")]
    public float stunDuration = 1.2f;

    // Geometrija (postavlja TrafficCarFactory) - za senzor i razmake.
    float length = 4.5f;
    float width = 1.8f;

    HighwayGenerator highway;
    Rigidbody rb;
    int lane;
    float distance;   // prijeđeni put po ruti (m)
    float speed;      // trenutna brzina (m/s)
    int direction;    // +1 = smjer putanje, -1 = suprotni smjer

    public int Lane => lane;
    public float Distance => distance;
    public float Length => length;
    public float Speed => speed;
    public float SpeedKmh => speed * 3.6f;
    public int Direction => direction;

    // ------------------------------------------------------------------
    // Upravljanje iz kritičnih događaja (CriticalEventManager)
    // ------------------------------------------------------------------
    // Vozilo je trenutno dio kritičnog događaja (TrafficManager ga ne uklanja zbog gustoće).
    public bool EventControlled { get; set; }

    bool scripted;
    float scriptedSpeed, scriptedRate;

    // Zadana brzina (m/s) umjesto slobodne; rate = usporavanje/ubrzanje (m/s^2).
    // Senzor i dalje vrijedi - vozilo neće udariti u vozilo ispred sebe.
    public void ScriptSpeed(float targetSpeed, float rate)
    {
        scripted = true;
        scriptedSpeed = Mathf.Max(0f, targetSpeed);
        scriptedRate = Mathf.Max(0.1f, rate);
    }

    public void ClearScript() => scripted = false;
    public bool IsScripted => scripted;

    // Promjena trake: vozilo prijeđe u novu traku (istog smjera) kroz zadano vrijeme.
    int laneFrom = -1;
    float laneChangeT = 1f, laneChangeDuration = 1f;
    public bool ChangingLane => laneFrom >= 0;

    public void ChangeLane(int newLane, float seconds)
    {
        if (highway == null || newLane == lane) return;
        if (highway.GetLaneDirection(newLane) != direction) return;
        laneFrom = lane;
        lane = newLane;               // spacing i spawn odmah računaju s novom trakom
        laneChangeT = 0f;
        laneChangeDuration = Mathf.Max(0.5f, seconds);
    }

    // ------------------------------------------------------------------
    // Truba
    // ------------------------------------------------------------------
    bool sensorSeesPlayer;
    float nextHornAllowed, hornUntil, nextYieldAllowed;
    AudioSource hornSource;

    // Vozilo zatrubi (3D zvuk iz vozila) i to se zapiše u dnevnik vožnje.
    public void Honk(float seconds, string reason)
    {
        nextHornAllowed = Time.time + 6f;
        if (hornSource == null)
        {
            hornSource = gameObject.AddComponent<AudioSource>();
            hornSource.clip = HornSound.Clip;
            hornSource.loop = true;
            hornSource.playOnAwake = false;
            hornSource.spatialBlend = 1f;
            hornSource.rolloffMode = AudioRolloffMode.Logarithmic;
            hornSource.minDistance = 6f;
            hornSource.maxDistance = 200f;
            hornSource.volume = 0.8f;
            hornSource.pitch = 0.85f + 0.3f * Mathf.Abs(Mathf.Sin(GetInstanceID() * 12.9898f));   // svako vozilo svoj ton
        }
        hornUntil = Time.time + seconds;
        if (!hornSource.isPlaying) hornSource.Play();

        var sm = ScenarioManager.Active;
        if (sm != null && sm.Current == ScenarioManager.State.Driving)
            SessionLog.Event("truba_vozila", FindAnyObjectByType<CarController>() is CarController pc ? pc.SpeedKmh : 0f, sm.CurrentLimit, sm.DistanceMeters,
                $"vozilo={name}; razlog={reason}; brzina_vozila_kmh={SpeedKmh:0}".Replace(',', '.'));
    }

    // Igrač trubi iza vozila: vozilo se makne u drugu traku (ako ima mjesta). Vraća true ako je.
    public bool YieldTo(int otherLane, TrafficManager manager)
    {
        if (Time.time < nextYieldAllowed || EventControlled || ChangingLane || IsStunned) return false;
        nextYieldAllowed = Time.time + 8f;
        if (manager.LaneFree(otherLane, distance, length, 18f, this))
        {
            ChangeLane(otherLane, 3f);
            return true;
        }
        desiredSpeed = Mathf.Min(desiredSpeed + 3f, 36f);   // nema mjesta - malo ubrza
        return false;
    }

    // Zaustavna crta za sva vozila u smjeru putanje (m po ruti; -1 = nema). Postavlja je
    // kritični događaj "tunel zatvoren"; StopLineVersion++ kad se promijeni.
    public static float StopLine = -1f;
    public static int StopLineVersion;
    int seenStopVersion = -1;
    bool ignoreStop;

    // Kotači (držači iz TrafficCarFactory) - okreću se prema brzini.
    Transform[] wheels;
    float wheelRadius = 0.32f, wheelAngle;

    public void SetWheels(Transform[] spinHolders, float radius)
    {
        wheels = spinHolders;
        wheelRadius = Mathf.Max(0.1f, radius);
    }

    void Update()
    {
        if (hornSource != null && hornSource.isPlaying && Time.time >= hornUntil) hornSource.Stop();
        if (wheels == null) return;
        wheelAngle = Mathf.Repeat(wheelAngle + speed / wheelRadius * Mathf.Rad2Deg * Time.deltaTime, 360f);
        var rot = Quaternion.Euler(wheelAngle, 0f, 0f);
        for (int i = 0; i < wheels.Length; i++)
            if (wheels[i] != null) wheels[i].localRotation = rot;
    }

    // Stop svjetla: stražnja svjetla jače svijetle kad vozilo jače koči.
    Renderer[] tailRenderers;
    Material tailMat, brakeMat;
    bool brakeLightsOn;
    float lastSpeed;

    public void SetLightMaterials(Material taillight, Material brakeLight)
    {
        tailMat = taillight;
        brakeMat = brakeLight;
        var list = new System.Collections.Generic.List<Renderer>();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m == taillight) { list.Add(r); break; }
        tailRenderers = list.ToArray();
    }

    void SetBrakeLights(bool on)
    {
        if (on == brakeLightsOn || tailRenderers == null || brakeMat == null) return;
        brakeLightsOn = on;
        Material from = on ? tailMat : brakeMat;
        Material to = on ? brakeMat : tailMat;
        foreach (var r in tailRenderers)
        {
            if (r == null) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] == from) mats[i] = to;
            r.sharedMaterials = mats;
        }
    }

    static readonly RaycastHit[] Hits = new RaycastHit[16];

    public void Configure(float carLength, float carWidth)
    {
        length = carLength;
        width = carWidth;
    }

    // Postavlja vozilo na rutu i pušta ga u vožnju.
    public void Init(HighwayGenerator highwayGenerator, int laneIndex, float startDistance, float targetSpeed)
    {
        highway = highwayGenerator;
        rb = GetComponent<Rigidbody>();
        lane = laneIndex;
        distance = startDistance;
        desiredSpeed = targetSpeed;
        direction = highway.GetLaneDirection(lane);
        speed = targetSpeed;

        if (rb == null) rb = GetComponent<Rigidbody>();
        ApplyPose();
    }

    // Pomakni vozilo na željenu poziciju na ruti (nakon spawna ili teleporta).
    void ApplyPose()
    {
        if (highway == null) return;
        if (!highway.TryGetLanePointByDistance(distance, lane, out Vector3 pos, out float heading))
            return;

        float yaw = heading * Mathf.Rad2Deg + (direction < 0 ? 180f : 0f);
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

        transform.SetPositionAndRotation(pos, rot);
        if (rb != null)
        {
            rb.position = pos;
            rb.rotation = rot;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
    }

    void FixedUpdate()
    {
        if (highway == null || rb == null) return;

        float dt = Time.fixedDeltaTime;

        // Nakon sudara fizika preuzima vozilo (gurne ga, zavrti) - ne diramo je dok
        // ne prođe stunDuration, a zatim se vozilo samo vrati u svoju traku.
        if (IsStunned)
        {
            speed = Mathf.MoveTowards(speed, 0f, maxBrake * dt);
            return;
        }

        lastSpeed = speed;
        UpdateSpeed(dt);
        distance += speed * direction * dt;
        // Stop svjetla: usporavanje jače od ~1.5 m/s^2 ili stajanje.
        SetBrakeLights((lastSpeed - speed) / dt > 1.5f || (speed < 0.5f && lastSpeed < 0.5f));

        if (!highway.TryGetLanePointByDistance(distance, lane, out Vector3 target, out float heading))
            return;

        // Promjena trake: cilj se glatko pomiče iz stare u novu traku.
        float laneYaw = 0f;
        if (laneFrom >= 0)
        {
            laneChangeT += dt / laneChangeDuration;
            if (laneChangeT >= 1f) laneFrom = -1;
            else if (highway.TryGetLanePointByDistance(distance, laneFrom, out Vector3 fromPos, out _))
            {
                float u = Mathf.SmoothStep(0f, 1f, laneChangeT);
                target = Vector3.Lerp(fromPos, target, u);
                // Nos vozila malo okrenut prema novoj traci (bočna brzina / brzina naprijed).
                float lateralRate = (highway.GetLaneOffset(lane) - highway.GetLaneOffset(laneFrom))
                                    / laneChangeDuration * 1.5f * Mathf.Sin(Mathf.PI * laneChangeT);
                laneYaw = Mathf.Atan2(lateralRate * direction, Mathf.Max(5f, speed)) * Mathf.Rad2Deg;
            }
        }

        // Referentni sustav trake u smjeru vožnje.
        Vector3 laneDir = new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading)) * direction;
        Vector3 laneRight = new Vector3(Mathf.Cos(heading), 0f, -Mathf.Sin(heading));

        // Koliko smo odmaknuti od točke trake -> bočna i uzdužna korekcija.
        Vector3 error = rb.position - target;
        error.y = 0f;
        float lateral = Vector3.Dot(error, laneRight);
        float longitudinal = Vector3.Dot(error, laneDir);

        Vector3 velocity = laneDir * speed
                         + laneRight * Mathf.Clamp(-lateral * 2f, -6f, 6f)
                         + laneDir * Mathf.Clamp(-longitudinal * 2f, -8f, 8f);
        rb.linearVelocity = new Vector3(velocity.x, 0f, velocity.z);

        // Skretanje prema smjeru trake (Y os je jedina koja smije rotirati).
        float targetYaw = heading * Mathf.Rad2Deg + (direction < 0 ? 180f : 0f) + laneYaw;
        float yawError = Mathf.DeltaAngle(rb.rotation.eulerAngles.y, targetYaw);
        float yawRate = Mathf.Clamp(yawError * 2f, -120f, 120f);
        rb.angularVelocity = new Vector3(0f, yawRate * Mathf.Deg2Rad, 0f);
    }

    // Sudar (s igračem ili drugim vozilom) - vozilo na kratko prepuštamo fizici.
    void OnCollisionEnter(Collision collision)
    {
        if (collision.relativeVelocity.magnitude < 2.5f) return;
        stunUntil = Time.time + stunDuration;
        speed *= 0.5f;
    }

    public bool IsStunned => Time.time < stunUntil;
    float stunUntil;

    // Brzina: teži slobodnoj brzini, ali koči ako je vozilo ispred preblizu.
    void UpdateSpeed(float dt)
    {
        float baseSpeed = scripted ? scriptedSpeed : desiredSpeed;
        float targetSpeed = baseSpeed;
        float rate = -1f;

        float gap = SensorGap();
        if (gap < float.MaxValue)
        {
            float freeGap = Mathf.Max(0f, gap - length * 0.5f);      // razmak od nosa auta
            float required = safeDistance + speed * timeGap;         // potreban razmak pri trenutnoj brzini

            // Na "required" razmaku brzina pada na 0; u zadnjih 10 m se glatko gasi.
            float t = Mathf.Clamp01((freeGap - required) / 10f);
            targetSpeed = baseSpeed * t;
            // Preblizu (npr. vozilo ispred naglo zakočilo) - kočenje u nuždi.
            if (freeGap < required * 0.6f)
            {
                rate = emergencyBrake;
                // Igrač mu je "uletio" ispred (ili naglo kočio) - vozilo zatrubi.
                if (sensorSeesPlayer && speed > 8f && Time.time >= nextHornAllowed)
                    Honk(0.7f + 0.4f * Mathf.Clamp01(1f - freeGap / Mathf.Max(1f, required)), "igrac_preblizu_ispred");
            }
        }

        // Zaustavna crta (zatvoren tunel): vozila u smjeru putanje stanu ispred crte.
        // Kad se crta pojavi, vozilo koje više ne može ugodno stati (žuto) prođe.
        if (StopLine > 0f && direction > 0)
        {
            if (seenStopVersion != StopLineVersion)
            {
                seenStopVersion = StopLineVersion;
                float g0 = StopLine - (distance + length * 0.5f);
                ignoreStop = g0 < 0f || g0 < speed * speed / (2f * 5f) + 2f;
            }
            if (!ignoreStop)
            {
                float g = StopLine - 1.5f - (distance + length * 0.5f);
                float vmax = g <= 0f ? 0f : Mathf.Sqrt(2f * 3.5f * g);
                if (vmax < targetSpeed)
                {
                    targetSpeed = vmax;
                    if (rate < 0f && vmax < speed) rate = Mathf.Max(maxBrake, speed * speed / (2f * Mathf.Max(0.5f, g)));
                }
            }
        }

        if (rate < 0f)
        {
            if (scripted && Mathf.Abs(targetSpeed - scriptedSpeed) < 0.01f) rate = scriptedRate;
            else rate = targetSpeed < speed ? maxBrake : maxAccel;
        }
        speed = Mathf.MoveTowards(speed, targetSpeed, rate * dt);
    }

    // Udaljenost do najbližeg vozila ispred (igračevo ili drugo AI vozilo).
    // Guardrails, kuće i sl. se ignoriraju - zanima nas samo promet.
    // Vraća udaljenost do najbližeg vozila ispred ili float.MaxValue ako je put slobodan.
    // Dvije zrake na različitim visinama - auti su različitih visina, a cesta i
    // ograde se ignoriraju (filtrira ih IsVehicleCollider).
    float SensorGap()
    {
        Vector3 dir = transform.forward;
        float best = float.MaxValue;
        sensorSeesPlayer = false;

        for (int r = 0; r < 2; r++)
        {
            Vector3 origin = transform.position + Vector3.up * (r == 0 ? 0.6f : 1.0f);
            int count = Physics.RaycastNonAlloc(origin, dir, Hits, sensorLength, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (hit.collider == null) continue;
                if (hit.collider.transform.IsChildOf(transform)) continue;   // vlastiti collideri
                if (!IsVehicleCollider(hit.collider)) continue;               // samo vozila
                if (hit.distance < best)
                {
                    best = hit.distance;
                    sensorSeesPlayer = hit.collider.GetComponentInParent<CarController>() != null;
                }
            }
        }
        return best;
    }

    static bool IsVehicleCollider(Collider col)
    {
        if (col.GetComponentInParent<TrafficVehicle>() != null) return true;
        if (col.GetComponentInParent<CriticalObstacle>() != null) return true;   // prepreka na cesti
        return col.GetComponentInParent<CarController>() != null; // auto igrača
    }

    // Na gornjoj slici (Gizmos) prikazuje senzor - pomaže pri podešavanju razmaka.
    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Vector3 origin = transform.position + Vector3.up * 0.6f;
        Gizmos.DrawLine(origin, origin + transform.forward * sensorLength);
    }
}
