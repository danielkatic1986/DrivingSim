using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Dinamički ciklus dana: vrijeme prolazi, sunce se diže i spušta, a nebo
// prelazi iz dana u sumrak pa u noć (i opet u zoru). Radi i za glavni meni
// i za gameplay.
//
// Zalijepi na Directional Light (mora imati Light komponentu) i poveži
// skybox materijal (Sky_Procedural) te volume profil (SampleSceneProfile,
// koji ima Color Adjustments). Sada vrijeme polako prolazi.
//
// VAŽNO: scene moraju imati Ambient Mode = Trilight (RenderSettings), jer
// tada URP koristi boje ambijenta koje ova skripta mijenja u runtime-u.
[RequireComponent(typeof(Light))]
public class TimeOfDay : MonoBehaviour
{
    [Tooltip("Trajanje punog dana (dan+noć) u sekundama.")]
    public float dayLength = 180f;

    [Range(0f, 24f)]
    [Tooltip("Početni sat u danu: 0 = ponoć, 6 = zora, 12 = podne, 18 = sumrak.")]
    public float startHour = 18f;

    [Tooltip("Skybox materijal (Sky_Procedural).")]
    public Material skybox;
    Camera[] fogCameras;
    [Tooltip("Magla noću: najmanja svjetlina magle na ekranu (0-1).")]
    public float fogNightBrightness = 0.06f;
    float fogCamerasRefresh;

    [Tooltip("Volume profil za post-procesiranje (mora imati Color Adjustments).")]
    public VolumeProfile profile;

    [Tooltip("Ključne točke ciklusa. Prazno = ugrađene postavke.")]
    public KeyPoint[] keyPoints;

    Light sun;
    ColorAdjustments adjustments;
    SphericalHarmonicsL2 probeBase;
    float timeOfDay;
    bool wasNight;

    // Trenutni sat u danu (0-24), npr. za sat na ekranu u autu.
    public float CurrentHour => timeOfDay * 24f;

    [Tooltip("Vrijeme stoji (npr. scenarij samo po danu ili samo po noći - vidi GameSettings).")]
    public bool frozen;

    // Početni sat kako je postavljen u sceni (prije SetHour).
    public float SceneStartHour { get; private set; }
    // Trenutna visina sunca (°) - npr. za automatska prednja svjetla.
    public float SunElevation { get; private set; } = 90f;
    // Trenutna prilagodba ekspozicije (EV) - noću negativna.
    public float PostExposure { get; private set; }

    void Awake() => SceneStartHour = startHour;

    // Postavi sat (0-24). Može se zvati i prije Starta.
    public void SetHour(float hour)
    {
        startHour = hour;
        timeOfDay = Mathf.Repeat(hour / 24f, 1f);
        if (sun != null) Apply(timeOfDay);
    }

    void Start()
    {
        sun = GetComponent<Light>();
        if (keyPoints == null || keyPoints.Length < 2)
            keyPoints = DefaultKeyPoints();
        timeOfDay = Mathf.Repeat(startHour / 24f, 1f);

        if (profile != null)
            profile.TryGet(out adjustments);

        probeBase = RenderSettings.ambientProbe;
    }

    void Update()
    {
        if (!frozen)
        {
            timeOfDay += Time.deltaTime / dayLength;
            timeOfDay = Mathf.Repeat(timeOfDay, 1f);
        }
        Apply(timeOfDay);
    }

