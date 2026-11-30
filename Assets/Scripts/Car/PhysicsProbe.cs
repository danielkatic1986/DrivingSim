using UnityEngine;

// PRIVREMENA dijagnostika naginjanja auta: prvih 6 sekundi ispisuje pozu auta
// i stanje svakog kotača u Konzolu. Briše se nakon dijagnoze.
public class PhysicsProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoStart()
    {
        var car = FindAnyObjectByType<CarController>();
        if (car == null) return;
        car.gameObject.AddComponent<PhysicsProbe>();
    }

    CarController car;
    Rigidbody rb;
    float next;

    void Start()
    {
        car = GetComponent<CarController>();
        rb = GetComponent<Rigidbody>();
    }

    void Update()
    {
        if (Time.time < next || Time.time > 6f) return;
        next = Time.time + 0.5f;

        Debug.Log($"[PROBE] t={Time.time:F1} pos={Fmt(transform.position)} rot={Fmt(transform.eulerAngles)} " +
                  $"vel={Fmt(rb.linearVelocity)} angVel={Fmt(rb.angularVelocity)}");

        // Što je ispod auta (cesta ili ništa) i što ga okružuje
        if (Physics.Raycast(transform.position + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 12f,
                ~0, QueryTriggerInteraction.Ignore))
            Debug.Log($"[PROBE] ispod: {hit.collider.name} y={hit.point.y:F3} (auto y={transform.position.y:F3})");
        else
            Debug.Log("[PROBE] ispod: NEMA COLLIDERA");

        var overlaps = Physics.OverlapBox(transform.position + Vector3.up * 0.5f,
            new Vector3(1.2f, 1.0f, 2.6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        foreach (var c in overlaps)
            Debug.Log($"[PROBE] okolina: {c.name} (y={c.bounds.max.y:F2})");

        Wheel(car.frontLeft, "FL"); Wheel(car.frontRight, "FR");
        Wheel(car.rearLeft, "RL"); Wheel(car.rearRight, "RR");
    }

    void Wheel(WheelCollider w, string tag)
    {
        if (w == null) { Debug.Log($"[PROBE] {tag} null"); return; }
        bool g = w.GetGroundHit(out WheelHit hit);
        Debug.Log($"[PROBE] {tag} grounded={g} enabled={w.enabled} col={(g && hit.collider ? hit.collider.name : "-")} " +
                  $"pointY={(g ? hit.point.y.ToString("F3") : "-")} r={w.radius} susp={w.suspensionDistance} " +
                  $"localY={w.transform.localPosition.y:F3}");
    }

    static string Fmt(Vector3 v) => $"({v.x:F3},{v.y:F3},{v.z:F3})";
}
