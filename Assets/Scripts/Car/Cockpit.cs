using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

// Kokpit igračevog vozila.
//
// Učitava dva modela iz Resources (napravljena u Blenderu, Tools/blender):
//   PlayerCar/Interior - instrumentna ploča, volan, sjedala, stupovi, krov...
//   Traffic/Sedan      - vanjska karoserija (auto mora izgledati normalno i izvana)
//
// Postavlja kameru vozača na visinu očiju, animira volan po kutu skretanja i
// kazaljku brzinomjera po brzini. Ako modela nema, gradi jednostavan interijer
// iz primitiva da igra ostane igriva.
public class Cockpit : MonoBehaviour
{
    [Tooltip("Auto s fizikom - čita kut skretanja i brzinu. Ako prazno, traži na roditelju.")]
    public CarController car;
    [Tooltip("Kamera vozača (CockpitCam). Ako prazno, traži kameru u djeci.")]
    public Transform mount;

    [Header("Modeli (Resources)")]
    public string interiorResource = "PlayerCar/Interior";
    public string exteriorResource = "PlayerCar/Exterior";

    [Tooltip("Automatski odredi orijentaciju oba modela iz njihove geometrije (krov gore, " +
             "vjetrobran/ploča naprijed). Isključi za ručno podešavanje kutova ispod.")]
    public bool autoOrient = true;
    [Tooltip("Orijentacija modela interijera (stupnjevi) - podesi tipkama 7/8 u Play modeu.")]
    public Vector3 interiorEuler = new Vector3(0f, 0f, 0f);
    [Tooltip("Orijentacija vanjske karoserije (stupnjevi) - podesi tipkama 9/0 u Play modeu.")]
    public Vector3 exteriorEuler = Vector3.zero;
    [Tooltip("Uključi ako je volan na suprotnoj strani od vozača (model uvezen zrcaljen).")]
    public bool mirrorInterior = false;
    [Tooltip("Isto za vanjsku karoseriju, ako je auto zrcaljen izvana.")]
    public bool mirrorExterior = false;

    [Header("Vozač")]
    [Tooltip("Položaj očiju vozača u odnosu na tlo modela (kao u Blenderu; lijevi volan: x je negativan).")]
    public Vector3 eyeLocalPos = new Vector3(-0.36f, 1.18f, -0.11f);
    [Tooltip("Nagib kamere prema dolje (stupnjevi).")]
    public float eyePitch = 4f;
    [Tooltip("Sakrij staru kocku karoserije i zamijeni collider.")]
    public bool replaceLegacyBody = true;
    [Tooltip("Dodaj blago svjetlo u kabini (vidljivost instrumenata noću).")]
    public bool interiorLight = true;
    [Tooltip("Sakrij stakla vanjske karoserije - iz kabine se gleda direktno van (bez plavog sloja).")]
    public bool hideExteriorGlass = true;
    [Tooltip("Ukloni gornju plohu karoserije iznad kabine - model je pun do linije prozora " +
             "i inače prekriva ploču s instrumentima, volan i sjedala.")]
    public bool openCabinTop = true;
    [Tooltip("Brzinomjer i okretomjer s kazaljkama na mjestu brojčanika iz modela.")]
    public bool buildInstruments = true;

    [Header("Retrovizori, ekran, obloge")]
    [Tooltip("Vanjski i unutarnji retrovizor s pravom slikom (kamera u RenderTexture).")]
    public bool buildMirrors = true;
    [Tooltip("Središnji ekran prikazuje navigaciju (karta odozgo).")]
    public bool buildNavScreen = true;
    [Tooltip("Obloge stupova, prozorske daske, bočne letve krova i stropna obloga.")]
    public bool buildBodyTrims = true;
    [Tooltip("Kut pogleda lijevo/desno tipkama Q/E (stupnjevi) - npr. za desni retrovizor.")]
    public float glanceAngle = 60f;
    [Tooltip("Brzina okretanja glave (stupnjevi/s).")]
    public float glanceSpeed = 300f;
    float glanceYaw;

    [Header("Volan")]
    [Tooltip("Koliko se volan okrene po 1° skretanja kotača (5 = puni zakret ~190°).")]
    public float steerToWheel = 5f;
    [Tooltip("Najveća brzina okretanja volana (stupnjevi/s) - tipkovnica zakreće kotače naglo, " +
             "volan to prati glatko.")]
    public float maxWheelTurnSpeed = 360f;
    float wheelVisualAngle;
    [Tooltip("Zamijeni volan iz modela vlastitim (model ima volan nagnut naopako i predebeo obruč).")]
    public bool rebuildSteeringWheel = true;
    [Tooltip("Nagib volana od okomice (stupnjevi) - gornji rub dalje od vozača.")]
    public float steeringTilt = 24f;
    [Tooltip("Debljina obruča volana (m).")]
    public float rimThickness = 0.032f;
    [Tooltip("Koliko se kućište iznad instrumenata podigne (m) da ne skriva brojčanike.")]
    public float clusterHoodRaise = 0.03f;

    [Header("Sudari")]
    [Tooltip("Kutija za sudare (Body) se pri pokretanju raširi preko cijelog vidljivog modela " +
             "(kotači, naplatci, lukovi) - ništa vidljivo ne smije ući u zid. Retrovizori imaju svoje collidere.")]
    public bool fitCollisionToModel = true;
    Material wheelMat;
    Mesh wheelRimMesh;
    [Tooltip("Ako se volan vrti u krivom smjeru, postavi -1.")]
    public float wheelSign = 1f;

    [Header("Kazaljka brzinomjera")]
    public float needleMaxAngle = 240f;
    public float needleMaxSpeed = 200f;
    [Tooltip("Ako kazaljka ide u krivom smjeru, postavi na 1.")]
    public float needleSign = -1f;

    [Header("Podešavanje pogleda u Play modeu")]
    [Tooltip("Tipke: I/K visina, J/L naprijed-natrag, U/O lijevo-desno, zarez/točka nagib, P ispiše vrijednosti.")]
    public bool runtimeTuning = true;

    [Header("Boje")]
    public Color bodyColor = new Color(0.13f, 0.20f, 0.34f);
    public Color interiorColor = new Color(0.085f, 0.085f, 0.095f);

    Transform steeringWheel;
    Transform speedNeedle;
    Quaternion wheelBaseRot = Quaternion.identity;
    bool usingModel;

    readonly List<Material> ownedMaterials = new List<Material>();
    Material bodyMat, interiorMat, softMat, chromeMat, tyreMat, glassMat, screenMat, gaugeMat, needleMat, plateMat;
    GameObject interiorLightGo;
    Mesh ownedMesh, liningMesh;

    // Rezervni interijer iz primitiva.
    Transform fallbackDash, fallbackWheelPivot, fallbackWheelVisual;
    Quaternion fallbackWheelRot = Quaternion.identity;

    void Start()
    {
        if (car == null) car = GetComponentInParent<CarController>();
        if (mount == null)
        {
            var cam = GetComponentInChildren<Camera>();
            mount = cam != null ? cam.transform : transform;
        }
        if (car == null)
            Debug.LogWarning("Cockpit: nema CarController reference - volan i kazaljka se neće kretati.");

        BuildMaterials();
        if (car != null) modelOffset = new Vector3(0f, PhysicsGroundY(), 0f);
        ApplyCameraPose();

        usingModel = BuildFromModels();
        if (!usingModel)
        {
            Debug.LogWarning("Cockpit: modeli nisu pronađeni u Resources - koristim jednostavan interijer.");
            BuildFallback();
        }
    }

    void Update()
    {
        if (runtimeTuning) TuningInput();
        UpdateGlance();
        ApplyCameraPose();

        if (car == null) return;

        if (usingModel)
        {
            if (steeringWheel != null)
            {
                float target = -car.SteerAngle * steerToWheel * wheelSign;
                wheelVisualAngle = Mathf.MoveTowards(wheelVisualAngle, target, maxWheelTurnSpeed * Time.deltaTime);
                steeringWheel.localRotation = wheelBaseRot * Quaternion.Euler(0f, 0f, wheelVisualAngle);
            }

            if (speedNeedle != null)
            {
                float t = Mathf.Clamp01(car.SpeedKmh / Mathf.Max(1f, needleMaxSpeed));
                speedNeedle.localRotation = Quaternion.Euler(0f, t * needleMaxAngle * needleSign, 0f);
            }
        }
        else
        {
            if (fallbackDash != null)
                fallbackDash.localPosition = new Vector3(0f, eyeLocalPos.y - 0.22f, eyeLocalPos.z + 0.55f);

            if (fallbackWheelPivot != null)
                fallbackWheelPivot.localRotation = fallbackWheelRot *
                    Quaternion.Euler(0f, -car.SteerAngle * steerToWheel * wheelSign, 0f);
        }
    }