    void Apply(float t)
    {
        if (sun == null || keyPoints == null || keyPoints.Length < 2)
            return;

        int i = 0;
        while (i < keyPoints.Length - 2 && t > keyPoints[i + 1].time)
            i++;

        KeyPoint a = keyPoints[i];
        KeyPoint b = keyPoints[i + 1];
        float span = Mathf.Max(b.time - a.time, 0.0001f);
        float u = Mathf.Clamp01((t - a.time) / span);
        u = u * u * (3f - 2f * u); // smoothstep - nema oštrih skokova

        // Sunce: boja i intenzitet prate doba dana. Boju noću spuštamo skoro na
        // crno (ne samo intenzitet) da svjetlo sigurno prestane osvjetljavati objekte.
        float elevation = Mathf.Lerp(a.sunElevation, b.sunElevation, u);
        SunElevation = elevation;
        PostExposure = Mathf.Lerp(a.postExposure, b.postExposure, u);
        sun.color = Color.Lerp(a.color, b.color, u);
        sun.intensity = Mathf.Lerp(a.intensity, b.intensity, u);
        transform.rotation = Quaternion.Euler(elevation, -30f, 0f);

        // Čim sunce padne ispod horizonta, potpuno gasimo directional light -
        // ne želimo nikakvu sunčevu svjetlost po noći.
        sun.enabled = elevation > 0f;

        if (sun.enabled != wasNight)
        {
            wasNight = sun.enabled;
            Debug.Log($"[TimeOfDay] lightEnabled={sun.enabled} lightColor={sun.color} lightIntensity={sun.intensity} ambientSky={RenderSettings.ambientSkyColor} ambientIntensity={RenderSettings.ambientIntensity} colorAdjustments={adjustments != null}");
        }

        // Skybox (vidljivo nebo).
        if (skybox != null)
        {
            skybox.SetColor("_SkyTint", Color.Lerp(a.skyTint, b.skyTint, u));
            skybox.SetColor("_GroundColor", Color.Lerp(a.groundColor, b.groundColor, u));
            skybox.SetFloat("_Exposure", Mathf.Lerp(a.exposure, b.exposure, u));
            skybox.SetFloat("_AtmosphereThickness", Mathf.Lerp(a.atmosphere, b.atmosphere, u));
        }

        // Ambijent (trilight boje) - direktno osvjetljavaju objekte.
        // Ovo radi samo ako RenderSettings.ambientMode = Trilight!
        RenderSettings.ambientSkyColor = Color.Lerp(a.ambientSky, b.ambientSky, u);
        RenderSettings.ambientEquatorColor = Color.Lerp(a.ambientEquator, b.ambientEquator, u);
        RenderSettings.ambientGroundColor = Color.Lerp(a.ambientGround, b.ambientGround, u);

        // Globalni intenzitet ambijenta - noću ga gasimo skroz (0), danju je 1.
        // Ovo je najjača poluga: sve ambijentalno svjetlo (kako god engine ga računao) ide na nulu.
        RenderSettings.ambientIntensity = Mathf.Lerp(a.ambientIntensity, b.ambientIntensity, u);

        // Boja magle (distance haze) - noću gotovo crna da ne svijetli horizont.
        RenderSettings.fogColor = Color.Lerp(a.fogColor, b.fogColor, u);
        if (GameSettings.Weather == WeatherMode.Fog)
        {
            // Magla je siva (bez plavog/narančastog tona neba).
            Color f = RenderSettings.fogColor;
            float g = f.r * 0.3f + f.g * 0.59f + f.b * 0.11f;
            // Noću magla nije posve crna (raspršuje svjetla), ali je tamna: najmanja svjetlina
            // fogNightBrightness. (Kompenzacija za postExposure je dala sivo nebo kao popodne -
            // boja pozadine/magle očito ne ide kroz noćnu ekspoziciju.)
            float minG = fogNightBrightness;
            g = Mathf.Max(g, minG);
            RenderSettings.fogColor = Color.Lerp(f, new Color(g, g, g), 0.7f);
            RenderSettings.fogColor = new Color(Mathf.Max(RenderSettings.fogColor.r, minG),
                                                Mathf.Max(RenderSettings.fogColor.g, minG),
                                                Mathf.Max(RenderSettings.fogColor.b, minG * 1.04f));

            // Unity magla ne pokriva nebo (skybox) - u magli kamere (i retrovizori) umjesto
            // neba crtaju boju magle, pa je nebo sivo i nema sunca. Skybox ostaje za ambijent.
            if (fogCameras == null || Time.unscaledTime >= fogCamerasRefresh)
            {
                // I kamere retrovizora (mogu biti isključene i renderirane ručno).
                fogCameras = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                fogCamerasRefresh = Time.unscaledTime + 2f;
            }
            foreach (var cam in fogCameras)
            {
                if (cam == null) continue;
                if (cam.clearFlags == CameraClearFlags.Skybox || cam.clearFlags == CameraClearFlags.SolidColor)
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = RenderSettings.fogColor;
                }
            }
        }

        // Legacy ambient probe (glstate_lightmodel_ambient) engine uzorkuje iz skyboxa i NE
        // prati trilight boje ni ambientIntensity - zato ceste/pločnici/auto ostaju vidljivi.
        // Kako sunce padne ispod ~5°, skaliramo probe na nulu da prestane osvjetljavati objekte.
        float probeScale = Mathf.Clamp01(elevation / 5f);
        SphericalHarmonicsL2 probe = RenderSettings.ambientProbe;
        for (int c = 0; c < 9; c++)
        {
            probe[0, c] = probeBase[0, c] * probeScale;
            probe[1, c] = probeBase[1, c] * probeScale;
            probe[2, c] = probeBase[2, c] * probeScale;
        }
        RenderSettings.ambientProbe = probe;

