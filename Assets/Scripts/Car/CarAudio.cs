using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Zvukovi auta igrača - svi se generiraju u kodu, bez zvučnih datoteka:
//   motor       - dva sloja (niski i visoki okretaji) koji se pretapaju; visina tona
//                 prati okretomjer (InstrumentCluster), glasnoća prati gas
//   gume        - šum ceste, raste s brzinom
//   vjetar      - raste s kvadratom brzine
//   škripa      - naglo kočenje ili proklizavanje (WheelCollider slip)
//   udarac      - pri sudaru, jačina prema brzini udara
// Sam se doda na auto kojim upravlja igrač (CarController.acceptInput) pri učitavanju scene.
[RequireComponent(typeof(CarController))]
public class CarAudio : MonoBehaviour
{
    [Header("Glasnoća")]
    [Range(0f, 1f)] public float masterVolume = 0.7f;
    [Range(0f, 1f)] public float engineVolume = 0.55f;
    [Range(0f, 1f)] public float roadVolume = 0.25f;
    [Range(0f, 1f)] public float windVolume = 0.15f;
    [Range(0f, 1f)] public float squealVolume = 0.2f;
    [Range(0f, 1f)] public float impactVolume = 0.8f;
    [Range(0f, 1f)] public float hornVolume = 0.45f;

    const int SampleRate = 44100;
    const float LowLayerRpm = 1000f;    // okretaji na kojima je niski sloj snimljen (pitch 1)
    const float HighLayerRpm = 4000f;

    CarController car;
    Rigidbody rb;
    InstrumentCluster cluster;
    AudioSource engineLow, engineHigh, road, wind, squeal, impact, horn;
    AudioClip impactClip;
    readonly List<AudioClip> clips = new List<AudioClip>();
    float load, squealLevel;

