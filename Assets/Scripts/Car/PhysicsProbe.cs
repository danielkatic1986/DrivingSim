using System.Text;
using UnityEngine;

// PRIVREMENA dijagnostika: prvih 8 sekundi ispisuje pozu auta, stanje kotača i
// SVE collidere s kojima je auto u kontaktu. Briše se nakon dijagnoze.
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
    readonly StringBuilder contacts = new StringBuilder();

    void Start()
    {
        car = GetComponent<CarController>();
        rb = GetComponent<Rigidbody>();
    }

    void Update()
    {
        if (Time.time > 8f) return;
        if (Time.time < next) return;
        next = Time.time + 0.5f;

        Debug.Log($"[PROBE] t={Time.time:F1} pos={Fmt(transform.position)} rot={Fmt(transform.eulerAngles)} " +
                  $"vel={Fmt(rb.linearVelocity)} angVel={Fmt(rb.angularVelocity)} " +
                  $"tilt={Vector3.Angle(Vector3.up, transform.up):F1}");

        // Orijentacija modela (interijer/karoserija) - jesu li naopako?
        var interior = transform.Find("Interior");
        var exterior = transform.Find("Exterior");
        Debug.Log($"[PROBE]   modeli: interior={(interior ? Up(interior) : "nema")} " +
                  $"exterior={(exterior ? Up(exterior) : "nema")} rootUp={Up(transform)} " +
                  $"localPos ext={(exterior ? exterior.localPosition.ToString("F2") : "-")}");

        if (contacts.Length > 0)
        {
            Debug.Log($"[PROBE]   kontakti: {contacts}");
            contacts.Clear();
        }

        Wheel(car.frontLeft, "FL"); Wheel(car.frontRight, "FR");
        Wheel(car.rearLeft, "RL"); Wheel(car.rearRight, "RR");
    }

    void OnCollisionStay(Collision c)
    {
        foreach (var p in c.contacts)
            if (p.otherCollider != null && !contacts.ToString().Contains(p.otherCollider.name))
                contacts.Append(p.otherCollider.name).Append("(y=").Append(p.point.y.ToString("F2")).Append(") ");
    }

    void Wheel(WheelCollider w, string tag)
    {
        if (w == null) { Debug.Log($"[PROBE]   {tag} null"); return; }
        bool g = w.GetGroundHit(out WheelHit hit);
        Debug.Log($"[PROBE]   {tag} grounded={g} col={(g && hit.collider ? hit.collider.name : "-")} " +
                  $"force={(g ? hit.force.ToString("F0") : "-")} side={(g ? hit.sidewaysSlip.ToString("F2") : "-")} " +
                  $"rpm={w.rpm:F0}");
    }

    static string Fmt(Vector3 v) => $"({v.x:F2},{v.y:F2},{v.z:F2})";

    // Kut između "gore" osi objekta i svjetske vertikale (0 = uspravno, 180 = naopako).
    static string Up(Transform t) => $"{Vector3.Angle(t.up, Vector3.up):F0}deg";
}