    // Podešavanje položaja očiju uživo - da se pogled može namjestiti bez reloadanja.
    // Shift = krupniji korak (5 cm).
    void TuningInput()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        float step = (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) ? 0.05f : 0.01f;

        if (kb.iKey.wasPressedThisFrame) eyeLocalPos.y += step;
        if (kb.kKey.wasPressedThisFrame) eyeLocalPos.y -= step;
        if (kb.lKey.wasPressedThisFrame) eyeLocalPos.z += step;
        if (kb.jKey.wasPressedThisFrame) eyeLocalPos.z -= step;
        if (kb.oKey.wasPressedThisFrame) eyeLocalPos.x += step;
        if (kb.uKey.wasPressedThisFrame) eyeLocalPos.x -= step;
        if (kb.commaKey.wasPressedThisFrame) eyePitch += 1f;
        if (kb.periodKey.wasPressedThisFrame) eyePitch -= 1f;

        if (kb.digit7Key.wasPressedThisFrame) interiorEuler.x -= 90f;
        if (kb.digit8Key.wasPressedThisFrame) interiorEuler.x += 90f;
        if (kb.digit9Key.wasPressedThisFrame) exteriorEuler.x -= 90f;
        if (kb.digit0Key.wasPressedThisFrame) exteriorEuler.x += 90f;

        ApplyModelRotations();