        // Post-proces: noću spuštamo ekspoziciju prije tonemappinga.
        if (adjustments != null)
        {
            adjustments.postExposure.overrideState = true;
            adjustments.postExposure.value = Mathf.Lerp(a.postExposure, b.postExposure, u);
        }
    }

    static KeyPoint[] DefaultKeyPoints()
    {
        return new KeyPoint[]
        {
            // ponoć - tamno: prigušeni skybox, gotovo crno svjetlo i ambijent, snižena ekspozicija
            new KeyPoint(0.00f, -12f, 0.06f, new Color(0f, 0f, 0f), new Color(0.04f, 0.06f, 0.14f), 0.20f, 1.50f, new Color(0.05f, 0.05f, 0.07f), -3f,
                new Color(0f, 0f, 0f), new Color(0f, 0f, 0f), new Color(0f, 0f, 0f), 0f, new Color(0.01f, 0.012f, 0.02f)),
            // kasno jutro (zora je prošla, dan je pun)
            new KeyPoint(0.30f,  50f, 2.00f, new Color(1.00f, 1.00f, 1.00f), new Color(0.55f, 0.68f, 0.85f), 1.10f, 0.35f, new Color(0.35f, 0.40f, 0.45f), 0f,
                new Color(0.212f, 0.227f, 0.259f), new Color(0.114f, 0.125f, 0.133f), new Color(0.047f, 0.043f, 0.035f), 1f, new Color(0.75f, 0.8f, 0.85f)),
            // podne
            new KeyPoint(0.55f,  50f, 2.00f, new Color(1.00f, 1.00f, 1.00f), new Color(0.55f, 0.68f, 0.85f), 1.10f, 0.35f, new Color(0.35f, 0.40f, 0.45f), 0f,
                new Color(0.212f, 0.227f, 0.259f), new Color(0.114f, 0.125f, 0.133f), new Color(0.047f, 0.043f, 0.035f), 1f, new Color(0.75f, 0.8f, 0.85f)),
            // sumrak
            new KeyPoint(0.72f,  12f, 0.70f, new Color(1.00f, 0.62f, 0.35f), new Color(0.80f, 0.50f, 0.45f), 0.55f, 1.20f, new Color(0.16f, 0.13f, 0.11f), 0f,
                new Color(0.120f, 0.070f, 0.060f), new Color(0.060f, 0.040f, 0.035f), new Color(0.025f, 0.018f, 0.015f), 1f, new Color(0.6f, 0.45f, 0.4f)),
            // ponoć (zatvori krug)
            new KeyPoint(1.00f, -12f, 0.06f, new Color(0f, 0f, 0f), new Color(0.04f, 0.06f, 0.14f), 0.20f, 1.50f, new Color(0.05f, 0.05f, 0.07f), -3f,
                new Color(0f, 0f, 0f), new Color(0f, 0f, 0f), new Color(0f, 0f, 0f), 0f, new Color(0.01f, 0.012f, 0.02f))
        };
    }

    // Jedna točka ciklusa: vrijeme + stanje sunca, svjetla, neba, ambijenta i post-procesa.
    [System.Serializable]
    public class KeyPoint
    {
        [Tooltip("Vrijeme u danu (0 = ponoć, 1 = ponoć).")]
        public float time;
        [Tooltip("Visina sunca u stupnjevima (pozitivno iznad horizonta).")]
        public float sunElevation;
        public float intensity;
        public Color color;
        public Color skyTint;
        public float exposure;
        public float atmosphere;
        public Color groundColor;
        [Tooltip("Prilagodba ekspozicije u EV (negativno = tamnije). Noću recimo -1.5.")]
        public float postExposure;
        [Tooltip("Trilight ambijent: nebo (gore).")]
        public Color ambientSky;
        [Tooltip("Trilight ambijent: horizont (sredina).")]
        public Color ambientEquator;
        [Tooltip("Trilight ambijent: tlo (dolje).")]
        public Color ambientGround;
        [Tooltip("Globalni intenzitet ambijenta (1 = normalno, 0 = nema ambijenta). Noću 0.")]
        public float ambientIntensity;
        [Tooltip("Boja magle (distance haze). Noću gotovo crna da ne svijetli horizont.")]
        public Color fogColor;

        public KeyPoint() { }

        public KeyPoint(float t, float elevation, float intens, Color c, Color sky, float expo, float atm, Color ground, float post,
                        Color ambSky, Color ambEquator, Color ambGround, float ambIntensity, Color fog)
        {
            time = t;
            sunElevation = elevation;
            intensity = intens;
            color = c;
            skyTint = sky;
            exposure = expo;
            atmosphere = atm;
            groundColor = ground;
            postExposure = post;
            ambientSky = ambSky;
            ambientEquator = ambEquator;
            ambientGround = ambGround;
            ambientIntensity = ambIntensity;
            fogColor = fog;
        }
    }
}