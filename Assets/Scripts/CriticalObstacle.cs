using UnityEngine;

// Prepreka na cesti za kritični događaj "prepreka" (izgubljeni teret: paleta i kutije).
// Kutije su lagana fizikalna tijela - udarac ih razbaca, a sudar se broji u CarControlleru.
// AI vozila je vide senzorom (TrafficVehicle.IsVehicleCollider) i zaustave se ispred nje.
public class CriticalObstacle : MonoBehaviour
{
    public float RouteDistance { get; private set; }
    public int Lane { get; private set; }

    static Material wood, cardboard, strap;

    public static CriticalObstacle Create(Vector3 position, float headingRad, float routeDistance, int lane, int variant)
    {
        EnsureMaterials();
        var root = new GameObject("KriticnaPrepreka");
        root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, headingRad * Mathf.Rad2Deg, 0f));
        var o = root.AddComponent<CriticalObstacle>();
        o.RouteDistance = routeDistance;
        o.Lane = lane;

        // Raspored ovisi o varijanti (deterministički), da prepreke ne izgledaju sve jednako.
        var rng = new System.Random(variant * 7919 + 17);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // Paleta (leži malo ukoso) - širina ~ pola trake.
        Box(root.transform, "Paleta", wood, new Vector3(R(-0.3f, 0.3f), 0.07f, 0f), new Vector3(1.2f, 0.14f, 1.0f),
            R(-25f, 25f), 25f);

        // 3-5 kutija razbacanih po traci.
        int boxes = 3 + rng.Next(3);
        for (int i = 0; i < boxes; i++)
        {
            float s = R(0.5f, 0.8f);
            var size = new Vector3(s * R(0.9f, 1.3f), s * R(0.7f, 1f), s);
            var pos = new Vector3(R(-1.1f, 1.1f), size.y * 0.5f + (i == boxes - 1 ? 0.15f : 0f), R(-1.2f, 1.6f));
            var b = Box(root.transform, "Kutija", cardboard, pos, size, R(0f, 360f), 15f);
            // Traka oko kutije (vidi se i noću u svjetlima).
            var band = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(band.GetComponent<Collider>());
            band.name = "Traka";
            band.transform.SetParent(b.transform, false);
            band.transform.localScale = new Vector3(1.01f, 1.01f, 0.12f);
            band.GetComponent<Renderer>().sharedMaterial = strap;
        }
        return o;
    }

    static GameObject Box(Transform parent, string name, Material mat, Vector3 localPos, Vector3 size, float yaw, float mass)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        var rb = go.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.linearDamping = 0.4f;
        rb.angularDamping = 0.8f;
        rb.Sleep();   // miruje dok je nešto ne udari
        return go;
    }

    static void EnsureMaterials()
    {
        if (wood != null) return;
        wood = Lit(new Color(0.55f, 0.40f, 0.24f));
        cardboard = Lit(new Color(0.78f, 0.62f, 0.40f));
        strap = Lit(new Color(0.95f, 0.95f, 0.92f));
    }

    static Material Lit(Color c)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        return new Material(shader) { color = c };
    }
}