        if (kb.pKey.wasPressedThisFrame)
            Debug.Log($"[Cockpit] POGLED eye=({eyeLocalPos.x:F3}, {eyeLocalPos.y:F3}, {eyeLocalPos.z:F3}) " +
                      $"pitch={eyePitch:F1} interiorEuler={interiorEuler} exteriorEuler={exteriorEuler}");
    }

    Transform interiorRoot;
    Transform exteriorRoot;

    // Interijer i karoserija napravljeni su u Blenderu u ISTOM koordinatnom sustavu:
    // ishodište = tlo ispod sredine auta. Fizika auta ima ishodište u visini osovina,
    // pa oba modela pomičemo za isti pomak (modelOffset) - tako su međusobno usklađeni
    // i sjede na kotačima (WheelColliderima).
    Vector3 modelOffset;

    // Kotači iz modela karoserije - vrte se i skreću prema WheelColliderima.
    struct ModelWheel
    {
        public Transform t;
        public WheelCollider wc;
        public Quaternion rotOffset;
    }
    readonly List<ModelWheel> modelWheels = new List<ModelWheel>();
    Rigidbody carBody;

    Vector3 appliedInteriorEuler = new Vector3(float.NaN, 0f, 0f);
    Vector3 appliedExteriorEuler = new Vector3(float.NaN, 0f, 0f);

    // Primjenjuje orijentaciju modela kad se promijeni (start ili tipke 7/8/9/0)
    // i ponovno postavlja oba modela na fizikalno tlo.
    public void ApplyModelRotations()
    {
        bool changed = false;
        if (interiorRoot != null && interiorEuler != appliedInteriorEuler)
        {
            interiorRoot.localScale = Vector3.one;
            interiorRoot.localRotation = Quaternion.Euler(interiorEuler);
            appliedInteriorEuler = interiorEuler;
            MirrorInteriorIfNeeded();
            changed = true;
        }
        if (exteriorRoot != null && exteriorEuler != appliedExteriorEuler)
        {
            exteriorRoot.localRotation = Quaternion.Euler(exteriorEuler);
            exteriorRoot.localScale = mirrorExterior ? new Vector3(-1f, 1f, 1f) : Vector3.one;
            appliedExteriorEuler = exteriorEuler;
            changed = true;
        }
        if (changed) PlaceModels();
    }

    // Oči vozača su zadane u odnosu na tlo modela (kao u Blenderu), ne na fiziku.
    void ApplyCameraPose()
    {
        if (mount == null) return;
        mount.localPosition = modelOffset + eyeLocalPos;
        mount.localRotation = Quaternion.Euler(eyePitch, glanceYaw, 0f);
    }

    // ------------------------------------------------------------------
    // Fizika: gdje je tlo i gdje su kotači u prostoru auta
    // ------------------------------------------------------------------
    WheelCollider[] Colliders() =>
        new[] { car.frontLeft, car.frontRight, car.rearLeft, car.rearRight };

    // Središte kotača kad ovjes miruje (targetPosition), u lokalnom prostoru auta.
    Vector3 RestWheelCenter(WheelCollider wc)
    {
        Vector3 anchor = car.transform.InverseTransformPoint(wc.transform.TransformPoint(wc.center));
        return anchor + Vector3.down * (wc.suspensionDistance * (1f - wc.suspensionSpring.targetPosition));
    }

    // Visina tla ispod auta u lokalnom prostoru auta (auto miruje na ovjesu).
    float PhysicsGroundY()
    {
        if (car == null) return 0f;
        foreach (var wc in Colliders())
            if (wc != null) return RestWheelCenter(wc).y - wc.radius;
        return 0f;
    }

    // ------------------------------------------------------------------
    // Modeli iz Blendera
    // ------------------------------------------------------------------
    bool BuildFromModels()
    {
        var interiorPrefab = Resources.Load<GameObject>(interiorResource);
        if (interiorPrefab == null) return false;

        // Model ide u prazan "držač": Unity uvozi Blender FBX s rotacijom i skalom
        // (x100) na korijenu modela - to ne smijemo prepisati, inače je model
        // zakrenut ili 100x manji. Svu orijentaciju i pomak radimo na držaču.
        interiorRoot = MakeHolder("Interior");
        var interior = Instantiate(interiorPrefab, interiorRoot);
        MapInteriorMaterials(interiorRoot);

        steeringWheel = FindDeep(interiorRoot, "SteeringWheel");
        if (steeringWheel != null) wheelBaseRot = steeringWheel.localRotation;
        speedNeedle = FindDeep(interiorRoot, "SpeedNeedle");
        LogMaterialNames(interior, "interijera");

        var exteriorPrefab = Resources.Load<GameObject>(exteriorResource);
        if (exteriorPrefab != null)
        {
            exteriorRoot = MakeHolder("Exterior");
            var exterior = Instantiate(exteriorPrefab, exteriorRoot);

            var trafficMats = new TrafficCarFactory.Materials
            {
                wheel = tyreMat,
                hub = chromeMat,
                glass = glassMat,          // prozirno, da se iz kabine vidi van
                chassis = interiorMat,
                cargo = plateMat,
                plate = plateMat,
                headlight = chromeMat,
                taillight = chromeMat,
            };
            TrafficCarFactory.ApplyImportedMaterials(exterior, bodyMat, trafficMats);
            // "Underbody" (0.34-0.50 m) viri iznad poda kabine (0.44 m) i iznutra izgleda
            // kao pogled ispod auta. Izvana se ionako ne vidi (ispod je lima) - skrivamo ga.
            HideByPrefix(exterior.transform, "Underbody");
            if (hideExteriorGlass) HideRenderersWithMaterial(exterior, glassMat);
        }

        // Orijentacija iz same geometrije - neovisno o tome kako je Unity uvezao FBX.
        if (autoOrient)
        {
            if (exteriorRoot != null) exteriorEuler = BestEuler(exteriorRoot, ScoreExterior, exteriorEuler);
            interiorEuler = BestEuler(interiorRoot, ScoreInterior, interiorEuler);
        }
        ApplyModelRotations();

        if (exteriorRoot != null && openCabinTop) OpenCabinTop();
        AdjustClusterHood();
        if (rebuildSteeringWheel) BuildSteeringWheel();
        if (buildInstruments) BuildInstruments();
        if (exteriorRoot != null && buildBodyTrims) BuildBodyTrims();
        if (exteriorRoot != null && buildMirrors) BuildMirrors();
        if (buildNavScreen) BuildNavScreen();
        if (exteriorRoot != null) SetupModelWheels();
        if (exteriorRoot != null && fitCollisionToModel) FitCollisionToModel();
        car.ApplyBodyPhysics();   // i novi collideri (retrovizori) kližu uz zidove
        if (replaceLegacyBody) ReplaceLegacyBody();
        if (interiorLight) CreateInteriorLight();
        IsolateCabinLighting();

        Debug.Log($"[Cockpit] modeli: interiorEuler={interiorEuler} exteriorEuler={exteriorEuler} " +
                  $"pomak={modelOffset.ToString("F2")} tlo={PhysicsGroundY():F2} kotači modela={modelWheels.Count}");
        return true;
    }

    // Karoserija iz Blendera je PUNO tijelo do linije prozora - njezina gornja ploha
    // iznad kabine prekriva ploču s instrumentima, volan i sjedala. Uklanjamo samo
    // trokute te plohe (između dna vjetrobrana i dna stražnjeg stakla, okrenute
    // prema gore); bokovi i vrata ostaju.
    void OpenCabinTop()
    {
        MeshFilter body = null, windshield = null, rearGlass = null;
        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (n == "Body") body = mf;
            else if (n == "Windshield") windshield = mf;
            else if (n == "RearGlass") rearGlass = mf;
        }
        if (body == null || body.sharedMesh == null || windshield == null || rearGlass == null)
        {
            Debug.LogWarning("[Cockpit] Body/Windshield/RearGlass nisu pronađeni - kabina ostaje zatvorena.");
            return;
        }
        if (!body.sharedMesh.isReadable)
        {
            Debug.LogWarning("[Cockpit] mesh karoserije nije čitljiv - uključi Read/Write na Exterior.fbx.");
            return;
        }

        Bounds ws = TrafficCarFactory.LocalBounds(windshield.gameObject, car.transform);
        Bounds rg = TrafficCarFactory.LocalBounds(rearGlass.gameObject, car.transform);
        const float eps = 0.06f;
        float zMin = Mathf.Min(ws.min.z, rg.min.z) - eps;
        float zMax = Mathf.Max(ws.max.z, rg.max.z) + eps;
        float yMin = Mathf.Min(ws.min.y, rg.min.y) - 0.12f;   // linija prozora

        Mesh mesh = Instantiate(body.sharedMesh);
        mesh.name = body.sharedMesh.name + "_OpenCabin";
        ownedMesh = mesh;

        Vector3[] v = mesh.vertices;
        Matrix4x4 toCar = car.transform.worldToLocalMatrix * body.transform.localToWorldMatrix;
        bool flipped = toCar.determinant < 0f;
        var p = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++) p[i] = toCar.MultiplyPoint3x4(v[i]);

        int removed = 0;
        float ySum = 0f;
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] tris = mesh.GetTriangles(sub);
            var keep = new List<int>(tris.Length);
            for (int t = 0; t < tris.Length; t += 3)
            {
                Vector3 a = p[tris[t]], b = p[tris[t + 1]], c = p[tris[t + 2]];
                Vector3 nrm = Vector3.Cross(b - a, c - a).normalized;
                if (flipped) nrm = -nrm;

                bool inCabin =
                    a.z > zMin && a.z < zMax && b.z > zMin && b.z < zMax && c.z > zMin && c.z < zMax &&
                    a.y > yMin && b.y > yMin && c.y > yMin;
                bool facingUp = Mathf.Abs(nrm.y) > 0.5f;

                if (inCabin && facingUp) { removed++; ySum += a.y + b.y + c.y; continue; }
                keep.Add(tris[t]); keep.Add(tris[t + 1]); keep.Add(tris[t + 2]);
            }
            mesh.SetTriangles(keep, sub);
        }
        body.sharedMesh = mesh;
        AddBodyLining(body, mesh);
        if (removed > 0)
            AddCabinPanels(TrafficCarFactory.LocalBounds(body.gameObject, car.transform), ySum / (removed * 3f), ws, rg);
        Debug.Log($"[Cockpit] kabina otvorena: uklonjeno {removed} trokuta s vrha karoserije " +
                  $"(z {zMin:F2}..{zMax:F2}, y > {yMin:F2}).");
    }

    // Karoserija je iznutra šuplja - nakon otvaranja vrha kroz kabinu bi se vidjeli
    // kotači i cesta. Zatvaramo je tamnim pločama: tepih, zid ispod ploče s
    // instrumentima, poklopac ispred vjetrobrana, polica iza stražnjeg sjedala i
    // kućišta stražnjih kotača (kotači zadiru u kabinu).
    void AddCabinPanels(Bounds body, float yTop, Bounds ws, Bounds rg)
    {
        float xHalf = Mathf.Min(-body.min.x, body.max.x) - 0.03f;
        float floorY = body.min.y + 0.012f;

        float dashFront = ws.max.z - 0.15f, dashBottom = floorY + 0.35f;
        bool hasDash = false;
        foreach (var n in new[] { "Dashboard", "DashTop", "DashLip" })
            if (TryNamedBounds(interiorRoot, n, out Bounds b))
            {
                dashFront = hasDash ? Mathf.Max(dashFront, b.max.z) : b.max.z;
                if (n == "Dashboard") dashBottom = b.min.y;
                hasDash = true;
            }

        float rearWall = rg.min.z + 0.40f;
        if (TryNamedBounds(interiorRoot, "RearBenchBack", out Bounds bench)) rearWall = bench.min.z;

        // Tepih preko dna karoserije (inače se vidi plavi lim ispod sjedala).
        Panel("CabinCarpet", new Vector3(-xHalf, floorY - 0.01f, rearWall - 0.02f),
              new Vector3(xHalf, floorY, dashFront + 0.02f), softMat);
        // Zid ispod ploče s instrumentima - prema prednjim kotačima.
        // Do poklopca (yTop) - inače se između vrha ploče i poklopca vidi motorni prostor.
        Panel("CabinFirewall", new Vector3(-xHalf, floorY - 0.01f, dashFront - 0.02f),
              new Vector3(xHalf, yTop - 0.005f, dashFront), interiorMat);
        // Poklopac između ploče i dna vjetrobrana.
        Panel("CabinCowl", new Vector3(-xHalf, yTop - 0.03f, dashFront - 0.06f),
              new Vector3(xHalf, yTop - 0.005f, ws.max.z + 0.03f), interiorMat);
        // Zid iza stražnjeg sjedala i polica ispod stražnjeg stakla.
        Panel("CabinRearWall", new Vector3(-xHalf, floorY - 0.01f, rearWall - 0.02f),
              new Vector3(xHalf, yTop - 0.005f, rearWall), interiorMat);
        Panel("CabinShelf", new Vector3(-xHalf, yTop - 0.03f, rg.min.z - 0.03f),
              new Vector3(xHalf, yTop - 0.005f, rearWall), interiorMat);

        // Kućišta kotača koji zadiru u kabinu (između zida ispod ploče i stražnjeg zida).
        foreach (var wc in Colliders())
        {
            if (wc == null) continue;
            Vector3 c = RestWheelCenter(wc);
            float zMin = c.z - wc.radius - 0.05f, zMax = c.z + wc.radius + 0.05f;
            if (zMax < rearWall + 0.02f || zMin > dashFront - 0.02f) continue;          // izvan kabine
            float inner = Mathf.Abs(c.x) - 0.16f;
            float sign = Mathf.Sign(c.x);
            Vector3 a = new Vector3(sign * inner, floorY - 0.01f, Mathf.Max(zMin, rearWall + 0.003f));
            Vector3 b = new Vector3(sign * xHalf, c.y + wc.radius + 0.05f, Mathf.Min(zMax, dashFront));
            Panel("WheelHouse_" + wc.name, Vector3.Min(a, b), Vector3.Max(a, b), interiorMat);
        }
    }

    // Podstava karoserije: isti mesh s obrnutim trokutima i tamnim materijalom.
    // Izvana je nevidljiva (stražnje plohe), a iznutra pokriva lim.
    void AddBodyLining(MeshFilter body, Mesh source)
    {
        Mesh lining = Instantiate(source);
        lining.name = source.name + "_Lining";
        for (int sub = 0; sub < lining.subMeshCount; sub++)
        {
            int[] t = lining.GetTriangles(sub);
            for (int i = 0; i < t.Length; i += 3) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            lining.SetTriangles(t, sub);
        }
        var nrm = lining.normals;
        for (int i = 0; i < nrm.Length; i++) nrm[i] = -nrm[i];
        lining.normals = nrm;
        liningMesh = lining;

        var go = new GameObject("BodyLining");
        go.transform.SetParent(body.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = lining;
        var mats = new Material[lining.subMeshCount];
        for (int i = 0; i < mats.Length; i++) mats[i] = interiorMat;
        var lr = go.AddComponent<MeshRenderer>();
        lr.sharedMaterials = mats;
        // Podstava leži točno na limu - sjene bi na njoj treperile (lim ionako baca sjenu).
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
    }

    bool TryNamedBounds(Transform root, string objName, out Bounds b)
    {
        b = default;
        if (root == null) return false;
        var t = FindDeep(root, objName);
        if (t == null) return false;
        b = TrafficCarFactory.LocalBounds(t.gameObject, car.transform);
        return true;
    }

    // Kocka bez collidera (collider na djetetu Rigidbodyja bi promijenio težište auta).
    void Panel(string panelName, Vector3 min, Vector3 max, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        DestroyImmediate(go.GetComponent<Collider>());
        go.name = panelName;
        go.transform.SetParent(car.transform, false);
        go.transform.localPosition = (min + max) * 0.5f;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = max - min;
        var rend = go.GetComponent<Renderer>();
        rend.sharedMaterial = mat;
        rend.shadowCastingMode = ShadowCastingMode.Off;   // tanke ploče - bez "shadow acne" uzorka
    }

    // Brzinomjer i okretomjer na mjestu brojčanika iz modela.
    void BuildInstruments()
    {
        if (!TryNamedBounds(interiorRoot, "SpeedGauge", out Bounds sg) ||
            !TryNamedBounds(interiorRoot, "TachGauge", out Bounds tg))
        {
            Debug.LogWarning("[Cockpit] SpeedGauge/TachGauge nisu pronađeni - nema instrumenata.");
            return;
        }

        // Stara (sitna) kazaljka iz modela više ne treba.
        var oldNeedle = FindDeep(interiorRoot, "SpeedNeedleMesh");
        if (oldNeedle != null)
            foreach (var r in oldNeedle.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        speedNeedle = null;
        // Kromirani obruči iz modela su krivo zakrenuti (sijeku brojčanik) - crtamo svoje.
        foreach (var nm in new[] { "SpeedGaugeRim", "TachGaugeRim" })
        {
            var rim = FindDeep(interiorRoot, nm);
            if (rim != null) foreach (var r in rim.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        }

        float radius = 0.5f * Mathf.Min(Mathf.Min(sg.size.x, sg.size.y), Mathf.Min(tg.size.x, tg.size.y)) * 0.97f;
        Vector3 sc = sg.center; sc.z = sg.min.z - 0.003f;   // malo ispred lica, prema vozaču
        Vector3 tc = tg.center; tc.z = tg.min.z - 0.003f;

        var go = new GameObject("InstrumentCluster");
        go.transform.SetParent(car.transform, false);
        var cluster = go.AddComponent<InstrumentCluster>();
        cluster.Build(car, sc, tc, radius, needleMat, chromeMat);
    }

    // ------------------------------------------------------------------
    // Obloge karoserije iznutra
    // ------------------------------------------------------------------
    // Model ima gole grede za stupove (9x9 cm), otvoren gornji rub vrata i procjep
    // između krova i bočnih prozora. Iznutra to izgleda kao "palice" - dodajemo
    // obloge kao u pravom autu: stupovi, prozorska daska, bočne letve krova, stropna obloga.
    void BuildBodyTrims()
    {
        if (!TryNamedBounds(exteriorRoot, "Body", out Bounds body)) return;
        float bodyHalf = Mathf.Min(-body.min.x, body.max.x);
        bool hasWs = TryNamedBounds(exteriorRoot, "Windshield", out Bounds ws);
        bool hasRg = TryNamedBounds(exteriorRoot, "RearGlass", out Bounds rg);
        bool hasRoof = TryNamedBounds(exteriorRoot, "Roof", out Bounds roof);

        ClipDoorSeams();

        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (n.StartsWith("APillar")) PillarTrim(mf, 0.13f);
            else if (n.StartsWith("CPillar")) PillarTrim(mf, 0.17f);
            else if (n.StartsWith("BPillar"))
            {
                Bounds b = TrafficCarFactory.LocalBounds(mf.gameObject, car.transform);
                float s = Mathf.Sign(b.center.x);
                float xi = s > 0f ? b.min.x : b.max.x;               // unutarnja strana stupa
                Vector3 a = new Vector3(xi, b.min.y - 0.05f, b.center.z - 0.075f);
                Vector3 c = new Vector3(xi - s * 0.03f, b.max.y, b.center.z + 0.075f);
                Panel("TrimB_" + n, Vector3.Min(a, c), Vector3.Max(a, c), softMat);
            }
        }

        // Bočni prozori: visina donjeg i gornjeg ruba, vanjski x.
        float sillY = 0f, glassTop = 0f, glassOuter = 0f;
        bool hasSide = false;
        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!mf.gameObject.name.StartsWith("SideGlass")) continue;
            Bounds b = TrafficCarFactory.LocalBounds(mf.gameObject, car.transform);
            sillY = hasSide ? Mathf.Min(sillY, b.min.y) : b.min.y;
            glassTop = hasSide ? Mathf.Max(glassTop, b.max.y) : b.max.y;
            glassOuter = Mathf.Max(glassOuter, Mathf.Max(-b.min.x, b.max.x));
            hasSide = true;
        }
        if (!hasSide || !hasWs || !hasRg) return;

        // Unutarnja strana vrata (obloga vrata iz interijera)
        float doorInner = bodyHalf - 0.09f;
        if (TryNamedBounds(interiorRoot, "DoorCard", out Bounds dc))
            doorInner = Mathf.Min(Mathf.Abs(dc.min.x), Mathf.Abs(dc.max.x));

        for (int side = -1; side <= 1; side += 2)
        {
            // Prozorska daska: zatvara gornji rub vrata od obloge do vanjskog lima.
            // 4 mm ispred obloge vrata - u istoj ravnini bi treperile (z-fighting)
            Vector3 a = new Vector3(side * (doorInner - 0.004f), sillY - 0.11f, rg.min.z);
            Vector3 b = new Vector3(side * (bodyHalf - 0.004f), sillY + 0.012f, ws.max.z);
            Panel(side < 0 ? "WindowSill_L" : "WindowSill_D", Vector3.Min(a, b), Vector3.Max(a, b), interiorMat);

            if (hasRoof)
            {
                // Bočna letva krova - zatvara procjep između krova i gornjeg ruba prozora.
                float roofHalf = Mathf.Min(-roof.min.x, roof.max.x);
                a = new Vector3(side * (roofHalf - 0.03f), glassTop - 0.005f, roof.min.z);
                b = new Vector3(side * (glassOuter + 0.004f), roof.max.y - 0.004f, roof.max.z);
                Panel(side < 0 ? "RoofRail_L" : "RoofRail_D", Vector3.Min(a, b), Vector3.Max(a, b), bodyMat);
            }
        }

        if (hasRoof)
        {
            // Stropna obloga ispod lima krova (iznutra se inače vidi plavi lim).
            float roofHalf = Mathf.Min(-roof.min.x, roof.max.x);
            Panel("Headliner", new Vector3(-roofHalf, roof.min.y - 0.014f, roof.min.z),
                  new Vector3(roofHalf, roof.min.y - 0.003f, roof.max.z), softMat);
        }
    }

    // Spoj vrata (DoorSeam) u modelu ide 13 cm iznad ruba vrata (BeltTrim) - iz kabine
    // se vidi kao okomita "poluga" usred bočnog prozora. Odreži ga na visini ruba vrata.
    void ClipDoorSeams()
    {
        float beltY = float.MaxValue;
        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
            if (mf.gameObject.name.StartsWith("BeltTrim"))
                beltY = Mathf.Min(beltY, TrafficCarFactory.LocalBounds(mf.gameObject, car.transform).min.y);
        if (beltY == float.MaxValue) return;

        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!mf.gameObject.name.StartsWith("DoorSeam")) continue;
            var mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable)
            {
                foreach (var r in mf.GetComponents<Renderer>()) r.enabled = false;   // bez spoja
                continue;
            }
            Matrix4x4 toCar = car.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            Matrix4x4 fromCar = toCar.inverse;
            var verts = mesh.vertices;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 c = toCar.MultiplyPoint3x4(verts[i]);
                if (c.y > beltY) { c.y = beltY; verts[i] = fromCar.MultiplyPoint3x4(c); }
            }
            var copy = Instantiate(mesh);          // ne mijenjaj dijeljeni asset
            copy.vertices = verts;
            copy.RecalculateBounds();
            mf.sharedMesh = copy;
        }
    }

    // Kosi stup (A ili C): ravna obloga s unutarnje strane grede, cijelom duljinom.
    void PillarTrim(MeshFilter mf, float width)
    {
        if (mf.sharedMesh == null || !mf.sharedMesh.isReadable) return;
        Matrix4x4 toCar = car.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
        var verts = mf.sharedMesh.vertices;
        if (verts.Length == 0) return;

        float minY = float.MaxValue, maxY = float.MinValue;
        var p = new Vector3[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            p[i] = toCar.MultiplyPoint3x4(verts[i]);
            minY = Mathf.Min(minY, p[i].y);
            maxY = Mathf.Max(maxY, p[i].y);
        }
        // Krajevi grede: prosjek najnižih i najviših vrhova.
        float cut = (maxY - minY) * 0.25f;
        Vector3 low = Vector3.zero, high = Vector3.zero;
        int nl = 0, nh = 0;
        foreach (var q in p)
        {
            if (q.y < minY + cut) { low += q; nl++; }
            if (q.y > maxY - cut) { high += q; nh++; }
        }
        if (nl == 0 || nh == 0) return;
        low /= nl; high /= nh;

        Vector3 along = high - low;
        Vector3 dir = along.normalized;
        Vector3 inward = new Vector3(-Mathf.Sign((low + high).x), 0f, 0f);
        Vector3 nrm = (inward - dir * Vector3.Dot(inward, dir)).normalized;   // okomito na stup, prema kabini

        const float thick = 0.025f;
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        DestroyImmediate(go.GetComponent<Collider>());
        go.name = "Trim_" + mf.gameObject.name;
        go.transform.SetParent(car.transform, false);
        go.transform.localPosition = (low + high) * 0.5f + nrm * (0.045f + thick * 0.5f);
        go.transform.localRotation = Quaternion.LookRotation(dir, nrm);
        go.transform.localScale = new Vector3(width, thick, along.magnitude + 0.04f);
        var rend = go.GetComponent<Renderer>();
        rend.sharedMaterial = softMat;
        rend.shadowCastingMode = ShadowCastingMode.Off;
    }

    // ------------------------------------------------------------------
    // Retrovizori
    // ------------------------------------------------------------------
    void BuildMirrors()
    {
        Vector3 eye = modelOffset + eyeLocalPos;
        TryNamedBounds(exteriorRoot, "Body", out Bounds body);
        float bodyHalf = Mathf.Min(-body.min.x, body.max.x);

        // Vanjski: veće kućište na mjestu malih kocki iz modela, s pravim staklom.
        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (!n.StartsWith("Mirror")) continue;
            foreach (var r in mf.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            if (n.StartsWith("MirrorArm")) continue;

            Bounds b = TrafficCarFactory.LocalBounds(mf.gameObject, car.transform);
            float s = Mathf.Sign(b.center.x);
            Vector3 c = b.center + new Vector3(s * 0.03f, 0f, -0.01f);
            CarMirror.Create(s < 0f ? "SideMirror_L" : "SideMirror_D", car.transform, c,
                             new Vector2(0.18f, 0.105f), eye, new Vector3(s * 0.13f, -0.03f, -1f),
                             20f, 192, bodyMat, new Vector3(0.20f, 0.125f, 0.07f), true);

            // Nosač od vrata do kućišta
            Vector3 a = new Vector3(s * (bodyHalf - 0.01f), c.y - 0.02f, c.z - 0.02f);
            Vector3 e = new Vector3(s * (Mathf.Abs(c.x) - 0.08f), c.y + 0.02f, c.z + 0.03f);
            Panel("MirrorArm_" + (s < 0f ? "L" : "D"), Vector3.Min(a, e), Vector3.Max(a, e), bodyMat);
        }

        // Unutarnji: malo niže i naprijed od modela, da ga vozač vidi bez dizanja pogleda.
        if (TryNamedBounds(interiorRoot, "RearViewMirror", out Bounds rvm))
        {
            foreach (var nm in new[] { "RearViewMirror", "MirrorGlass", "MirrorStem" })
            {
                var t = FindDeep(interiorRoot, nm);
                if (t != null) foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            }
            Vector3 c = rvm.center + new Vector3(0f, -0.06f, 0.15f);
            CarMirror.Create("RearViewMirror", car.transform, c, new Vector2(0.25f, 0.06f), eye,
                             new Vector3(0f, -0.04f, -1f), 11f, 128, interiorMat, new Vector3(0.27f, 0.075f, 0.035f));

            float roofY = rvm.max.y + 0.08f;
            if (TryNamedBounds(exteriorRoot, "Roof", out Bounds roof)) roofY = roof.min.y;
            Panel("MirrorStem", new Vector3(-0.01f, c.y + 0.03f, c.z - 0.01f),
                  new Vector3(0.01f, roofY, c.z + 0.01f), interiorMat);
        }
    }

    // ------------------------------------------------------------------
    // Središnji ekran (navigacija)
    // ------------------------------------------------------------------
    void BuildNavScreen()
    {
        bool hasBezel = TryNamedBounds(interiorRoot, "ScreenBezel", out Bounds bz);
        if (!hasBezel && !TryNamedBounds(interiorRoot, "Screen", out bz)) return;
        HideByPrefix(interiorRoot, "Screen");   // svjetloplavi ekran iz modela (virio je ispod naše slike)

        // Kućište zaslona: 3 cm ispred ploče, malo veće od okvira iz modela.
        const float depth = 0.03f, border = 0.012f;
        Vector3 min = new Vector3(bz.min.x - 0.005f, bz.min.y - 0.005f, bz.min.z - depth);
        Vector3 max = new Vector3(bz.max.x + 0.005f, bz.max.y + 0.005f, bz.min.z + 0.01f);
        Panel("NavHousing", min, max, interiorMat);

        Vector3 c = new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, min.z - 0.0015f);
        var size = new Vector2(max.x - min.x - 2f * border, max.y - min.y - 2f * border);
        var go = new GameObject("NavScreen");
        var nav = go.AddComponent<NavScreen>();
        nav.Build(car, c, size, needleMat);
    }

    // Pogled lijevo/desno (Q/E ili desni stick) - npr. za desni retrovizor.
    void UpdateGlance()
    {
        float target = DriverInput.Look * glanceAngle;
        glanceYaw = Mathf.MoveTowards(glanceYaw, target, glanceSpeed * Time.deltaTime);
    }

    // ------------------------------------------------------------------
    // Volan
    // ------------------------------------------------------------------
    // Volan iz modela je nagnut naopako (gornji rub prema vozaču, lice prema koljenima,
    // stup ide gore u ploču) i obruč je debeo 3.4 cm. Gradimo vlastiti na istom mjestu:
    // gornji rub nagnut od vozača, tanji obruč, tri kraka, stup ide naprijed-dolje u ploču.
    void BuildSteeringWheel()
    {
        if (!TryNamedBounds(interiorRoot, "SteeringWheel", out Bounds sw)) return;
        Vector3 hubPos = TryNamedBounds(interiorRoot, "WheelHub", out Bounds hb) ? hb.center : sw.center;
        float radius = Mathf.Max(sw.size.x, 0.2f) * 0.5f - rimThickness * 0.5f;   // os obruča

        HideByPrefix(interiorRoot, "SteeringWheel", "WheelHub", "WheelSpoke", "SteeringColumn");

        // Nagnuti volan gornjim rubom ide naprijed - ne smije ući u kućište instrumenata.
        // Ako bi ušao, pomakni cijeli volan prema vozaču.
        float tilt = steeringTilt * Mathf.Deg2Rad;
        float outer = radius + rimThickness * 0.5f;
        if (TryNamedBounds(interiorRoot, "ClusterHood", out Bounds hood) &&
            hubPos.y + outer * Mathf.Cos(tilt) > hood.min.y)
        {
            float topZ = hubPos.z + outer * Mathf.Sin(tilt);
            float shift = topZ + 0.012f - hood.min.z;
            if (shift > 0f) hubPos.z -= shift;
        }

        // Materijali: obruč tamna koža, krakovi i jastuk tamnosiva plastika, srebrni ukrasi.
        if (wheelMat == null)
            wheelMat = Lit("CockpitWheel", new Color(0.085f, 0.08f, 0.078f), smoothness: 0.42f);
        var spokeMat = Lit("CockpitWheelSpoke", new Color(0.16f, 0.165f, 0.175f), smoothness: 0.35f);
        var padMat = Lit("CockpitWheelPad", new Color(0.11f, 0.11f, 0.115f), smoothness: 0.25f);

        var rig = new GameObject("SteeringWheelRig").transform;
        rig.SetParent(car.transform, false);
        rig.localPosition = hubPos;
        float a = steeringTilt * Mathf.Deg2Rad;
        // lokalna +Z = os stupa (naprijed i dolje, dalje od vozača), XY = ravnina volana
        rig.localRotation = Quaternion.LookRotation(new Vector3(0f, -Mathf.Sin(a), Mathf.Cos(a)), Vector3.up);

        var spin = new GameObject("SteeringWheel").transform;
        spin.SetParent(rig, false);

        // obruč (malo deblji dolje i gore nije potrebno - jednolik torus)
        var rim = new GameObject("Rim");
        rim.transform.SetParent(spin, false);
        wheelRimMesh = TorusZ(radius, rimThickness * 0.5f, 64, 14);
        rim.AddComponent<MeshFilter>().sharedMesh = wheelRimMesh;
        rim.AddComponent<MeshRenderer>().sharedMaterial = wheelMat;

        // Jastuk trube (zračni jastuk): zaobljeni "tanjur" malo prema vozaču, s rubom.
        Part(spin, PrimitiveType.Cylinder, "HornPadBase", padMat, new Vector3(0f, -0.004f, 0.006f),
             Quaternion.Euler(90f, 0f, 0f), new Vector3(0.15f, 0.018f, 0.125f));
        Part(spin, PrimitiveType.Sphere, "HornPad", padMat, new Vector3(0f, -0.004f, -0.006f),
             Quaternion.identity, new Vector3(0.138f, 0.112f, 0.03f));
        // Znak na jastuku (srebrni prsten + središte).
        Part(spin, PrimitiveType.Cylinder, "Emblem", chromeMat, new Vector3(0f, 0.004f, -0.021f),
             Quaternion.Euler(90f, 0f, 0f), new Vector3(0.034f, 0.002f, 0.024f));
        Part(spin, PrimitiveType.Cylinder, "EmblemCenter", padMat, new Vector3(0f, 0.004f, -0.0225f),
             Quaternion.Euler(90f, 0f, 0f), new Vector3(0.024f, 0.002f, 0.015f));

        // Krakovi: lijevo, desno (široki, sa srebrnom letvicom) i dolje (dvostruki).
        foreach (float deg in new[] { 0f, 180f })
        {
            float inner = 0.06f, len = radius - inner;
            Vector3 dir = Quaternion.Euler(0f, 0f, deg) * Vector3.right;
            Vector3 mid = dir * (inner + len * 0.5f) + new Vector3(0f, -0.012f, 0.004f);
            Part(spin, PrimitiveType.Cube, "Spoke", spokeMat, mid, Quaternion.Euler(0f, 0f, deg),
                 new Vector3(len, 0.05f, 0.016f));
            Part(spin, PrimitiveType.Cube, "SpokeTrim", chromeMat, mid + new Vector3(0f, 0.008f, -0.009f),
                 Quaternion.Euler(0f, 0f, deg), new Vector3(len * 0.8f, 0.006f, 0.002f));
            // Tipke na kraku (komande na volanu).
            Part(spin, PrimitiveType.Cube, "SpokeButtons", padMat, mid + dir * 0.012f + new Vector3(0f, -0.01f, -0.009f),
                 Quaternion.Euler(0f, 0f, deg), new Vector3(0.03f, 0.018f, 0.003f));
        }
        foreach (float off in new[] { -0.022f, 0.022f })
        {
            float inner = 0.05f, len = radius - inner;
            Part(spin, PrimitiveType.Cube, "SpokeLow", spokeMat, new Vector3(off, -(inner + len * 0.5f), 0.004f),
                 Quaternion.identity, new Vector3(0.022f, len, 0.014f));
        }

        // stup volana - ne vrti se
        var column = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        DestroyImmediate(column.GetComponent<Collider>());
        column.name = "Column";
        column.transform.SetParent(rig, false);
        column.transform.localPosition = new Vector3(0f, 0f, 0.035f + 0.14f);
        column.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        column.transform.localScale = new Vector3(0.065f, 0.14f, 0.065f);
        column.GetComponent<Renderer>().sharedMaterial = interiorMat;

        steeringWheel = spin;
        wheelBaseRot = Quaternion.identity;
    }

    // Kućište iznad instrumenata u modelu visi ispred brojčanika i skriva im gornji dio.
    // Pomakni ga iza lica brojčanika i malo gore (ostaje kao štitnik od sunca).
    void AdjustClusterHood()
    {
        var hood = FindDeep(interiorRoot, "ClusterHood");
        if (hood == null || !TryNamedBounds(interiorRoot, "ClusterHood", out Bounds hb)) return;
        if (!TryNamedBounds(interiorRoot, "SpeedGauge", out Bounds sg)) return;

        float dz = Mathf.Max(0f, sg.min.z + 0.012f - hb.min.z);    // iza lica brojčanika
        float dy = clusterHoodRaise;
        if (dz <= 0f && dy <= 0f) return;
        hood.position += car.transform.TransformVector(new Vector3(0f, dy, dz));
    }

    // Kutija za sudare preko cijelog vidljivog modela (bez retrovizora) - po širini i duljini.
    // Visina kutije ostaje (0.30-1.10 m iznad ceste), da ne zapinje o cestu.
    void FitCollisionToModel()
    {
        var bodyT = car.transform.Find("Body");
        var box = bodyT != null ? bodyT.GetComponent<BoxCollider>() : null;
        if (box == null) return;

        bool any = false;
        Bounds b = new Bounds();
        foreach (var r in exteriorRoot.GetComponentsInChildren<Renderer>(false))
        {
            if (!r.enabled || r.gameObject.name.StartsWith("Mirror")) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x,
                                         (i & 2) == 0 ? mb.min.y : mb.max.y,
                                         (i & 4) == 0 ? mb.min.z : mb.max.z);
                Vector3 p = car.transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                else b.Encapsulate(p);
            }
        }
        if (!any) return;

        const float margin = 0.01f;
        float halfX = Mathf.Max(-b.min.x, b.max.x) + margin;
        float halfZ = Mathf.Max(-b.min.z, b.max.z) + margin;
        // Collider je kocka 1x1x1 skalirana transformom (Body) - mijenjamo širinu i duljinu.
        Vector3 scale = bodyT.localScale;
        Vector3 c = box.center;
        bodyT.localScale = new Vector3(2f * halfX / Mathf.Max(box.size.x, 0.001f), scale.y,
                                       2f * halfZ / Mathf.Max(box.size.z, 0.001f));
        bodyT.localPosition = new Vector3(0f, bodyT.localPosition.y, 0f);
        box.center = new Vector3(0f, c.y, 0f);
        Debug.Log($"[Cockpit] kutija za sudare: širina {2f * halfX:F2} m, duljina {2f * halfZ:F2} m");
    }

    // Dio volana od primitiva (bez collidera, bez sjene).
    static void Part(Transform parent, PrimitiveType type, string name, Material mat,
                     Vector3 localPos, Quaternion localRot, Vector3 scale)
    {
        var go = GameObject.CreatePrimitive(type);
        DestroyImmediate(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void HideByPrefix(Transform root, params string[] prefixes)
    {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var p in prefixes)
                if (r.gameObject.name.StartsWith(p)) { r.enabled = false; break; }
    }

    // Torus oko lokalne osi Z (u ravnini XY), trokuti okrenuti prema van.
    static Mesh TorusZ(float major, float minor, int seg, int segMinor)
    {
        var v = new Vector3[(seg + 1) * (segMinor + 1)];
        var n = new Vector3[v.Length];
        for (int i = 0; i <= seg; i++)
        {
            float u = i * Mathf.PI * 2f / seg;
            Vector3 radial = new Vector3(Mathf.Cos(u), Mathf.Sin(u), 0f);
            for (int j = 0; j <= segMinor; j++)
            {
                float w = j * Mathf.PI * 2f / segMinor;
                Vector3 off = (radial * Mathf.Cos(w) + Vector3.forward * Mathf.Sin(w));
                v[i * (segMinor + 1) + j] = radial * major + off * minor;
                n[i * (segMinor + 1) + j] = off;
            }
        }
        var t = new List<int>();
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < segMinor; j++)
            {
                int a = i * (segMinor + 1) + j, b = (i + 1) * (segMinor + 1) + j;
                int c = b + 1, d = a + 1;
                OutwardTri(t, v, n, a, b, c);
                OutwardTri(t, v, n, a, c, d);
            }
        var m = new Mesh { name = "SteeringRim", vertices = v, normals = n, triangles = t.ToArray() };
        m.RecalculateBounds();
        return m;
    }

    // U Unityju je lice trokuta na strani cross(b-a, c-a) - okreni ga prema normali.
    static void OutwardTri(List<int> t, Vector3[] v, Vector3[] n, int i0, int i1, int i2)
    {
        Vector3 f = Vector3.Cross(v[i1] - v[i0], v[i2] - v[i0]);
        if (Vector3.Dot(f, n[i0] + n[i1] + n[i2]) < 0f) { int tmp = i1; i1 = i2; i2 = tmp; }
        t.Add(i0); t.Add(i1); t.Add(i2);
    }

    Transform MakeHolder(string holderName)
    {
        var t = new GameObject(holderName).transform;
        t.SetParent(car.transform, false);
        t.localPosition = Vector3.zero;
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        return t;
    }

    // Isprobaj svih 24 "pravokutnih" orijentacija i uzmi onu s najboljim rezultatom.
    Vector3 BestEuler(Transform root, System.Func<Transform, float> score, Vector3 fallback)
    {
        Vector3 best = fallback;
        float bestScore = float.MinValue;
        var seen = new List<Quaternion>();
        Vector3 oldScale = root.localScale;
        root.localScale = Vector3.one;

        for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
                for (int z = 0; z < 4; z++)
                {
                    Vector3 e = new Vector3(x * 90f, y * 90f, z * 90f);
                    Quaternion q = Quaternion.Euler(e);
                    bool dup = false;
                    foreach (var s in seen)
                        if (Quaternion.Angle(s, q) < 1f) { dup = true; break; }
                    if (dup) continue;
                    seen.Add(q);

                    root.localRotation = q;
                    float sc = score(root);
                    if (sc > bestScore) { bestScore = sc; best = e; }
                }

        root.localScale = oldScale;
        if (bestScore <= float.MinValue) Debug.LogWarning($"[Cockpit] {root.name}: orijentacija nije prepoznata, ostaje {fallback}");
        return best;
    }

    // Karoserija: krov iznad kotača, vjetrobran ispred stražnjeg stakla (+Z = naprijed),
    // kotači u ravnini i auto dulji po Z nego po X.
    float ScoreExterior(Transform root)
    {
        var tyres = TyrePositions(root);
        if (tyres.Count < 4) return float.MinValue;

        Vector3 avg = Vector3.zero;
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        foreach (var p in tyres) { avg += p; min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        avg /= tyres.Count;

        float s = 0f;
        if (Anchor(root, n => n == "Roof", out Vector3 roof)) s += roof.y - avg.y;
        if (Anchor(root, n => n == "Windshield", out Vector3 front) &&
            Anchor(root, n => n == "RearGlass", out Vector3 back))
            s += front.z - back.z;
        s += (max.z - min.z) - (max.x - min.x);
        s -= 2f * (max.y - min.y);
        return s;
    }

    // Interijer: krov iznad poda, ploča s instrumentima ispred sjedala (+Z = naprijed).
    float ScoreInterior(Transform root)
    {
        float s = 0f;
        bool any = false;
        if (Anchor(root, n => n == "RoofLiner", out Vector3 roof) &&
            Anchor(root, n => n == "Floor", out Vector3 floor))
        { s += roof.y - floor.y; any = true; }
        if (Anchor(root, n => n == "Dashboard", out Vector3 dash) &&
            Anchor(root, n => n.StartsWith("SeatBase"), out Vector3 seat))
        { s += dash.z - seat.z; any = true; }
        return any ? s : float.MinValue;
    }

    // Volan mora biti s vozačeve strane (lijevo, x < 0). Ako nije, model je uvezen
    // zrcaljen - zrcalimo ga po X.
    void MirrorInteriorIfNeeded()
    {
        bool mirror = mirrorInterior;
        if (autoOrient && steeringWheel != null)
        {
            Vector3 wp = car.transform.InverseTransformPoint(steeringWheel.position);
            mirror = (wp.x > 0f) != mirrorInterior;
        }
        interiorRoot.localScale = mirror ? new Vector3(-1f, 1f, 1f) : Vector3.one;
    }

    // Postavi oba modela tako da kotači modela sjednu točno na WheelCollidere.
    void PlaceModels()
    {
        Vector3 offset = new Vector3(0f, PhysicsGroundY(), 0f);

        if (exteriorRoot != null)
        {
            exteriorRoot.localPosition = Vector3.zero;
            var tyres = TyrePositions(exteriorRoot);
            var cols = Colliders();
            int n = 0;
            Vector3 colAvg = Vector3.zero;
            foreach (var wc in cols)
                if (wc != null) { colAvg += RestWheelCenter(wc); n++; }

            if (modelWheels.Count > 0)
            {
                // Kotači se već vrte po fizici - zadrži postojeći pomak.
                offset = modelOffset;
            }
            else if (tyres.Count >= 4 && n > 0)
            {
                Vector3 tyreAvg = Vector3.zero;
                foreach (var p in tyres) tyreAvg += p;
                tyreAvg /= tyres.Count;
                offset = colAvg / n - tyreAvg;
            }
            else
            {
                // Bez prepoznatih kotača: dno modela na tlo.
                Bounds b = TrafficCarFactory.LocalBounds(exteriorRoot.gameObject, car.transform);
                offset = new Vector3(0f, PhysicsGroundY() - b.min.y, 0f);
            }
            exteriorRoot.localPosition = offset;
        }

        // Interijer dijeli ishodište s karoserijom (isti Blender sustav).
        if (interiorRoot != null) interiorRoot.localPosition = offset;

        modelOffset = offset;
        if (interiorLightGo != null)
            interiorLightGo.transform.localPosition = modelOffset + new Vector3(0f, 1.25f, 0.10f);
        ApplyCameraPose();
    }

    // Kotači modela imaju pivot u središtu kotača: vrtimo ih po WheelColliderima,
    // a primitivne kotače (WheelMesh_*) skrivamo.
    void SetupModelWheels()
    {
        modelWheels.Clear();
        carBody = car.GetComponent<Rigidbody>();

        var tyres = TyreTransforms(exteriorRoot);
        if (tyres.Count < 4) return;

        // Naplatci prate svoju gumu.
        foreach (var mf in exteriorRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            string name = mf.gameObject.name;
            if (!name.StartsWith("Wheel_") || !name.EndsWith("_Rim")) continue;
            string tyreName = name.Substring(0, name.Length - "_Rim".Length);
            foreach (var t in tyres)
                if (t.name == tyreName) { mf.transform.SetParent(t, true); break; }
        }

        var free = new List<Transform>(tyres);
        foreach (var wc in Colliders())
        {
            if (wc == null || free.Count == 0) continue;
            Vector3 c = RestWheelCenter(wc);
            Transform nearest = null;
            float bestD = float.MaxValue;
            foreach (var t in free)
            {
                Vector3 p = car.transform.InverseTransformPoint(t.position);
                float d = new Vector2(p.x - c.x, p.z - c.z).sqrMagnitude;
                if (d < bestD) { bestD = d; nearest = t; }
            }
            free.Remove(nearest);
            modelWheels.Add(new ModelWheel
            {
                t = nearest,
                wc = wc,
                rotOffset = Quaternion.Inverse(car.transform.rotation) * nearest.rotation,
            });
        }

        foreach (var wv in car.GetComponentsInChildren<WheelVisual>(true))
        {
            var r = wv.GetComponent<Renderer>();
            if (r != null) r.enabled = false;
            wv.enabled = false;
        }
    }

    void LateUpdate()
    {
        if (modelWheels.Count == 0 || carBody == null) return;

        // Poza kotača je u fizikalnom prostoru (bez interpolacije) - prebacimo je u
        // lokalni prostor auta pa nazad preko interpoliranog Transforma, da kotači
        // ne trzaju u odnosu na karoseriju.
        Quaternion invBody = Quaternion.Inverse(carBody.rotation);
        foreach (var mw in modelWheels)
        {
            mw.wc.GetWorldPose(out Vector3 pos, out Quaternion rot);
            Vector3 lp = invBody * (pos - carBody.position);
            Quaternion lr = invBody * rot;
            mw.t.SetPositionAndRotation(car.transform.TransformPoint(lp),
                                        car.transform.rotation * lr * mw.rotOffset);
        }
    }

    // Gume iz modela: Wheel_0_L, Wheel_1_D... (bez naplataka *_Rim).
    static List<Transform> TyreTransforms(Transform root)
    {
        var list = new List<Transform>();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (n.StartsWith("Wheel_") && !n.EndsWith("_Rim")) list.Add(mf.transform);
        }
        return list;
    }

    List<Vector3> TyrePositions(Transform root)
    {
        var list = new List<Vector3>();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            string n = mf.gameObject.name;
            if (!n.StartsWith("Wheel_") || n.EndsWith("_Rim") || mf.sharedMesh == null) continue;
            list.Add(car.transform.InverseTransformPoint(mf.transform.TransformPoint(mf.sharedMesh.bounds.center)));
        }
        return list;
    }

    // Prosječno središte svih meshova čije ime zadovoljava uvjet (prostor auta).
    bool Anchor(Transform root, System.Func<string, bool> match, out Vector3 pos)
    {
        pos = Vector3.zero;
        int n = 0;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || !match(mf.gameObject.name)) continue;
            pos += car.transform.InverseTransformPoint(mf.transform.TransformPoint(mf.sharedMesh.bounds.center));
            n++;
        }
        if (n > 0) pos /= n;
        return n > 0;
    }

    static void HideRenderersWithMaterial(GameObject model, Material material)
    {
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            if (r.sharedMaterial == material) r.enabled = false;
    }

    // Stara kocka karoserije se samo VIZUALNO sakrije - njezin collider ostaje
    // netaknut jer je s njim fizika auta dokazano stabilna. Dodavanje novog
    // collidera na korijen unosilo je dodatne kontakte i prevrtalo vozilo.
    void ReplaceLegacyBody()
    {
        var body = car.transform.Find("Body");
        if (body == null) return;

        var rend = body.GetComponent<Renderer>();
        if (rend != null) rend.enabled = false;
    }

    // Rendering layer kabine. Svjetla drugih vozila i vlastita prednja svjetla nemaju sjene,
    // pa bi kroz karoseriju osvjetljavala unutrašnjost (mrlje u prostoru za noge koje
    // trepere u prolazu). Auto igrača je zato na svom sloju: osvjetljavaju ga samo
    // sunce/mjesec (directional) i svjetlo kabine. Traži "Rendering Layers" u URP assetu
    // (PC_RPAsset: m_SupportsLightLayers = 1).
    public const int CabinRenderingLayer = 1 << 1;

    void IsolateCabinLighting()
    {
        foreach (var r in car.GetComponentsInChildren<Renderer>(true))
            r.renderingLayerMask = (uint)CabinRenderingLayer;
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional) l.renderingLayerMask |= CabinRenderingLayer;
        if (interiorLightGo != null) interiorLightGo.GetComponent<Light>().renderingLayerMask = CabinRenderingLayer | 1;
    }

    void CreateInteriorLight()
    {
        if (interiorLightGo != null) return;
        interiorLightGo = new GameObject("InteriorLight");
        interiorLightGo.transform.SetParent(car.transform, false);
        interiorLightGo.transform.localPosition = modelOffset + new Vector3(0f, 1.25f, 0.10f);

        var light = interiorLightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 4.5f;
        light.intensity = 0.14f;
        light.color = new Color(1f, 0.95f, 0.88f);
        light.shadows = LightShadows.None;
        // Danju kroz prozore ulazi svjetlo neba - svjetlo kabine tada jače (samo sloj kabine).
        interiorLightGo.AddComponent<CabinFillLight>().nightIntensity = light.intensity;
    }

    // Materijali interijera mapiraju se po imenu iz Blenderovog izvoza.
    void LogMaterialNames(GameObject model, string label)
    {
        var names = new List<string>();
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            if (r.sharedMaterial != null && !names.Contains(r.sharedMaterial.name))
                names.Add(r.sharedMaterial.name);
        Debug.Log($"[Cockpit] materijali {label}: {string.Join(", ", names)}");
    }

    void MapInteriorMaterials(Transform root)
    {
        foreach (var rend in root.GetComponentsInChildren<Renderer>(true))
        {
            var src = rend.sharedMaterial;
            if (src == null) continue;
            string n = src.name.ToLowerInvariant();

            Material target =
                n.Contains("interiorsoft") ? softMat :
                n.Contains("interior") ? interiorMat :
                n.Contains("chrome") ? chromeMat :
                n.Contains("screen") ? screenMat :
                n.Contains("gauge") ? gaugeMat :
                n.Contains("needle") ? needleMat :
                n.Contains("light") ? screenMat :
                n.Contains("bodyouter") ? bodyMat : null;

            if (target != null) rend.sharedMaterial = target;
        }
    }

    // ------------------------------------------------------------------
    // Rezervni interijer (ako modela nema)
    // ------------------------------------------------------------------
    void BuildFallback()
    {
        fallbackDash = MakePrimitive(PrimitiveType.Cube, "FallbackDashboard");
        fallbackDash.localScale = new Vector3(1.4f, 0.10f, 0.22f);

        fallbackWheelPivot = new GameObject("FallbackWheelPivot").transform;
        fallbackWheelPivot.SetParent(mount, false);
        fallbackWheelPivot.localPosition = new Vector3(-0.36f, -0.22f, 0.5f);
        fallbackWheelRot = Quaternion.Euler(65f, 0f, 0f);
        fallbackWheelPivot.localRotation = fallbackWheelRot;

        fallbackWheelVisual = new GameObject("FallbackWheelVisual").transform;
        fallbackWheelVisual.SetParent(fallbackWheelPivot, false);
        fallbackWheelVisual.localScale = Vector3.one * 0.17f;

        var rim = new GameObject("FallbackWheelRim");
        rim.transform.SetParent(fallbackWheelVisual, false);
        rim.AddComponent<MeshFilter>().sharedMesh = BuildTorus(1f, 0.12f, 24, 10);
        var rend2 = rim.AddComponent<MeshRenderer>();
        rend2.sharedMaterial = chromeMat;
    }

    Transform MakePrimitive(PrimitiveType type, string name)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        go.transform.SetParent(mount, false);
        var rend = go.GetComponent<Renderer>();
        if (rend != null) rend.sharedMaterial = interiorMat;
        return go.transform;
    }

    static Mesh BuildTorus(float major, float minor, int majorSeg, int minorSeg)
    {
        int stride = minorSeg + 1;
        var verts = new Vector3[(majorSeg + 1) * stride];
        var tris = new int[majorSeg * minorSeg * 6];
        int vi = 0;
        for (int i = 0; i <= majorSeg; i++)
        {
            float u = (float)i / majorSeg * Mathf.PI * 2f;
            float cu = Mathf.Cos(u), su = Mathf.Sin(u);
            for (int j = 0; j <= minorSeg; j++)
            {
                float v = (float)j / minorSeg * Mathf.PI * 2f;
                float r = major + minor * Mathf.Cos(v);
                verts[vi++] = new Vector3(r * cu, minor * Mathf.Sin(v), r * su);
            }
        }
        int ti = 0;
        for (int i = 0; i < majorSeg; i++)
            for (int j = 0; j < minorSeg; j++)
            {
                int a = i * stride + j, b = (i + 1) * stride + j;
                int c = (i + 1) * stride + (j + 1), d = i * stride + (j + 1);
                tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                tris[ti++] = a; tris[ti++] = c; tris[ti++] = d;
            }
        var mesh = new Mesh { name = "WheelTorus" };
        mesh.vertices = verts;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ------------------------------------------------------------------
    // Materijali
    // ------------------------------------------------------------------
    void BuildMaterials()
    {
        bodyMat = Lit("Cockpit", bodyColor, metallic: 0.55f, smoothness: 0.72f);
        // Lim je jednostran - iznutra se karoserija vidi kroz tamnu podstavu (BodyLining),
        // a ne kao plavi lim (dvostrani lim je iznutra izgledao kao pogled ispod auta).
        if (bodyMat.HasProperty("_Cull")) bodyMat.SetFloat("_Cull", 2f);   // 2 = Back
        interiorMat = Lit("CockpitInterior", interiorColor, smoothness: 0.15f);
        softMat = Lit("CockpitSoft", new Color(0.115f, 0.115f, 0.125f), smoothness: 0.08f);
        chromeMat = Lit("CockpitChrome", new Color(0.72f, 0.74f, 0.77f), metallic: 0.9f, smoothness: 0.8f);
        tyreMat = Lit("CockpitTyre", new Color(0.05f, 0.05f, 0.055f), smoothness: 0.1f);
        screenMat = Lit("CockpitScreen", new Color(0.03f, 0.05f, 0.08f), emission: new Color(0.12f, 0.38f, 0.6f));
        gaugeMat = Lit("CockpitGauge", new Color(0.03f, 0.03f, 0.04f), smoothness: 0.3f);
        needleMat = Lit("CockpitNeedle", new Color(0.85f, 0.15f, 0.10f), emission: new Color(0.9f, 0.12f, 0.05f));
        plateMat = Lit("CockpitPlate", new Color(0.92f, 0.92f, 0.90f), smoothness: 0.3f);
        glassMat = TransparentLit(new Color(0.55f, 0.65f, 0.72f, 0.16f));
    }

    Material Lit(string name, Color color, float metallic = 0f, float smoothness = 0.45f, Color? emission = null)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var mat = new Material(shader) { name = name, color = color };
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        else if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        if (emission.HasValue && mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
        }
        ownedMaterials.Add(mat);
        return mat;
    }

    // Prozirno staklo (URP Lit, transparentan surface type).
    Material TransparentLit(Color color)
    {
        var mat = Lit("CockpitGlass", color, smoothness: 0.95f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.SetFloat("_Surface", 1f);                                  // 0 = opaque, 1 = transparent
        mat.SetFloat("_Blend", 0f);                                    // alpha blending
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetFloat("_AlphaClip", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.renderQueue = (int)RenderQueue.Transparent;
        return mat;
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    void OnDestroy()
    {
        foreach (var m in ownedMaterials)
            if (m != null) Destroy(m);
        ownedMaterials.Clear();
        if (ownedMesh != null) Destroy(ownedMesh);
        if (liningMesh != null) Destroy(liningMesh);
        if (wheelRimMesh != null) Destroy(wheelRimMesh);
    }
}
