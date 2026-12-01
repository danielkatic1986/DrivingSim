using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

// Podešavanje kontrolera u igri - radi s bilo kojim kontrolerom.
// Otvara se iz izbornika (Postavke > Podesi kontroler, vidi SettingsPanel) ili prečacem F1.
// Igrač redom pritisne tražene tipke/palice, a rezultat se spremi po modelu kontrolera
// (DriverInput). Za vrijeme podešavanja igra stoji (timeScale 0) i ne prima ulaz, a
// izbornik iza ne reagira (EventSystem je isključen).
public class ControllerSetup : MonoBehaviour
{
    struct Step
    {
        public DriverInput.Act act;
        public string text;
        public bool optional;
        public DriverInput.Act pair;   // smije koristiti istu os kao ovaj korak (npr. volan lijevo/desno)
    }

    static readonly Step[] Steps =
    {
        S(DriverInput.Act.SteerRight, "VOLAN DESNO\n<size=60%>lijevu palicu gurni skroz desno</size>"),
        S(DriverInput.Act.SteerLeft,  "VOLAN LIJEVO\n<size=60%>lijevu palicu gurni skroz lijevo</size>", pair: DriverInput.Act.SteerRight),
        S(DriverInput.Act.Gas,        "GAS\n<size=60%>desni okidač (RT / R2) do kraja</size>"),
        S(DriverInput.Act.Brake,      "KOČNICA / RIKVERC\n<size=60%>lijevi okidač (LT / L2) do kraja</size>"),
        S(DriverInput.Act.FullBrake,  "PUNA KOČNICA\n<size=60%>npr. tipka X (PlayStation: kvadrat)</size>"),
        S(DriverInput.Act.Handbrake,  "RUČNA KOČNICA\n<size=60%>npr. tipka B (PlayStation: krug)</size>"),
        S(DriverInput.Act.LookRight,  "POGLED DESNO\n<size=60%>desnu palicu gurni desno</size>", optional: true),
        S(DriverInput.Act.LookLeft,   "POGLED LIJEVO\n<size=60%>desnu palicu gurni lijevo</size>", optional: true, pair: DriverInput.Act.LookRight),
        S(DriverInput.Act.Reset,      "VRATI AUTO NA CESTU\n<size=60%>npr. tipka Y (PlayStation: trokut)</size>"),
        S(DriverInput.Act.Pause,      "PAUZA\n<size=60%>tipka Start / Options / Menu</size>"),
        S(DriverInput.Act.MenuUp,     "IZBORNIK GORE\n<size=60%>d-pad gore</size>"),
        S(DriverInput.Act.MenuDown,   "IZBORNIK DOLJE\n<size=60%>d-pad dolje</size>", pair: DriverInput.Act.MenuUp),
        S(DriverInput.Act.Submit,     "POTVRDI U IZBORNIKU\n<size=60%>npr. tipka A (PlayStation: križić)</size>"),
        S(DriverInput.Act.Back,       "NATRAG U IZBORNIKU\n<size=60%>npr. tipka B (PlayStation: krug)</size>", optional: true),
    };

    // Radnje izbornika smiju koristiti iste tipke kao radnje vožnje (npr. B = ručna kočnica
    // u vožnji i natrag u izborniku), ali ne iste kao druga radnja izbornika.
    static bool IsMenuAct(DriverInput.Act a) =>
        a == DriverInput.Act.MenuUp || a == DriverInput.Act.MenuDown ||
        a == DriverInput.Act.Submit || a == DriverInput.Act.Back;

    static Step S(DriverInput.Act a, string t, bool optional = false, DriverInput.Act pair = DriverInput.Act.Count) =>
        new Step { act = a, text = t, optional = optional, pair = pair };

    const float IdleTime = 0.4f;          // koliko dugo se mjeri mirovanje prije svakog koraka
    const float DetectDelta = 0.6f;       // pomak koji se računa kao "pritisnuto"
    const float ReleaseDelta = 0.25f;     // pomak ispod kojeg je "pušteno"
    const float NoiseDelta = 0.15f;       // os koja se toliko miče u mirovanju je šum (npr. žiroskop)
    const float OptionalTimeout = 8f;

    static ControllerSetup instance;

    public static bool IsRunning => instance != null && instance.running;

    // Pokreni podešavanje za zadani kontroler; onClosed se pozove kad završi ili se odustane.
    public static void Open(InputDevice d, System.Action onClosed = null)
    {
        if (d == null) return;
        if (instance == null) Create();
        if (instance.running) return;
        instance.closed = onClosed;
        instance.Begin(d);
    }

    enum Phase { Idle, Wait, Hold, Done }

    bool running;
    InputDevice device;
    int stepIndex;
    Phase phase;
    float phaseStart, doneUntil;
    float prevTimeScale;
    bool prevAudioPause;
    System.Action closed;
    EventSystem disabledEs;

    readonly List<AxisControl> controls = new List<AxisControl>();
    readonly Dictionary<AxisControl, float> rest = new Dictionary<AxisControl, float>();
    readonly Dictionary<AxisControl, float> noise = new Dictionary<AxisControl, float>();
    DriverInput.Binding[] result;
    AxisControl candidate;
    float candidatePeak;
    bool rejectLogged;

