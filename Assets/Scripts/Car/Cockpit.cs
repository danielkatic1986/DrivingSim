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

    [Tooltip("Korekcija orijentacije modela interijera ako FBX nije dobro uvezen (stupnjevi).")]
    public Vector3 interiorEulerOffset = Vector3.zero;
    [Tooltip("Orijentacija modela interijera (stupnjevi) - podesi tipkama 7/8 u Play modeu.")]
    public Vector3 interiorEuler = new Vector3(0f, 0f, 0f);
    [Tooltip("Orijentacija vanjske karoserije (stupnjevi) - podesi tipkama 9/0 u Play modeu.")]
    public Vector3 exteriorEuler = new Vector3(-90f, 0f, 0f);
    [Tooltip("Uključi ako je volan na suprotnoj strani od vozača (model uvezen zrcaljen).")]
    public bool mirrorInterior = false;
    [Tooltip("Isto za vanjsku karoseriju, ako je auto zrcaljen izvana.")]
    public bool mirrorExterior = false;

    [Header("Vozač")]
    [Tooltip("Položaj očiju vozača u lokalnom prostoru auta (lijevi volan: x je negativan).")]
    public Vector3 eyeLocalPos = new Vector3(-0.36f, 1.18f, -0.11f);
    [Tooltip("Nagib kamere prema dolje (stupnjevi).")]
    public float eyePitch = 4f;
    [Tooltip("Sakrij staru kocku karoserije i zamijeni collider.")]
    public bool replaceLegacyBody = true;
    [Tooltip("Dodaj blago svjetlo u kabini (vidljivost instrumenata noću).")]
    public bool interiorLight = true;
    [Tooltip("Sakrij stakla vanjske karoserije - iz kabine se gleda direktno van (bez plavog sloja).")]
    public bool hideExteriorGlass = true;

    [Header("Volan")]
    [Tooltip("Koliko se volan okrene po 1° skretanja kotača.")]
    public float steerToWheel = 10f;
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
        ApplyCameraPose();

        if (car == null) return;

        if (usingModel)
        {
            if (steeringWheel != null)
                steeringWheel.localRotation = wheelBaseRot *
                    Quaternion.Euler(0f, 0f, -car.SteerAngle * steerToWheel * wheelSign);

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

    public void ApplyModelRotations()
    {
        if (interiorRoot != null) interiorRoot.localRotation = Quaternion.Euler(interiorEuler);
        if (exteriorRoot != null)
        {
            exteriorRoot.localRotation = Quaternion.Euler(exteriorEuler);
            Bounds b = TrafficCarFactory.LocalBounds(exteriorRoot.gameObject, car.transform);
            Vector3 p = Vector3.zero;
            p.y = -b.min.y;
            exteriorRoot.localPosition = p;
        }
    }

    void ApplyCameraPose()
    {
        if (mount == null) return;
        mount.localPosition = eyeLocalPos;
        mount.localRotation = Quaternion.Euler(eyePitch, 0f, 0f);
    }

    // ------------------------------------------------------------------
    // Modeli iz Blendera
    // ------------------------------------------------------------------
    bool BuildFromModels()
    {
        var interiorPrefab = Resources.Load<GameObject>(interiorResource);
        if (interiorPrefab == null) return false;

        var interior = Instantiate(interiorPrefab, car.transform);
        interior.name = "Interior";
        interiorRoot = interior.transform;
        interior.transform.localPosition = Vector3.zero;
        interior.transform.localRotation = Quaternion.Euler(interiorEuler);
        bool interiorOk = true;
        if (mirrorInterior)
        {
            interior.transform.localScale = new Vector3(-1f, 1f, 1f);
            Debug.Log("[Cockpit] interijer je zrcaljen (mirrorInterior)");
        }
        MapInteriorMaterials(interior.transform);

        steeringWheel = FindDeep(interior.transform, "SteeringWheel");
        if (steeringWheel != null) wheelBaseRot = steeringWheel.localRotation;
        speedNeedle = FindDeep(interior.transform, "SpeedNeedle");
        LogMaterialNames(interior, "interijera");

        if (!interiorOk)
        {
            Debug.LogWarning("[Cockpit] interijer nije prepoznat - koristim rezervni interijer.");
            Destroy(interior);
            return false;
        }

        var exteriorPrefab = Resources.Load<GameObject>(exteriorResource);
        if (exteriorPrefab != null)
        {
            var exterior = Instantiate(exteriorPrefab, car.transform);
            exterior.name = "Exterior";
            exteriorRoot = exterior.transform;
            exterior.transform.localPosition = Vector3.zero;
            exterior.transform.localRotation = Quaternion.Euler(exteriorEuler);
            // spusti model tako da kotači budu na razini ceste
            Bounds eb = TrafficCarFactory.LocalBounds(exterior, car.transform);
            exterior.transform.localPosition -= Vector3.up * eb.min.y;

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
            HideModelWheels(exterior);     // kotače animira WheelVisual na auto-prefabu
            if (hideExteriorGlass) HideRenderersWithMaterial(exterior, glassMat);

        }

        if (replaceLegacyBody) ReplaceLegacyBody();
        if (interiorLight) CreateInteriorLight();
        return true;
    }

    // Interijer se izvozi u Blenderovim osima, a Unity ih uvozi bez konverzije.
    // Umjesto pogađanja, isprobamo nekoliko orijentacija i odaberemo onu kod koje
    // je volan tamo gdje mora biti: lijevo od sredine, ~0.9 m gore, ~0.45 m naprijed.
    bool AlignInterior(GameObject interior)
    {
        var candidates = new[]
        {
            Quaternion.Euler(interiorEulerOffset),
            Quaternion.Euler(interiorEulerOffset + new Vector3(-90f, 0f, 0f)),
            Quaternion.Euler(interiorEulerOffset + new Vector3(90f, 0f, 0f)),
            Quaternion.Euler(interiorEulerOffset + new Vector3(0f, 0f, 90f)),
            Quaternion.Euler(interiorEulerOffset + new Vector3(0f, 0f, -90f)),
        };

        var wheel = FindDeep(interior.transform, "SteeringWheel");
        Quaternion best = candidates[0];
        float bestPenalty = float.MaxValue;
        Vector3 bestPos = Vector3.zero;

        foreach (var q in candidates)
        {
            interior.transform.localRotation = q;
            Vector3 expected = new Vector3(-0.36f, 0.90f, 0.46f);

            if (wheel != null)
            {
                Vector3 p = car.transform.InverseTransformPoint(wheel.position);
                float penalty = Vector3.Distance(p, expected);
                if (penalty < bestPenalty) { bestPenalty = penalty; best = q; bestPos = p; }
            }
            else
            {
                Bounds b = TrafficCarFactory.LocalBounds(interior, car.transform);
                float penalty = Mathf.Abs(b.size.z - 2.4f) + Mathf.Abs(b.size.y - 1.3f);
                if (penalty < bestPenalty) { bestPenalty = penalty; best = q; }
            }
        }

        interior.transform.localRotation = best;

        // Granice mjerimo PRIJE zrcaljenja - ono ne mijenja gabarite, a nakon
        // promjene scale-a transformacije još nisu osvježene (mjerenje bi dalo 0).
        Bounds ib = TrafficCarFactory.LocalBounds(interior, car.transform);

        // Ako je volan na desnoj strani (a vozač sjedi lijevo), model je uvezen
        // zrcaljen - zrcalimo ga po X osi da vozač ima volan ispred sebe.
        if (wheel != null)
        {
            Vector3 wp = car.transform.InverseTransformPoint(wheel.position);
            if (wp.x > 0.05f || mirrorInterior)
            {
                interior.transform.localScale = new Vector3(-1f, 1f, 1f);
                Debug.Log($"[Cockpit] interijer zrcaljen po X (volan je bio na x={wp.x:F2})");
            }
        }

        Debug.Log($"[Cockpit] interijer: rot={best.eulerAngles} volan={bestPos} " +
                  $"granice sirina={ib.size.x:F2} visina={ib.size.y:F2} duljina={ib.size.z:F2} " +
                  $"yMin={ib.min.y:F2}");

        // Volan mora biti lijevo od centra i iznad poda - inače model nije dobro uvezen.
        return bestPenalty < 0.75f && Mathf.Abs(ib.size.z - 2.4f) < 1.6f;
    }

    // Vanjski model: odaberi orijentaciju kod koje gabariti odgovaraju limuzini
    // (duljina ~4.7 m po Z, visina ~1.5 m po Y) i spusti ga na razinu ceste.
    void AlignExterior(GameObject exterior)
    {
        var candidates = new[]
        {
            Quaternion.identity,
            Quaternion.Euler(-90f, 0f, 0f),
            Quaternion.Euler(90f, 0f, 0f),
            Quaternion.Euler(0f, 0f, 90f),
            Quaternion.Euler(0f, 0f, -90f),
        };

        Quaternion best = candidates[0];
        float bestPenalty = float.MaxValue;
        Bounds bestBounds = new Bounds();

        foreach (var q in candidates)
        {
            exterior.transform.localRotation = q;
            Bounds b = TrafficCarFactory.LocalBounds(exterior, car.transform);
            float penalty = Mathf.Abs(b.size.z - 4.75f) + Mathf.Abs(b.size.y - 1.45f) + Mathf.Abs(b.size.x - 1.85f);
            if (penalty < bestPenalty) { bestPenalty = penalty; best = q; bestBounds = b; }
        }

        exterior.transform.localRotation = best;
        if (mirrorExterior) exterior.transform.localScale = new Vector3(-1f, 1f, 1f);
        exterior.transform.localPosition -= Vector3.up * bestBounds.min.y; // kotači na cestu

        Debug.Log($"[Cockpit] karoserija: rot={best.eulerAngles} sirina={bestBounds.size.x:F2} " +
                  $"visina={bestBounds.size.y:F2} duljina={bestBounds.size.z:F2} (penalty={bestPenalty:F2})");
    }

    static void HideRenderersWithMaterial(GameObject model, Material material)
    {
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            if (r.sharedMaterial == material) r.enabled = false;
    }

    // Model sadrži vlastite kotače; vizualne kotače ionako vrti WheelVisual.
    static void HideModelWheels(GameObject exterior)
    {
        foreach (var r in exterior.GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name.ToLowerInvariant();
            if (n.Contains("tyre") || n.Contains("tire") || n.Contains("hub") || n.Contains("rim"))
                r.enabled = false;
        }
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

    void CreateInteriorLight()
    {
        if (interiorLightGo != null) return;
        interiorLightGo = new GameObject("InteriorLight");
        interiorLightGo.transform.SetParent(car.transform, false);
        interiorLightGo.transform.localPosition = new Vector3(0f, 1.25f, 0.10f);

        var light = interiorLightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 4.5f;
        light.intensity = 0.14f;
        light.color = new Color(1f, 0.95f, 0.88f);
        light.shadows = LightShadows.None;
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
        // Dvostrano sjenčanje: iz kabine se vide unutarnje plohe karoserije (inače "propadne" bok).
        if (bodyMat.HasProperty("_Cull")) bodyMat.SetFloat("_Cull", 0f);   // 0 = Off = double sided
        bodyMat.doubleSidedGI = true;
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
    }
}
