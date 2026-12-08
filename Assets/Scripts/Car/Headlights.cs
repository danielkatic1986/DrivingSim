using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Prednja svjetla auta igrača: kratka (dva široka spot svjetla nagnuta prema cesti) i
// duga (dva uska, daleka svjetla ravno naprijed - pale se uz kratka).
//   H / Select             : način kratkih - automatski / upaljena / ugašena
//   G / klik desne palice  : duga svjetla uključi / isključi (rade samo uz upaljena kratka)
// U automatskom načinu kratka se pale kad sunce padne nisko (TimeOfDay).
// Svjetla nemaju sjene ni geometriju - samo osvjetljavaju cestu ispred auta.
//
// Komponenta se sama doda autu igrača nakon učitavanja scene. Vrijednosti se mogu
// namještati uživo u Inspectoru (auto > Headlights) dok igra radi.
public class Headlights : MonoBehaviour
{
    public enum Mode { Auto, On, Off }
    public static Mode CurrentMode = Mode.Auto;
    public static bool HighBeamSwitch;   // položaj prekidača dugih (pamti se između scena)

    [System.Serializable]
    public class Beam
    {
        [Tooltip("Jačina svakog svjetla (URP: opada s kvadratom udaljenosti).")]
        public float intensity;
        [Tooltip("Domet (m).")]
        public float range;
        [Range(1f, 179f)] public float spotAngle;
        [Range(0f, 179f)] public float innerSpotAngle;
        [Tooltip("Nagib snopa prema dolje (°).")]
        public float pitchDown;

        public Beam(float intensity, float range, float spotAngle, float innerSpotAngle, float pitchDown)
        {
            this.intensity = intensity;
            this.range = range;
            this.spotAngle = spotAngle;
            this.innerSpotAngle = innerSpotAngle;
            this.pitchDown = pitchDown;
        }
    }

    // Stvarne vrijednosti: kratka osvijetle ~40 m (do ~70 m slabije), duga ~100-150 m
    // (propis: duga najmanje 100 m ispred vozila).
    [Tooltip("Kratka svjetla - široko, nagnuto na cestu; jasno ~40 m, slabije do ~65 m.")]
    public Beam lowBeam = new Beam(250f, 65f, 75f, 35f, 4.5f);
    [Tooltip("Duga svjetla - uže i dalje, gotovo ravno naprijed (dodaju se kratkima); ~100-150 m.")]
    public Beam highBeam = new Beam(1800f, 160f, 32f, 12f, 0.5f);

    [Tooltip("Razmak svakog svjetla od sredine auta (m).")]
    public float halfSpacing = 0.65f;
    [Tooltip("Visina svjetala iznad tla (m).")]
    public float heightAboveGround = 0.65f;
    public Color color = new Color(1f, 0.95f, 0.85f);
    [Tooltip("Sunce niže od ovoga (°) = u automatskom načinu kratka su upaljena.")]
    public float autoOnSunElevation = 8f;
    [Tooltip("Koliko svjetla nadoknađuju noćno zatamnjenje slike (TimeOfDay postExposure). " +
             "1 = potpuno (oko se prilagodi mraku), 0 = nimalo.")]
    [Range(0f, 1f)] public float exposureCompensation = 1f;

    public bool IsOn { get; private set; }        // kratka
    public bool IsHighOn { get; private set; }    // duga

