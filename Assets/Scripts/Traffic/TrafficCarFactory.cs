using UnityEngine;

// Tipovi vozila u prometu.
public enum TrafficVehicleType
{
    Hatchback,
    Sedan,
    Suv,
    Van,
    Truck,
}

// Dimenzije i osnovne karakteristike jednog tipa vozila.
public struct TrafficCarSpec
{
    public TrafficVehicleType type;
    public float length;
    public float width;
    public float height;
    public float wheelRadius;
    public float wheelbase;      // razmak između prednje i stražnje osovine
    public float track;          // razmak kotača lijevo-desno (sredina gume do sredine)
}

// Gradi modele vozila iz primitiva (bez uvoznih asseta) - isti pristup kao kokpit.
//
// Korijen (root) vozila je na razini ceste: y = 0 znači da gume dodiruju asfalt.
// Materijali se stvaraju jednom u TrafficManager-u i dijele između svih vozila
// (nema curenja materijala po instanci).
public static class TrafficCarFactory
{
    public struct Materials
    {
        public Material wheel;      // guma
        public Material hub;        // glavčina / naplatak
        public Material glass;      // stakla
        public Material chassis;    // branici, retrovizori, donji dio
        public Material cargo;      // bijela kutija kombija/kamiona
        public Material plate;      // registarske tablice
        public Material headlight;
        public Material taillight;
    }

    public static TrafficCarSpec Spec(TrafficVehicleType type)
    {
        switch (type)
        {
            case TrafficVehicleType.Hatchback:
                return new TrafficCarSpec { type = type, length = 4.0f, width = 1.76f, height = 1.46f, wheelRadius = 0.31f, wheelbase = 2.5f, track = 1.5f };
            case TrafficVehicleType.Suv:
                return new TrafficCarSpec { type = type, length = 4.85f, width = 1.96f, height = 1.78f, wheelRadius = 0.37f, wheelbase = 2.85f, track = 1.66f };
            case TrafficVehicleType.Van:
                return new TrafficCarSpec { type = type, length = 5.35f, width = 2.0f, height = 2.25f, wheelRadius = 0.36f, wheelbase = 3.2f, track = 1.72f };
            case TrafficVehicleType.Truck:
                return new TrafficCarSpec { type = type, length = 9.6f, width = 2.5f, height = 3.5f, wheelRadius = 0.48f, wheelbase = 6.2f, track = 1.92f };
            default: // Sedan
                return new TrafficCarSpec { type = TrafficVehicleType.Sedan, length = 4.7f, width = 1.82f, height = 1.45f, wheelRadius = 0.32f, wheelbase = 2.7f, track = 1.56f };
        }
    }

    public static TrafficVehicle Create(Transform parent, string name, TrafficVehicleType type,
        Material bodyMaterial, Materials shared, float yawOffset = 0f)
    {
        TrafficCarSpec spec = Spec(type);
        Transform[] spinWheels = null;
        float wheelRadius = spec.wheelRadius;

        var root = new GameObject(name);
        root.transform.SetParent(parent, false);

        // Dinamičko tijelo s masom (ne kinematičko!) - tako sudar s igračem djeluje
        // realno: auto se može gurnuti, a igrač ne dobije beskonačan impuls.
        // Y i nagib su zamrznuti da vozilo ostane na cesti i uspravno.
        var rb = root.AddComponent<Rigidbody>();
        rb.mass = MassFor(type);
        rb.isKinematic = false;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.useGravity = false;
        rb.constraints = RigidbodyConstraints.FreezePositionY
                       | RigidbodyConstraints.FreezeRotationX
                       | RigidbodyConstraints.FreezeRotationZ;

        // Jedan collider za cijelo vozilo (za sudare s igračem i drugim vozilima).
        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, spec.height * 0.5f, 0f);
        box.size = new Vector3(spec.width, spec.height * 0.92f, spec.length);

