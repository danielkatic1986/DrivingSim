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

        UpdateSpeed(dt);
        distance += speed * direction * dt;

        if (!highway.TryGetLanePointByDistance(distance, lane, out Vector3 target, out float heading))
            return;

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
        float targetYaw = heading * Mathf.Rad2Deg + (direction < 0 ? 180f : 0f);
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
        float targetSpeed = desiredSpeed;

        float gap = SensorGap();
        if (gap < float.MaxValue)
        {
            float freeGap = Mathf.Max(0f, gap - length * 0.5f);      // razmak od nosa auta
            float required = safeDistance + speed * timeGap;         // potreban razmak pri trenutnoj brzini

            // Na "required" razmaku brzina pada na 0; u zadnjih 10 m se glatko gasi.
            float t = Mathf.Clamp01((freeGap - required) / 10f);
            targetSpeed = desiredSpeed * t;
        }

        float rate = targetSpeed < speed ? maxBrake : maxAccel;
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
                if (hit.distance < best) best = hit.distance;
            }
        }
        return best;
    }

    static bool IsVehicleCollider(Collider col)
    {
        if (col.GetComponentInParent<TrafficVehicle>() != null) return true;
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