    // ------------------------------------------------------------------
    // Automatsko dodavanje (radi i nakon ponovnog učitavanja scene)
    // ------------------------------------------------------------------
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (var c in FindObjectsByType<CarController>(FindObjectsSortMode.None))
            if (c.acceptInput && c.GetComponent<CarAudio>() == null)
                c.gameObject.AddComponent<CarAudio>();
    }

    void Start()
    {
        car = GetComponent<CarController>();
        rb = GetComponent<Rigidbody>();

        engineLow = Loop("EngineLow", EngineClip("EngineLow", LowLayerRpm, 40, 110f, 260f, 0.15f, 11));
        engineHigh = Loop("EngineHigh", EngineClip("EngineHigh", HighLayerRpm, 160, 380f, 820f, 0.25f, 23));
        // Dvostruko niskopropusni šum = dubok šum guma i "huk" vjetra (visokopropusni šum zvuči kao statika).
        road = Loop("Road", NoiseClip("Road", 2.25f, 0.025f, false, 31));
        wind = Loop("Wind", NoiseClip("Wind", 2.25f, 0.08f, false, 37));
        squeal = Loop("Squeal", SquealClip());

        horn = Loop("Horn", HornClip());
        impactClip = ImpactClip();
        impact = gameObject.AddComponent<AudioSource>();
        impact.playOnAwake = false;
        impact.spatialBlend = 0f;
    }

    void Update()
    {
        if (car == null || rb == null) return;

        // Pauza (PauseMenu stavlja timeScale na 0) utiša sve.
        AudioListener.pause = Time.timeScale <= 0f;

        float speed = rb.linearVelocity.magnitude;
        float dt = Time.deltaTime;

        // --- Motor ---
        if (cluster == null) cluster = GetComponentInChildren<InstrumentCluster>();
        float rpm = cluster != null ? cluster.EngineRpm : 850f + speed * 70f;
        load = Mathf.MoveTowards(load, car.Throttle, dt * 4f);

        float x = Mathf.InverseLerp(2200f, 4200f, rpm);                // pretapanje slojeva
        float lowGain = Mathf.Cos(x * Mathf.PI * 0.5f);
        float highGain = Mathf.Sin(x * Mathf.PI * 0.5f);
        float engine = masterVolume * engineVolume * (0.5f + 0.5f * load);
        engineLow.volume = engine * lowGain;
        engineHigh.volume = engine * highGain * 0.85f;
        engineLow.pitch = Mathf.Clamp(rpm / LowLayerRpm, 0.5f, 3f);
        engineHigh.pitch = Mathf.Clamp(rpm / HighLayerRpm, 0.4f, 2.5f);

        // --- Gume i vjetar ---
        bool grounded = AnyWheelGrounded(out float slip);
        float v = Mathf.Clamp01(speed / 35f);
        road.volume = grounded ? masterVolume * roadVolume * v : 0f;
        road.pitch = 0.7f + 0.6f * v;

        float w = Mathf.Clamp01(speed / 50f);
        wind.volume = masterVolume * windVolume * w * w;
        wind.pitch = 0.8f + 0.5f * w;

        // --- Škripa guma ---
        float target = grounded ? Mathf.Clamp01(slip * 2.5f) * Mathf.Clamp01(speed / 5f) : 0f;
        squealLevel = Mathf.MoveTowards(squealLevel, target, dt * 6f);
        squeal.volume = masterVolume * squealVolume * squealLevel;

        // --- Truba --- (brzi početak, kratko gašenje)
        bool hornOn = !car.ControlsLocked && DriverInput.Horn;
        horn.volume = Mathf.MoveTowards(horn.volume, hornOn ? masterVolume * hornVolume : 0f,
                                        dt * (hornOn ? 40f : 15f));
        squeal.pitch = 0.95f + 0.1f * squealLevel;
    }

    // Najveće proklizavanje preko kotača (iznad praga koji je normalan u vožnji).
    bool AnyWheelGrounded(out float slip)
    {
        slip = 0f;
        bool any = false;
        foreach (var wc in new[] { car.frontLeft, car.frontRight, car.rearLeft, car.rearRight })
        {
            if (wc == null || !wc.GetGroundHit(out WheelHit hit)) continue;
            any = true;
            // pragovi: normalno skretanje i kočenje ne škripe, samo pravo proklizavanje
            slip = Mathf.Max(slip, Mathf.Abs(hit.sidewaysSlip) - 0.5f, Mathf.Abs(hit.forwardSlip) - 0.7f);
        }
        return any;
    }

    void OnCollisionEnter(Collision collision)
    {
        if (impact == null || impactClip == null) return;
        float strength = collision.relativeVelocity.magnitude;
        if (strength < 2f) return;
        impact.PlayOneShot(impactClip, masterVolume * impactVolume * Mathf.Clamp01(strength / 15f));
    }

    AudioSource Loop(string sourceName, AudioClip clip)
    {
        var src = gameObject.AddComponent<AudioSource>();
        src.clip = clip;
        src.loop = true;
        src.playOnAwake = false;
        src.spatialBlend = 0f;      // slušatelj je u kabini - 2D zvuk
        src.volume = 0f;
        src.Play();
        return src;
    }

    // ------------------------------------------------------------------
    // Generiranje zvuka
    // ------------------------------------------------------------------
    // Jednostavan generator pseudo-slučajnih brojeva (isti niz svaki put).
    struct Lcg
    {
        uint s;
        public Lcg(uint seed) { s = seed; }
        public float Next() { s = 1664525u * s + 1013904223u; return s / 4294967296f * 2f - 1f; }
    }

    // Motor: svaki ciklus paljenja (4 cilindra, 2 paljenja po okretaju) je kratki
    // "udar" (prigušeni ton ispušnog rezonatora + šum), uz kontinuirani osnovni ton.
    // Duljina petlje je točan višekratnik ciklusa - petlja nema klik na spoju.
    AudioClip EngineClip(string clipName, float baseRpm, int periods, float res1, float res2, float noiseAmount, uint seed)
    {
        float firing = baseRpm / 60f * 2f;
        int period = Mathf.RoundToInt(SampleRate / firing);
        float f0 = (float)SampleRate / period;
        var data = new float[period * periods];
        var rng = new Lcg(seed);
        float noise = 0f, decay = period / (float)SampleRate * 0.28f;
        int idx = 0;
        for (int p = 0; p < periods; p++)
        {
            float amp = (p % 2 == 0 ? 1f : 0.82f) * (1f + 0.06f * rng.Next());
            for (int i = 0; i < period; i++, idx++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t / decay);
                noise += (rng.Next() - noise) * 0.18f;
                float burst = env * (0.55f * Mathf.Sin(2f * Mathf.PI * res1 * t)
                                   + 0.30f * Mathf.Sin(2f * Mathf.PI * res2 * t + 0.7f)
                                   + noiseAmount * noise);
                float tg = idx / (float)SampleRate;
                float body = 0.30f * Mathf.Sin(2f * Mathf.PI * f0 * tg) + 0.12f * Mathf.Sin(Mathf.PI * f0 * tg);
                data[idx] = amp * burst + body;
            }
        }
        return MakeClip(clipName, Normalize(data));
    }

    // Šum (gume: niskopropusni, vjetar: visokopropusni). Kraj se pretapa u početak.
    AudioClip NoiseClip(string clipName, float seconds, float lowpass, bool highpass, uint seed)
    {
        int n = Mathf.RoundToInt(SampleRate * seconds);
        var y = new float[n];
        var rng = new Lcg(seed);
        float lp = 0f, lp2 = 0f, prev = 0f;
        for (int i = 0; i < n; i++)
        {
            lp += (rng.Next() - lp) * lowpass;
            lp2 += (lp - lp2) * lowpass * 2f;          // drugi stupanj - mekši, bez šištanja
            y[i] = highpass ? lp2 - prev : lp2;
            prev = lp2;
        }
        int xf = Mathf.RoundToInt(SampleRate * 0.25f);
        var data = new float[n - xf];
        for (int i = 0; i < data.Length; i++)
        {
            if (i < xf)
            {
                float f = i / (float)xf;
                data[i] = y[i] * f + y[n - xf + i] * (1f - f);
            }
            else data[i] = y[i];
        }
        return MakeClip(clipName, Normalize(data));
    }

    // Škripa guma: šum kroz rezonantni filtar (~1.1 kHz) - grubo cviljenje gume, bez
    // čistog tona i vibrata (to je zvučalo kao sirena). Petlja se pretapa na kraju.
    AudioClip SquealClip()
    {
        int n = Mathf.RoundToInt(SampleRate * 1.25f);
        var y = new float[n];
        var rng = new Lcg(7);
        // dvopolni rezonator: f = 1100 Hz, Q ~ 6
        float w = 2f * Mathf.PI * 1100f / SampleRate, r = 1f - w / (2f * 6f);
        float a1 = 2f * r * Mathf.Cos(w), a2 = -r * r;
        float y1 = 0f, y2 = 0f, am = 0f;
        for (int i = 0; i < n; i++)
        {
            float v = rng.Next() + a1 * y1 + a2 * y2;
            y2 = y1; y1 = v;
            am += (Mathf.Abs(rng.Next()) - am) * 0.002f;      // spora, nepravilna jačina
            y[i] = v * (0.6f + am);
        }
        int xf = Mathf.RoundToInt(SampleRate * 0.25f);
        var data = new float[n - xf];
        for (int i = 0; i < data.Length; i++)
        {
            if (i < xf) { float f = i / (float)xf; data[i] = y[i] * f + y[n - xf + i] * (1f - f); }
            else data[i] = y[i];
        }
        return MakeClip("Squeal", Normalize(data));
    }

    // Truba: dva tona u velikoj terci (420 i 525 Hz, kao dvotonska auto-truba), pilasti
    // valovi kroz meko rezanje (zvuk membrane) i blagi niskopropusni filtar.
    // 1 s petlja = cijeli broj perioda oba tona - nema klika na spoju.
    AudioClip HornClip()
    {
        int n = SampleRate;
        var data = new float[n];
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float s1 = 2f * Mathf.Repeat(t * 420f, 1f) - 1f;
            float s2 = 2f * Mathf.Repeat(t * 525f, 1f) - 1f;
            float v = (float)System.Math.Tanh(2.2f * (s1 + 0.85f * s2));
            lp += (v - lp) * 0.35f;
            data[i] = lp;
        }
        return MakeClip("Horn", Normalize(data));
    }

    // Udarac: kratki šum + duboki ton koji pada.
    AudioClip ImpactClip()
    {
        int n = Mathf.RoundToInt(SampleRate * 0.6f);
        var data = new float[n];
        var rng = new Lcg(99);
        float lp = 0f, phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            lp += (rng.Next() - lp) * 0.25f;
            phase += 2f * Mathf.PI * Mathf.Lerp(70f, 40f, t / 0.6f) / SampleRate;
            data[i] = lp * Mathf.Exp(-t / 0.07f) + 0.8f * Mathf.Sin(phase) * Mathf.Exp(-t / 0.18f);
        }
        return MakeClip("Impact", Normalize(data));
    }

    static float[] Normalize(float[] data)
    {
        float peak = 0.0001f;
        foreach (float s in data) peak = Mathf.Max(peak, Mathf.Abs(s));
        float k = 0.9f / peak;
        for (int i = 0; i < data.Length; i++) data[i] *= k;
        return data;
    }

    AudioClip MakeClip(string clipName, float[] data)
    {
        var clip = AudioClip.Create(clipName, data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        clips.Add(clip);
        return clip;
    }

    void OnDestroy()
    {
        AudioListener.pause = false;
        foreach (var c in clips)
            if (c != null) Destroy(c);
        clips.Clear();
    }
}