    Light lowL, lowR, highL, highR;
    TimeOfDay tod;
    Mode loggedMode = (Mode)(-1);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Svaka vožnja kreće jednako (usporedivi uvjeti): automatski, duga isključena.
        CurrentMode = Mode.Auto;
        HighBeamSwitch = false;
        foreach (var c in FindObjectsByType<CarController>(FindObjectsSortMode.None))
            if (c.acceptInput && c.GetComponent<Headlights>() == null)
                c.gameObject.AddComponent<Headlights>();
    }

    void Start()
    {
        tod = FindAnyObjectByType<TimeOfDay>();
        float front = FrontZ();
        float y = GroundLocalY() + heightAboveGround;
        lowL = MakeLight("LowBeamL", new Vector3(-halfSpacing, y, front));
        lowR = MakeLight("LowBeamR", new Vector3(halfSpacing, y, front));
        highL = MakeLight("HighBeamL", new Vector3(-halfSpacing, y, front));
        highR = MakeLight("HighBeamR", new Vector3(halfSpacing, y, front));
    }

    void Update()
    {
        if (Time.timeScale > 0f && DriverInput.LightsPressed)
        {
            CurrentMode = (Mode)(((int)CurrentMode + 1) % 3);
            LogLights("svjetla", ModeLabel(CurrentMode));
        }
        if (Time.timeScale > 0f && DriverInput.HighBeamPressed)
        {
            HighBeamSwitch = !HighBeamSwitch;
            LogLights("duga", HighBeamSwitch ? "ukljucena" : "iskljucena");
            Debug.Log($"[Svjetla] duga: {(HighBeamSwitch ? "uključena" : "isključena")}" +
                      (HighBeamSwitch && !IsOn ? " (svijetle tek kad su upaljena kratka)" : ""));
        }
        if (CurrentMode != loggedMode)
        {
            loggedMode = CurrentMode;
            Debug.Log($"[Svjetla] kratka: {CurrentMode} (H: automatski / upaljena / ugašena, G: duga)");
        }

        bool dark = tod != null && tod.SunElevation < autoOnSunElevation;
        IsOn = CurrentMode == Mode.On || (CurrentMode == Mode.Auto && dark);
        IsHighOn = IsOn && HighBeamSwitch;

        // Noću TimeOfDay spušta ekspoziciju slike (postExposure < 0) da nebo i okolina budu
        // tamni; svjetla to nadoknade da osvijetljena cesta izgleda kao stvarno noću.
        float comp = 1f;
        if (tod != null && tod.PostExposure < 0f)
            comp = Mathf.Pow(2f, -tod.PostExposure * exposureCompensation);

        Apply(lowL, lowBeam, IsOn, comp);
        Apply(lowR, lowBeam, IsOn, comp);
        Apply(highL, highBeam, IsHighOn, comp);
        Apply(highR, highBeam, IsHighOn, comp);
    }

    public static string ModeLabel(Mode m) =>
        m == Mode.Auto ? "automatski" : m == Mode.On ? "upaljena" : "ugasena";

    // Promjena svjetala u dnevnik vožnje (samo dok vožnja traje).
    static void LogLights(string evt, string details)
    {
        var sm = ScenarioManager.Active;
        if (sm == null || sm.Current != ScenarioManager.State.Driving) return;
        SessionLog.Event(evt, Object.FindAnyObjectByType<CarController>() is CarController c ? c.SpeedKmh : 0f, sm.CurrentLimit, sm.DistanceMeters, details);
    }

    void Apply(Light l, Beam b, bool on, float comp)
    {
        if (l == null) return;
        l.enabled = on;
        if (!on) return;
        // Svaki frame, da promjene u Inspectoru odmah vrijede.
        l.intensity = b.intensity * comp;
        l.range = b.range;
        l.spotAngle = b.spotAngle;
        l.innerSpotAngle = Mathf.Min(b.innerSpotAngle, b.spotAngle);
        l.color = color;
        l.transform.localRotation = Quaternion.Euler(b.pitchDown, 0f, 0f);
    }

    Light MakeLight(string objName, Vector3 localPos)
    {
        var go = new GameObject(objName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPos;
        var l = go.AddComponent<Light>();
        l.type = LightType.Spot;
        l.shadows = LightShadows.None;
        l.renderingLayerMask = 1;     // ne osvjetljava vlastitu kabinu (Cockpit.CabinRenderingLayer)
        l.renderMode = LightRenderMode.ForcePixel;
        l.enabled = false;
        return l;
    }

    // Prednji kraj auta (lokalni z) iz BoxCollidera karoserije; inače 2.1 m.
    float FrontZ()
    {
        float best = float.MinValue;
        foreach (var box in GetComponentsInChildren<BoxCollider>())
        {
            if (box.isTrigger) continue;
            Vector3 h = box.size * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                var corner = box.center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
                float z = transform.InverseTransformPoint(box.transform.TransformPoint(corner)).z;
                if (z > best) best = z;
            }
        }
        return best > 0.5f && best < 5f ? best - 0.1f : 2.1f;
    }

    // Visina tla ispod auta u lokalnim koordinatama (iz kotača u mirovanju).
    float GroundLocalY()
    {
        var wc = GetComponentInChildren<WheelCollider>();
        if (wc == null) return -0.5f;
        Vector3 c = transform.InverseTransformPoint(wc.transform.TransformPoint(wc.center));
        float travel = wc.suspensionDistance * (1f - wc.suspensionSpring.targetPosition);
        return c.y - travel - wc.radius;
    }
}
