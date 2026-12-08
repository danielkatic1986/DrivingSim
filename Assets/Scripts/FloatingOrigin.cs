using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Pomični ishodište svijeta (floating origin). Unity računa položaje u float preciznosti:
// na 5 km od ishodišta korak je ~0.5 mm, na 20 km ~2 mm. Slojevi koji su blizu jedan
// drugome (znak na navigaciji 0.4 mm, znakovi na cesti ~1 cm) tada trepere, i to sve
// jače što je vožnja dulja. Zato se, kad se auto udalji threshold metara od ishodišta,
// cijela scena pomakne natrag tako da je auto opet blizu (0, y, 0) - igrač to ne vidi.
//
// Sve što pamti svjetske koordinate mora slušati Shifted (npr. CarController.spawnPosition).
// HighwayGenerator drži putanju u lokalnom prostoru svog Transforma, pa se pomiče sam.
public class FloatingOrigin : MonoBehaviour
{
    [Tooltip("Na kojoj udaljenosti (m) od ishodišta se scena pomiče natrag.")]
    public float threshold = 500f;

    public static event System.Action<Vector3> Shifted;   // pomak koji je dodan svemu (= -stari položaj auta)
    public static Vector3 TotalOffset { get; private set; } // zbroj pomaka (za pravi svjetski položaj)

    Transform target;
    readonly List<GameObject> roots = new List<GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        TotalOffset = Vector3.zero;
        if (FindAnyObjectByType<FloatingOrigin>() != null) return;
        if (FindAnyObjectByType<HighwayGenerator>() == null) return;
        foreach (var c in FindObjectsByType<CarController>(FindObjectsSortMode.None))
            if (c.acceptInput)
            {
                var fo = new GameObject("FloatingOrigin").AddComponent<FloatingOrigin>();
                fo.target = c.transform;
                return;
            }
    }

    void LateUpdate()
    {
        if (target == null) return;
        Vector3 p = target.position;
        p.y = 0f;                                   // visina ostaje (ograde, "propao ispod ceste")
        if (p.sqrMagnitude < threshold * threshold) return;
        Shift(-p);
    }

    void Shift(Vector3 delta)
    {
        // Rigidbodyji: zapamti položaj prije, pa ih teleportiraj (inače interpolacija
        // jedan frame "vuče" tijelo s starog mjesta).
        var bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        var before = new Vector3[bodies.Length];
        for (int i = 0; i < bodies.Length; i++) before[i] = bodies[i].position;

        gameObject.scene.GetRootGameObjects(roots);
        foreach (var go in roots)
            go.transform.position += delta;
        Physics.SyncTransforms();

        for (int i = 0; i < bodies.Length; i++)
            if (bodies[i] != null) bodies[i].position = before[i] + delta;

        TotalOffset += delta;
        Shifted?.Invoke(delta);
        Debug.Log($"[Ishodište] scena pomaknuta za {delta.x:F0}, {delta.z:F0} m (ukupno {TotalOffset.x:F0}, {TotalOffset.z:F0})");
    }
}