        GameObject model = LoadModel(type);
        if (model != null)
        {
            // Model iz Blenderа (Tools/blender/make_vehicles.py) - detaljniji izgled.
            GameObject visual = Object.Instantiate(model, root.transform);
            visual.name = type + "_Model";
            visual.transform.localPosition = Vector3.zero;
            AlignModel(visual, yawOffset);
            ApplyImportedMaterials(visual, bodyMaterial, shared);
            SeparateFlushParts(visual, root.transform);
            if (type == TrafficVehicleType.Truck)
                CompleteTruckRear(visual, root.transform, shared.chassis);
            spinWheels = SetupWheelSpin(visual, root.transform, shared, out wheelRadius);
        }
        else
        {
            // Rezerva: proceduralni model ako FBX nije u Resources/Traffic.
            switch (type)
            {
                case TrafficVehicleType.Van:
                    BuildVan(root.transform, spec, bodyMaterial, shared);
                    break;
                case TrafficVehicleType.Truck:
                    BuildTruck(root.transform, spec, bodyMaterial, shared);
                    break;
                default:
                    BuildCar(root.transform, spec, bodyMaterial, shared);
                    break;
            }
        }

        var vehicle = root.AddComponent<TrafficVehicle>();
        vehicle.Configure(spec.length, spec.width);
        if (spinWheels != null) vehicle.SetWheels(spinWheels, wheelRadius);
        return vehicle;
    }

    // Tanki dijelovi na površini (stakla, vrata, letve, tablice) u modelu leže u istoj
    // ravnini kao karoserija (npr. stražnje staklo kombija: 0 mm, vrata prikolice: 3 mm) -
    // na udaljenosti treperi (z-fighting). Pomakni ih malo prema van.
    static void SeparateFlushParts(GameObject visual, Transform root)
    {
        Bounds all = LocalBounds(visual, root);
        foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            string n = mf.gameObject.name;
            Bounds b = LocalBounds(mf.gameObject, root);
            Vector3 size = b.size;
            Vector3 dir;
            float area;

            if (n.Contains("Glass") || n.Contains("Windshield"))
            {
                // Stakla (i kosa stražnja): od središta vozila prema van.
                dir = (b.center - all.center).normalized;
                area = Mathf.Max(size.x * size.y, size.y * size.z, size.x * size.z);
            }
            else
            {
                int axis = size.x < size.y ? (size.x < size.z ? 0 : 2) : (size.y < size.z ? 1 : 2);
                if (axis == 1 || size[axis] >= 0.06f) continue;                       // samo tanke okomite plohe
                float w1 = size[(axis + 1) % 3], w2 = size[(axis + 2) % 3];
                if (Mathf.Max(w1, w2) < 0.04f) continue;
                float delta = b.center[axis] - all.center[axis];
                if (Mathf.Abs(delta) < 0.1f) continue;                                 // nije na vanjskoj strani
                dir = Vector3.zero;
                dir[axis] = Mathf.Sign(delta);
                area = w1 * w2;
            }

            // Manji dijelovi više (tablica na rešetki, kvaka na vratima) - da ne ostanu u
            // istoj ravnini s većim dijelom na kojem leže.
            // Najmanje 2 cm: na 50-150 m preciznost dubinskog spremnika je nekoliko mm, pa su
            // stakla i svjetla s 6 mm razmaka treperila na daljinu (izbliza nije bilo vidljivo).
            float offset = Mathf.Clamp(0.004f / Mathf.Sqrt(Mathf.Max(area, 1e-6f)), 0.02f, 0.035f);
            mf.transform.position += root.TransformDirection(dir * offset);
        }
    }

    // Prikolica kamiona iz Blendera "lebdi": ispod sanduka su samo dvije tanke grede, a
    // stražnja svjetla vise u zraku. Dodaj pod prikolice (između kotača i sanduka) i
    // stražnju ploču na kojoj stoje svjetla - mjereno iz dijelova samog modela.
    static void CompleteTruckRear(GameObject visual, Transform root, Material material)
    {
        if (!TryPartBounds(visual, root, "Trailer", true, out Bounds trailer)) return;
        if (!TryPartBounds(visual, root, "Wheel_", false, out Bounds wheels)) return;

        float bedTop = trailer.min.y + 0.01f;
        float bedBottom = Mathf.Min(wheels.max.y + 0.02f, bedTop - 0.05f);
        float halfX = trailer.extents.x - 0.03f;
        bool rearIsMin = trailer.center.z < wheels.center.z;      // prikolica je iza kabine
        float rearZ = rearIsMin ? trailer.min.z : trailer.max.z;
        float inward = rearIsMin ? 1f : -1f;

        // Pod prikolice cijelom duljinom sanduka
        Block(root, "TrailerBed", material,
              new Vector3(-halfX, bedBottom, trailer.min.z), new Vector3(halfX, bedTop, trailer.max.z));

        // Stražnja ploča od svjetala do poda (svjetla malo vire iz nje)
        float panelBottom = bedBottom - 0.4f;
        if (TryPartBounds(visual, root, "LightRear", false, out Bounds lights))
            panelBottom = lights.min.y - 0.04f;
        Vector3 a = new Vector3(-halfX - 0.02f, panelBottom, rearZ + inward * 0.004f);
        Vector3 b = new Vector3(halfX + 0.02f, trailer.min.y - 0.002f, rearZ + inward * 0.05f);
        Block(root, "TrailerRearPanel", material, Vector3.Min(a, b), Vector3.Max(a, b));
    }

    // Granice dijelova modela čije ime počinje (ili je točno) zadanim nazivom.
    // Kotači iz modela (Wheel_N_D/L + Wheel_N_D/L_Rim) se moraju okretati - inače se pri
    // vožnji čini da cesta klizi ispod auta. Guma i naplatak idu pod "Spin" držač u središtu
    // kotača (okreće ga TrafficVehicle oko osi X), a na naplatak se dodaju tamni krakovi -
    // jednobojni okrugli kotač se ne bi vidio da se vrti.
    static Transform[] SetupWheelSpin(GameObject visual, Transform root, Materials m, out float radius)
    {
        radius = 0.32f;
        var groups = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<Transform>>();
        foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (!n.StartsWith("Wheel_")) continue;
            string key = n.EndsWith("_Rim") ? n.Substring(0, n.Length - 4) : n;
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new System.Collections.Generic.List<Transform>();
            list.Add(mf.transform);
        }
        if (groups.Count == 0) return null;

        var holders = new System.Collections.Generic.List<Transform>();
        foreach (var g in groups)
        {
            Transform tyre = null, rim = null;
            foreach (var t in g.Value) { if (t.name == g.Key) tyre = t; else rim = t; }
            if (tyre == null) tyre = g.Value[0];
            Bounds tb = LocalBounds(tyre.gameObject, root);
            radius = tb.extents.y;

            var holder = new GameObject(g.Key + "_Spin").transform;
            holder.SetParent(root, false);
            holder.localPosition = tb.center;
            holder.localRotation = Quaternion.identity;
            foreach (var t in g.Value) t.SetParent(holder, true);

            // Krakovi na vanjskoj strani naplatka (3 trake = 6 krakova).
            float side = Mathf.Sign(tb.center.x);
            float faceX, rimR;
            if (rim != null)
            {
                Bounds rb = LocalBounds(rim.gameObject, root);
                faceX = rb.center.x + side * rb.extents.x;
                rimR = rb.extents.y;
            }
            else
            {
                faceX = tb.center.x + side * tb.extents.x;
                rimR = tb.extents.y * 0.6f;
            }
            for (int k = 0; k < 3; k++)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(bar.GetComponent<Collider>());
                bar.name = "Spoke";
                bar.layer = root.gameObject.layer;
                bar.transform.SetParent(holder, false);
                bar.transform.localPosition = new Vector3(faceX + side * 0.004f - tb.center.x, 0f, 0f);
                bar.transform.localRotation = Quaternion.Euler(k * 60f, 0f, 0f);
                bar.transform.localScale = new Vector3(0.008f, rimR * 1.8f, rimR * 0.28f);
                var r = bar.GetComponent<Renderer>();
                r.sharedMaterial = m.chassis;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            holders.Add(holder);
        }
        return holders.ToArray();
    }

    static bool TryPartBounds(GameObject visual, Transform space, string name, bool exact, out Bounds result)
    {
        result = new Bounds();
        bool any = false;
        foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (exact ? n != name : !n.StartsWith(name)) continue;
            Bounds b = LocalBounds(mf.gameObject, space);
            if (!any) { result = b; any = true; }
            else result.Encapsulate(b);
        }
        return any;
    }

    static void Block(Transform root, string name, Material material, Vector3 min, Vector3 max)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(go.GetComponent<Collider>());   // jedan collider je na korijenu
        go.name = name;
        go.layer = root.gameObject.layer;
        go.transform.SetParent(root, false);
        go.transform.localPosition = (min + max) * 0.5f;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = max - min;
        if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
    }

    // ------------------------------------------------------------------
    // Orijentacija i poravnanje uvezenog modela
    // ------------------------------------------------------------------
    // Blender izvozi model u svojim osima (duljina po Y, gore po Z). Unity očekuje
    // duljinu po Z i gore po Y, pa model zna doći "na nosu". Ovdje to prepoznajemo
    // po dimenzijama i automatski ispravljamo - neovisno o postavkama izvoza.
    public static void AlignModel(GameObject visual, float yawOffset)
    {
        visual.transform.localRotation = Quaternion.Euler(0f, yawOffset, 0f);

        Bounds b = LocalBounds(visual, visual.transform.parent);
        if (b.size.y > b.size.z * 1.2f)
        {
            // Duljina po Y -> vozilo gleda u nebo; okreni -90 oko X (prednji dio na +Z).
            visual.transform.localRotation = Quaternion.Euler(-90f, yawOffset, 0f);

            b = LocalBounds(visual, visual.transform.parent);
            if (b.min.y < -0.5f)
            {
                // Ispalo je naopačke - okreni na drugu stranu.
                visual.transform.localRotation = Quaternion.Euler(90f, yawOffset, 0f);
                b = LocalBounds(visual, visual.transform.parent);
            }
        }

        // Donji rub modela poravnaj na razinu ceste (y = 0 u odnosu na korijen).
        visual.transform.localPosition += Vector3.up * (-b.min.y);
    }

    // Granice modela u prostoru zadanog transforma. Računa se iz mesh granica
    // (Renderer.bounds zna biti zastario u istom frameu kad je objekt tek stvoren).
    public static Bounds LocalBounds(GameObject go, Transform space)
    {
        bool has = false;
        Bounds result = new Bounds();

        foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;

            Bounds mb = mesh.bounds;
            Vector3 min = mb.min, max = mb.max;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
                Vector3 p = space.InverseTransformPoint(mf.transform.TransformPoint(corner));

                if (!has) { result = new Bounds(p, Vector3.zero); has = true; }
                else result.Encapsulate(p);
            }
        }
        return result;
    }

    // ------------------------------------------------------------------
    // Modeli iz Blendera (Assets/Resources/Traffic/<Tip>.fbx)
    // ------------------------------------------------------------------
    static readonly System.Collections.Generic.Dictionary<TrafficVehicleType, GameObject> ModelCache =
        new System.Collections.Generic.Dictionary<TrafficVehicleType, GameObject>();

    static GameObject LoadModel(TrafficVehicleType type)
    {
        if (ModelCache.TryGetValue(type, out GameObject cached))
            return cached;

        GameObject model = Resources.Load<GameObject>("Traffic/" + type);
        ModelCache[type] = model;
        if (model == null)
            Debug.LogWarning($"TrafficCarFactory: nema modela Resources/Traffic/{type} - koristim proceduralni.");
        return model;
    }

    // Blender materijali ("Body", "Glass", "Tyre", ...) mapiraju se na zajedničke
    // URP materijale, pa boja karoserije i dalje dolazi iz palete.
    public static void ApplyImportedMaterials(GameObject visual, Material bodyMaterial, Materials shared)
    {
        foreach (var rend in visual.GetComponentsInChildren<Renderer>(true))
        {
            Material source = rend.sharedMaterial;
            if (source == null) continue;

            string n = source.name.ToLowerInvariant();
            Material target =
                n.Contains("body") ? bodyMaterial :
                n.Contains("glass") ? shared.glass :
                n.Contains("tyre") || n.Contains("tire") ? shared.wheel :
                n.Contains("rim") ? shared.hub :
                n.Contains("cargo") ? shared.cargo :
                n.Contains("plate") ? shared.plate :
                n.Contains("headlight") ? shared.headlight :
                n.Contains("taillight") ? shared.taillight :
                n.Contains("trim") ? shared.chassis : null;

            if (target != null) rend.sharedMaterial = target;
        }
    }

    static float MassFor(TrafficVehicleType type)
    {
        switch (type)
        {
            case TrafficVehicleType.Van: return 1900f;
            case TrafficVehicleType.Truck: return 7500f;
            case TrafficVehicleType.Suv: return 1700f;
            default: return 1200f;
        }
    }

    // ---------------------------------------------------------------
    // Hečbek / limuzina / SUV
    // ---------------------------------------------------------------
    static void BuildCar(Transform root, TrafficCarSpec s, Material body, Materials m)
    {
        float wr = s.wheelRadius;
        float bodyH = s.height * 0.42f;                 // visina donjeg dijela karoserije
        float bodyY = wr + bodyH * 0.45f;

        // Donji dio karoserije.
        Part(root, PrimitiveType.Cube, "Body", body,
            new Vector3(0f, bodyY, 0f), Quaternion.identity,
            new Vector3(s.width, bodyH, s.length));

        // Kabina: staklena "staklenka" + krov u boji karoserije.
        float cabinLen = s.length * (s.type == TrafficVehicleType.Hatchback ? 0.46f : 0.42f);
        float cabinH = s.height * 0.40f;
        float cabinZ = s.type == TrafficVehicleType.Hatchback ? -s.length * 0.07f : -s.length * 0.02f;
        float cabinY = bodyY + bodyH * 0.5f + cabinH * 0.45f;

        Part(root, PrimitiveType.Cube, "Glass", m.glass,
            new Vector3(0f, cabinY, cabinZ), Quaternion.identity,
            new Vector3(s.width * 0.9f, cabinH, cabinLen));

        Part(root, PrimitiveType.Cube, "Roof", body,
            new Vector3(0f, cabinY + cabinH * 0.5f + 0.03f, cabinZ), Quaternion.identity,
            new Vector3(s.width * 0.93f, 0.07f, cabinLen * 0.96f));

        // Hauba i prtljažnik - tanke plohe u boji, vizualno razdvajaju karoseriju.
        float deckH = 0.07f;
        float deckY = bodyY + bodyH * 0.5f + deckH * 0.4f;
        Part(root, PrimitiveType.Cube, "Hood", body,
            new Vector3(0f, deckY, s.length * 0.33f), Quaternion.identity,
            new Vector3(s.width * 0.94f, deckH, s.length * 0.24f));
        Part(root, PrimitiveType.Cube, "Trunk", body,
            new Vector3(0f, deckY, -s.length * 0.36f), Quaternion.identity,
            new Vector3(s.width * 0.94f, deckH, s.length * 0.20f));

        // Branici (tamniji) - sprijeda i straga.
        Part(root, PrimitiveType.Cube, "BumperFront", m.chassis,
            new Vector3(0f, bodyY - bodyH * 0.22f, s.length * 0.49f), Quaternion.identity,
            new Vector3(s.width * 0.98f, bodyH * 0.40f, 0.22f));
        Part(root, PrimitiveType.Cube, "BumperRear", m.chassis,
            new Vector3(0f, bodyY - bodyH * 0.22f, -s.length * 0.49f), Quaternion.identity,
            new Vector3(s.width * 0.98f, bodyH * 0.40f, 0.22f));

        // Retrovizori.
        float mirrorX = s.width * 0.55f;
        float mirrorY = cabinY - cabinH * 0.1f;
        float mirrorZ = cabinZ + cabinLen * 0.35f;
        Part(root, PrimitiveType.Cube, "MirrorL", m.chassis,
            new Vector3(-mirrorX, mirrorY, mirrorZ), Quaternion.identity, new Vector3(0.2f, 0.09f, 0.16f));
        Part(root, PrimitiveType.Cube, "MirrorR", m.chassis,
            new Vector3(mirrorX, mirrorY, mirrorZ), Quaternion.identity, new Vector3(0.2f, 0.09f, 0.16f));

        AddWheels(root, s, m, new[] { s.wheelbase * 0.5f, -s.wheelbase * 0.5f });
        AddLights(root, s, m, bodyY, bodyH);
    }

    // ---------------------------------------------------------------
    // Kombi (dostavno vozilo): visoka kutija, kratka hauba, veliko vjetrobransko staklo
    // ---------------------------------------------------------------
    static void BuildVan(Transform root, TrafficCarSpec s, Material body, Materials m)
    {
        float wr = s.wheelRadius;
        float bodyH = s.height * 0.72f;
        float bodyY = wr + bodyH * 0.45f;
        float noseLen = 0.9f;                                 // kratka hauba
        float boxLen = s.length - noseLen;

        // Teretni dio (u boji karoserije, većina kombija je bijela).
        Part(root, PrimitiveType.Cube, "Body", body,
            new Vector3(0f, bodyY, -noseLen * 0.5f), Quaternion.identity,
            new Vector3(s.width, bodyH, boxLen));

        // Nos (hauba + prednji dio).
        Part(root, PrimitiveType.Cube, "Nose", body,
            new Vector3(0f, bodyY - bodyH * 0.12f, s.length * 0.5f - noseLen * 0.5f), Quaternion.identity,
            new Vector3(s.width * 0.96f, bodyH * 0.62f, noseLen));

        // Vjetrobransko staklo (nagnuto prema naprijed).
        Part(root, PrimitiveType.Cube, "Windshield", m.glass,
            new Vector3(0f, bodyY + bodyH * 0.30f, s.length * 0.5f - noseLen * 0.95f), Quaternion.Euler(-12f, 0f, 0f),
            new Vector3(s.width * 0.88f, bodyH * 0.42f, 0.08f));

        // Bočna stakla (prednja vrata) i stražnja vrata.
        Part(root, PrimitiveType.Cube, "SideGlassL", m.glass,
            new Vector3(-s.width * 0.5f - 0.01f, bodyY + bodyH * 0.28f, s.length * 0.5f - noseLen - 0.7f), Quaternion.identity,
            new Vector3(0.04f, bodyH * 0.32f, 1.2f));
        Part(root, PrimitiveType.Cube, "SideGlassR", m.glass,
            new Vector3(s.width * 0.5f + 0.01f, bodyY + bodyH * 0.28f, s.length * 0.5f - noseLen - 0.7f), Quaternion.identity,
            new Vector3(0.04f, bodyH * 0.32f, 1.2f));

        // Stražnja vrata s prozorom.
        Part(root, PrimitiveType.Cube, "RearGlass", m.glass,
            new Vector3(0f, bodyY + bodyH * 0.26f, -s.length * 0.5f - 0.01f), Quaternion.identity,
            new Vector3(s.width * 0.8f, bodyH * 0.3f, 0.05f));

        // Branik sprijeda.
        Part(root, PrimitiveType.Cube, "BumperFront", m.chassis,
            new Vector3(0f, bodyY - bodyH * 0.35f, s.length * 0.5f), Quaternion.identity,
            new Vector3(s.width * 0.99f, bodyH * 0.2f, 0.2f));

        AddWheels(root, s, m, new[] { s.wheelbase * 0.5f, -s.wheelbase * 0.5f });
        AddLights(root, s, m, bodyY + bodyH * 0.1f, bodyH);
    }

    // ---------------------------------------------------------------
    // Kamion: kabina + prikolica, 6 kotača
    // ---------------------------------------------------------------
    static void BuildTruck(Transform root, TrafficCarSpec s, Material body, Materials m)
    {
        float wr = s.wheelRadius;
        float frontZ = s.length * 0.5f;

        float cabLen = 2.5f;
        float cabH = 2.5f;
        float cabZ = frontZ - cabLen * 0.5f;
        float cabY = wr + cabH * 0.42f;

        // Kabina (u boji).
        Part(root, PrimitiveType.Cube, "Cab", body,
            new Vector3(0f, cabY, cabZ), Quaternion.identity,
            new Vector3(s.width, cabH, cabLen));

        // Vjetrobransko staklo kabine.
        Part(root, PrimitiveType.Cube, "CabGlass", m.glass,
            new Vector3(0f, cabY + cabH * 0.22f, frontZ - 0.03f), Quaternion.identity,
            new Vector3(s.width * 0.86f, cabH * 0.34f, 0.06f));

        // Bočna stakla kabine.
        Part(root, PrimitiveType.Cube, "CabSideL", m.glass,
            new Vector3(-s.width * 0.5f - 0.01f, cabY + cabH * 0.2f, cabZ + 0.35f), Quaternion.identity,
            new Vector3(0.04f, cabH * 0.28f, 1.0f));
        Part(root, PrimitiveType.Cube, "CabSideR", m.glass,
            new Vector3(s.width * 0.5f + 0.01f, cabY + cabH * 0.2f, cabZ + 0.35f), Quaternion.identity,
            new Vector3(0.04f, cabH * 0.28f, 1.0f));

        // Prikolica (bijela kutija) - malo niža od kabine, s razmakom iza kabine.
        float trailerLen = s.length - cabLen - 0.6f;
        float trailerH = s.height * 0.8f;
        float trailerZ = -s.length * 0.5f + trailerLen * 0.5f;
        Part(root, PrimitiveType.Cube, "Trailer", m.cargo,
            new Vector3(0f, wr + trailerH * 0.5f + 0.35f, trailerZ), Quaternion.identity,
            new Vector3(s.width, trailerH, trailerLen));

        // Kuka / spojnica.
        Part(root, PrimitiveType.Cube, "Hitch", m.chassis,
            new Vector3(0f, wr + 0.35f, cabZ - cabLen * 0.5f - 0.3f), Quaternion.identity,
            new Vector3(0.5f, 0.2f, 0.6f));

        // Branik kabine.
        Part(root, PrimitiveType.Cube, "BumperFront", m.chassis,
            new Vector3(0f, wr + 0.45f, frontZ), Quaternion.identity,
            new Vector3(s.width * 1.0f, 0.5f, 0.25f));

        // Kotači: prednja osovina + dvije stražnje (6 kotača).
        AddWheels(root, s, m, new[] { s.wheelbase * 0.5f, -s.wheelbase * 0.5f, -s.wheelbase * 0.5f - 1.3f });

        AddLights(root, s, m, wr + 0.7f, 0.9f);
    }

    // ---------------------------------------------------------------
    // Zajednički dijelovi
    // ---------------------------------------------------------------

    // Kotači na zadanim Z pozicijama osovina (guma + naplatak).
    static void AddWheels(Transform root, TrafficCarSpec s, Materials m, float[] axleZ)
    {
        float wr = s.wheelRadius;
        float tyreWidth = 0.12f;
        var tyreScale = new Vector3(wr * 2f, tyreWidth, wr * 2f);   // cylinder: visina je po Y
        var hubScale = new Vector3(wr * 1.4f, tyreWidth + 0.02f, wr * 1.4f);
        var rotate = Quaternion.Euler(0f, 0f, 90f);                 // cylinder leži na boku

        // Kotači stoje na vanjskom rubu karoserije - inače se ne vide iz perspektive vozača.
        float halfTrack = s.width * 0.5f - 0.02f;

        foreach (float z in axleZ)
        {
            for (int side = 0; side < 2; side++)
            {
                float dir = side == 0 ? -1f : 1f;
                float x = dir * halfTrack;
                Part(root, PrimitiveType.Cylinder, "Tyre", m.wheel,
                    new Vector3(x, wr, z), rotate, tyreScale);
                Part(root, PrimitiveType.Cylinder, "Hub", m.hub,
                    new Vector3(x + dir * 0.01f, wr, z), rotate, hubScale);
            }
        }
    }

    // Prednja i stražnja svjetla.
    static void AddLights(Transform root, TrafficCarSpec s, Materials m, float lightY, float bodyHeight)
    {
        float x = s.width * 0.32f;
        float lightH = Mathf.Clamp(bodyHeight * 0.16f, 0.1f, 0.3f);
        float lightW = s.width * 0.2f;
        float frontZ = s.length * 0.5f + 0.02f;
        float rearZ = -s.length * 0.5f - 0.02f;

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -x : x;
            Part(root, PrimitiveType.Cube, "Headlight", m.headlight,
                new Vector3(side, lightY, frontZ), Quaternion.identity, new Vector3(lightW, lightH, 0.06f));
            Part(root, PrimitiveType.Cube, "Taillight", m.taillight,
                new Vector3(side, lightY, rearZ), Quaternion.identity, new Vector3(lightW, lightH, 0.06f));
        }
    }

    static void Part(Transform parent, PrimitiveType type, string name, Material material,
        Vector3 localPos, Quaternion localRot, Vector3 localScale)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.layer = parent.gameObject.layer;

        // Primitivi dolaze s colliderima - želimo samo jedan collider na korijenu.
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
