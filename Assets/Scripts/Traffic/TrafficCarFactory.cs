using UnityEngine;

// Gradi jednostavan model auta iz primitiva (bez uvoznih asseta) i vraća
// TrafficVehicle komponentu spremnu za vožnju. Isti pristup kao kokpit
// (Cockpit.cs) - sve iz koda, pa nema .prefab datoteke za održavanje.
//
// Korijen (root) auta je na razini ceste, pa se pozicionira točno na točku trake:
//   y = 0    -> kotači dodiruju asfalt, karoserija iznad
public static class TrafficCarFactory
{
    // Materijali se stvaraju jednom u TrafficManager-u i dijele između svih vozila
    // (jedan materijal po boji = nema curenja materijala po instanci).
    public struct Materials
    {
        public Material wheel;
        public Material glass;
        public Material headlight;
        public Material taillight;
    }

    public static TrafficVehicle Create(
        Transform parent,
        string name,
        Material bodyMaterial,
        Materials shared,
        float length,
        float width,
        float height)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);

        // Dinamičko tijelo s masom (ne kinematičko!) - tako sudar s igračem djeluje
        // realno: auto se može gurnuti, a igrač ne dobije beskonačan impuls.
        // Y i nagib su zamrznuti da vozilo ostane na cesti i uspravno.
        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 1200f;
        rb.isKinematic = false;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.useGravity = false;
        rb.constraints = RigidbodyConstraints.FreezePositionY
                       | RigidbodyConstraints.FreezeRotationX
                       | RigidbodyConstraints.FreezeRotationZ;

        // Glavni collider (za sudare s igračem) - karoserija.
        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, height * 0.55f, 0f);
        box.size = new Vector3(width, height * 0.9f, length);

        // Karoserija.
        Part(root.transform, PrimitiveType.Cube, "Body", bodyMaterial,
            new Vector3(0f, height * 0.5f, 0f), Quaternion.identity,
            new Vector3(width, height * 0.65f, length));

        // Kabina (staklo) - malo uža i kraća od karoserije.
        Part(root.transform, PrimitiveType.Cube, "Cabin", shared.glass,
            new Vector3(0f, height * 0.95f, -length * 0.05f), Quaternion.identity,
            new Vector3(width * 0.86f, height * 0.62f, length * 0.5f));

        // Kotači.
        float wheelRadius = 0.3f;
        var wheelScale = new Vector3(wheelRadius * 2f, 0.09f, wheelRadius * 2f); // cylinder: visina po Y
        float halfTrack = width * 0.5f;
        float axleZ = length * 0.31f;
        for (int i = 0; i < 4; i++)
        {
            float x = (i % 2 == 0) ? -halfTrack : halfTrack;
            float z = (i < 2) ? axleZ : -axleZ;
            Part(root.transform, PrimitiveType.Cylinder, "Wheel", shared.wheel,
                new Vector3(x, wheelRadius, z), new Quaternion(0f, 0f, 0.7071068f, 0.7071068f),
                wheelScale);
        }

        // Prednja i stražnja svjetla (za noćnu vožnju).
        float lightY = height * 0.58f;
        float lightX = width * 0.3f;
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? -lightX : lightX;
            Part(root.transform, PrimitiveType.Cube, "Headlight", shared.headlight,
                new Vector3(x, lightY, length * 0.5f), Quaternion.identity, new Vector3(0.28f, 0.16f, 0.08f));
            Part(root.transform, PrimitiveType.Cube, "Taillight", shared.taillight,
                new Vector3(x, lightY, -length * 0.5f), Quaternion.identity, new Vector3(0.28f, 0.16f, 0.08f));
        }

        var vehicle = root.AddComponent<TrafficVehicle>();
        vehicle.Configure(length, width);
        return vehicle;
    }

    static void Part(Transform parent, PrimitiveType type, string name, Material material,
        Vector3 localPos, Quaternion localRot, Vector3 localScale)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.layer = parent.gameObject.layer;

        // Primitivi dolaze s colliderima - mi želimo samo jedan collider na korijenu.
        var col = go.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);

        var t = go.transform;
        t.SetParent(parent, false);
        t.localPosition = localPos;
        t.localRotation = localRot;
        t.localScale = localScale;

        var rend = go.GetComponent<Renderer>();
        if (rend != null && material != null) rend.sharedMaterial = material;
    }
}
