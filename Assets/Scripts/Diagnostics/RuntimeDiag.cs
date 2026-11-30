using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

// PRIVREMENA dijagnostika (faza 2): prvih 10 sekundi igre zapisuje stanje auta,
// kotača i tla u diag.log u rootu projekta. Služi samo za otkrivanje problema
// sa spawnom/podlogom - kasnije se briše.
public class RuntimeDiag : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoStart()
    {
        if (FindAnyObjectByType<CarController>() == null) return; // samo gameplay scena
        var go = new GameObject("RuntimeDiag");
        DontDestroyOnLoad(go);
        go.AddComponent<RuntimeDiag>();
    }

    StreamWriter writer;
    float nextSample;
    float stopAt;
    CarController car;

    void Awake()
    {
        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "diag.log"));
        writer = new StreamWriter(path, false);
        writer.WriteLine($"=== RuntimeDiag {System.DateTime.Now} ===");
        writer.WriteLine($"unity={Application.unityVersion} scene={SceneManager.GetActiveScene().name}");
        writer.Flush();
        stopAt = Time.time + 10f;
        nextSample = 0f;
    }

    void Update()
    {
        if (writer == null) return;
        if (Time.time > stopAt) { Close(); return; }
        if (Time.time < nextSample) return;
        nextSample = Time.time + 0.5f;

        car = car != null ? car : FindAnyObjectByType<CarController>();
        if (car == null) { writer.WriteLine("nema CarController"); writer.Flush(); return; }

        var rb = car.GetComponent<Rigidbody>();
        writer.WriteLine($"[t={Time.time:F2}] pos={Fmt(car.transform.position)} rot={Fmt(car.transform.eulerAngles)} vel={Fmt(rb.linearVelocity)} angVel={Fmt(rb.angularVelocity)} speed={car.SpeedKmh:F1}km/h");

        var hw = car.highwayGenerator;
        writer.WriteLine($"   highwayRef={(hw != null)} spawn={(hw != null ? Fmt(hw.SpawnPoint) : "-")} wfcRef={(car.wfcGenerator != null)}");

        Wheel(car.frontLeft, "FL"); Wheel(car.frontRight, "FR");
        Wheel(car.rearLeft, "RL"); Wheel(car.rearRight, "RR");

        // Što je ispod auta?
        if (Physics.Raycast(car.transform.position + Vector3.up, Vector3.down, out RaycastHit hit, 50f, ~0, QueryTriggerInteraction.Ignore))
            writer.WriteLine($"   tlo: {hit.collider.name} y={hit.point.y:F3} (auto y={car.transform.position.y:F3})");
        else
            writer.WriteLine("   tlo: NEMA (auto pada)");
        writer.Flush();
    }

    void Wheel(WheelCollider w, string tag)
    {
        if (w == null) { writer.WriteLine($"   {tag} null"); return; }
        bool grounded = w.GetGroundHit(out WheelHit hit);
        writer.WriteLine($"   {tag} grounded={grounded} col={(grounded && hit.collider != null ? hit.collider.name : "-")} pointY={(grounded ? hit.point.y.ToString("F3") : "-")}");
    }

    static string Fmt(Vector3 v) => $"({v.x:F2},{v.y:F2},{v.z:F2})";

    void Close()
    {
        writer?.Flush();
        writer?.Dispose();
        writer = null;
        Destroy(gameObject);
    }

    void OnDestroy() => Close();
}
