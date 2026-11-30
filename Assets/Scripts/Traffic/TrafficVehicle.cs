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

        ApplyPose();
    }

    // Pomakni vozilo na željenu poziciju na ruti (nakon spawna ili teleporta).
    void ApplyPose()
    {
        if (highway == null) return;
        if (!highway.TryGetLanePointByDistance(distance, lane, out Vector3 pos, out float heading))
            return;

        float yaw = heading * Mathf.Rad2Deg + (direction < 0 ? 180f : 0f);
        transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
    }

    void FixedUpdate()
    {
        if (highway == null) return;

        float dt = Time.fixedDeltaTime;
        UpdateSpeed(dt);

        distance += speed * direction * dt;

        if (highway.TryGetLanePointByDistance(distance, lane, out Vector3 pos, out float heading))
        {
            float yaw = heading * Mathf.Rad2Deg + (direction < 0 ? 180f : 0f);
            if (rb != null && rb.isKinematic)
            {
                rb.MovePosition(pos);
                rb.MoveRotation(Quaternion.Euler(0f, yaw, 0f));
            }
            else
            {
                transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            }
        }
    }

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
