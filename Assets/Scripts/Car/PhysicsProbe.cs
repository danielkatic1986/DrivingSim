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

        Wheel(car.frontLeft, "FL"); Wheel(car.frontRight, "FR");
        Wheel(car.rearLeft, "RL"); Wheel(car.rearRight, "RR");
    }

    void Wheel(WheelCollider w, string tag)
    {
        if (w == null) { Debug.Log($"[PROBE] {tag} null"); return; }
        bool g = w.GetGroundHit(out WheelHit hit);
        Debug.Log($"[PROBE] {tag} grounded={g} col={(g && hit.collider ? hit.collider.name : "-")} " +
                  $"pointY={(g ? hit.point.y.ToString("F3") : "-")} susp={w.suspensionDistance} r={w.radius} " +
                  $"localY={w.transform.localPosition.y:F3}");
    }

    static string Fmt(Vector3 v) => $"({v.x:F3},{v.y:F3},{v.z:F3})";
}