    GameObject canvasGo;
    TextMeshProUGUI title, body, footer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("ControllerSetup");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ControllerSetup>();
    }

    void Update()
    {
        if (!running)
        {
            var kb = Keyboard.current;
            var d = DriverInput.ActiveDevice;
            if (kb != null && kb.f1Key.wasPressedThisFrame)
            {
                Debug.Log($"[Input] F1 - aktivni kontroler: {(d != null ? d.displayName : "nema")}");
                if (d != null) { closed = null; Begin(d); }
                else Debug.Log("[Input] F1: nije spojen nijedan kontroler.");
            }
            return;
        }

        if (device == null || !device.added)
        {
            Finish(false);
            return;
        }

        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) { Finish(false); return; }
        if (phase != Phase.Done && keyboard != null && keyboard.spaceKey.wasPressedThisFrame) { NextStep(); return; }

        float t = Time.unscaledTime - phaseStart;
        switch (phase)
        {
            case Phase.Idle:
                foreach (var c in controls)
                {
                    float v = c.ReadValue();
                    if (!rest.ContainsKey(c)) { rest[c] = v; noise[c] = 0f; continue; }
                    noise[c] = Mathf.Max(noise[c], Mathf.Abs(v - rest[c]));
                }
                if (t >= IdleTime)
                {
                    // Mirovanje = zadnja vrijednost (kontroler je pušten).
                    foreach (var c in controls) rest[c] = c.ReadValue();
                    SetPhase(Phase.Wait);
                }
                break;

            case Phase.Wait:
            {
                var step = Steps[stepIndex];
                AxisControl best = null;
                float bestDelta = DetectDelta;
                foreach (var c in controls)
                {
                    if (noise[c] > NoiseDelta || IsUsed(c, step)) continue;
                    float d = Mathf.Abs(c.ReadValue() - rest[c]);
                    if (d > bestDelta) { best = c; bestDelta = d; }
                }
                if (best == null && !rejectLogged) LogRejected(step);
                if (best != null)
                {
                    candidate = best;
                    candidatePeak = best.ReadValue();
                    SetPhase(Phase.Hold);
                }
                else if (step.optional && t > OptionalTimeout)
                {
                    NextStep();
                }
                else
                {
                    ShowStep(step.optional ? $"(preskačem za {Mathf.CeilToInt(OptionalTimeout - t)} s)" : "");
                }
                break;
            }

            case Phase.Hold:
            {
                float v = candidate.ReadValue();
                float r = rest[candidate];
                if (Mathf.Abs(v - r) > Mathf.Abs(candidatePeak - r)) candidatePeak = v;
                if (Mathf.Abs(v - r) < ReleaseDelta)
                {
                    Commit();
                    NextStep();
                }
                else body.text = Steps[stepIndex].text + "\n\n<size=50%><color=#7CFC7C>OK - sad pusti</color></size>";
                break;
            }

            case Phase.Done:
                if (Time.unscaledTime >= doneUntil) Finish(true);
                break;
        }
    }

    void Begin(InputDevice d)
    {
        device = d;
        running = true;
        stepIndex = 0;
        result = new DriverInput.Binding[(int)DriverInput.Act.Count];

        controls.Clear();
        foreach (var c in d.allControls)
        {
            if (c is AxisControl a && c.children.Count == 0 && !c.synthetic && !c.noisy)
                controls.Add(a);
        }

        prevTimeScale = Time.timeScale;
        prevAudioPause = AudioListener.pause;
        Time.timeScale = 0f;
        AudioListener.pause = true;
        DriverInput.Suspended = true;
        DriverInput.StopRumble();

        // Izbornik iza ne smije reagirati na tipke kontrolera / Space / Enter.
        disabledEs = EventSystem.current;
        if (disabledEs != null) disabledEs.enabled = false;

        BuildUI();
        ResetMeasure();
        SetPhase(Phase.Idle);
        ShowStep("");
        Debug.Log($"[Input] Podešavanje kontrolera: {d.displayName} ({d.layout}), {controls.Count} kontrola.");
        var names = new List<string>();
        foreach (var c in controls) names.Add(c.path.Substring(d.path.Length + 1));
        Debug.Log($"[Input] kontrole za podešavanje: {string.Join(", ", names)}");
    }

    void Finish(bool save)
    {
        if (save && device != null) DriverInput.SaveMapping(device, result);

        running = false;
        device = null;
        Time.timeScale = prevTimeScale;
        AudioListener.pause = prevAudioPause;
        if (canvasGo != null) Destroy(canvasGo);
        // Ulaz se vraća tek idući frame, da Esc/tipka kojom je završeno ne okine i pauzu.
        StartCoroutine(Unsuspend());
    }

    System.Collections.IEnumerator Unsuspend()
    {
        yield return null;
        if (running) yield break;
        DriverInput.Suspended = false;
        if (disabledEs != null) disabledEs.enabled = true;
        disabledEs = null;
        var cb = closed;
        closed = null;
        cb?.Invoke();
    }

    void NextStep()
    {
        stepIndex++;
        if (stepIndex >= Steps.Length)
        {
            phase = Phase.Done;
            doneUntil = Time.unscaledTime + 1.5f;
            title.text = "Kontroler je podešen!";
            body.text = device.displayName;
            footer.text = "Ponovno podešavanje: Postavke > Podesi kontroler";
            return;
        }
        ResetMeasure();
        SetPhase(Phase.Idle);
        ShowStep("");
    }

    void ResetMeasure()
    {
        rest.Clear();
        noise.Clear();
        candidate = null;
        rejectLogged = false;
    }

    // Dijagnostika: nešto je pritisnuto, ali nije prihvaćeno - zapiši zašto (jednom po koraku).
    void LogRejected(Step step)
    {
        foreach (var c in controls)
        {
            if (!rest.TryGetValue(c, out float r)) continue;
            if (Mathf.Abs(c.ReadValue() - r) <= DetectDelta) continue;
            noise.TryGetValue(c, out float n);
            string why = n > NoiseDelta ? "miče se i u mirovanju (šum)" : "već je zauzeto drugom radnjom";
            Debug.Log($"[Input] {step.act}: pritisnuto {c.path.Substring(device.path.Length + 1)}, ali odbijeno - {why}");
            rejectLogged = true;
            return;
        }
    }

    void SetPhase(Phase p)
    {
        phase = p;
        phaseStart = Time.unscaledTime;
    }

    // Os/tipka je već zauzeta drugim korakom (osim para, npr. volan lijevo/desno na istoj osi).
    bool IsUsed(AxisControl c, Step step)
    {
        for (int i = 0; i < result.Length; i++)
        {
            var b = result[i];
            if (b == null || b.control != c) continue;
            if (IsMenuAct(step.act) != IsMenuAct((DriverInput.Act)i)) continue;
            if (step.pair != DriverInput.Act.Count && i == (int)step.pair)
            {
                // Isti smjer iste osi nije drugi smjer.
                float now = c.ReadValue() - rest[c];
                if (Mathf.Sign(now) != Mathf.Sign(b.peak - b.rest)) continue;
            }
            return true;
        }
        return false;
    }

    void Commit()
    {
        var c = candidate;
        float r = rest[c];
        float peak;
        if (c is ButtonControl) peak = candidatePeak;                       // tipka: koliko je stvarno dala
        else if (r < -0.5f) peak = 1f;                                       // okidač koji miruje na -1
        else if (r > 0.5f) peak = -1f;                                       // okidač koji miruje na +1
        else peak = Mathf.Sign(candidatePeak - r) * Mathf.Max(Mathf.Abs(candidatePeak - r), 0.9f) + r; // palica

        result[(int)Steps[stepIndex].act] = new DriverInput.Binding
        {
            control = c,
            path = c.path.Substring(device.path.Length + 1),
            rest = r,
            peak = peak,
        };
        Debug.Log($"[Input] {Steps[stepIndex].act} = {c.path.Substring(device.path.Length + 1)} (mirovanje {r:F2}, puno {peak:F2})");
    }

    // ------------------------------------------------------------------
    // UI
    // ------------------------------------------------------------------
    void ShowStep(string extra)
    {
        if (title == null) return;
        var step = Steps[stepIndex];
        title.text = $"Podešavanje kontrolera  ({stepIndex + 1}/{Steps.Length})";
        body.text = phase == Phase.Idle ? step.text + "\n\n<size=50%>pusti sve tipke...</size>" : step.text;
        footer.text = $"{device.displayName}\nSpace = preskoči korak    Esc = odustani    {extra}";
    }

    void BuildUI()
    {
        if (canvasGo != null) Destroy(canvasGo);
        canvasGo = new GameObject("ControllerSetupCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        var dim = new GameObject("Dim").AddComponent<Image>();
        dim.transform.SetParent(canvasGo.transform, false);
        dim.color = new Color(0f, 0f, 0f, 0.85f);
        dim.rectTransform.anchorMin = Vector2.zero;
        dim.rectTransform.anchorMax = Vector2.one;
        dim.rectTransform.offsetMin = Vector2.zero;
        dim.rectTransform.offsetMax = Vector2.zero;

        title = Label("Title", new Vector2(0f, 330f), new Vector2(1400f, 100f), 52f);
        body = Label("Body", new Vector2(0f, 20f), new Vector2(1400f, 420f), 84f);
        footer = Label("Footer", new Vector2(0f, -380f), new Vector2(1600f, 140f), 30f);
        footer.color = new Color(0.8f, 0.8f, 0.8f, 1f);
    }

    TextMeshProUGUI Label(string objName, Vector2 pos, Vector2 size, float fontSize)
    {
        var go = new GameObject(objName);
        go.transform.SetParent(canvasGo.transform, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.fontSize = fontSize;
        t.fontStyle = FontStyles.Bold;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        t.richText = true;
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = size;
        return t;
    }
}
