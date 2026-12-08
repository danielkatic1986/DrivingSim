using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

// Podešavanje kontrolera u igri - radi s bilo kojim kontrolerom.
// Otvara se iz izbornika (Postavke > Podesi kontroler, vidi SettingsPanel) ili prečacem F1.
// Postavke > Promijeni jednu tipku (OpenPicker) - popis radnji s trenutnim tipkama; odabrana
// radnja (ili par, npr. volan lijevo/desno) se podesi ponovno, ostale veze ostaju.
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
        S(DriverInput.Act.HighBeam,   "DUGA SVJETLA\n<size=60%>npr. klik desne palice (R3)</size>", optional: true),
        S(DriverInput.Act.Horn,       "TRUBA\n<size=60%>npr. klik lijeve palice (L3)</size>", optional: true),
        S(DriverInput.Act.Lights,     "SVJETLA (AUTO / UPALJENA / UGAŠENA)\n<size=60%>npr. tipka Select / Share / View</size>", optional: true),
    };

    // Radnje izbornika smiju koristiti iste tipke kao radnje vožnje (npr. B = ručna kočnica
    // u vožnji i natrag u izborniku), ali ne iste kao druga radnja izbornika.
    static bool IsMenuAct(DriverInput.Act a) =>
        a == DriverInput.Act.MenuUp || a == DriverInput.Act.MenuDown ||
        a == DriverInput.Act.Submit || a == DriverInput.Act.Back;

    static Step S(DriverInput.Act a, string t, bool optional = false, DriverInput.Act pair = DriverInput.Act.Count) =>
        new Step { act = a, text = t, optional = optional, pair = pair };

    const float IdleTime = 0.4f;          // koliko dugo sve mora mirovati prije svakog koraka
    const float IdleMaxTime = 2.5f;       // nakon toga se ono što se i dalje miče proglasi šumom
    const float IdleMoveDelta = 0.06f;    // pomak koji znači "još se miče" (palica se vraća u sredinu)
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

    // Popis radnji - promjena samo jedne (ostale veze ostaju).
    public static void OpenPicker(InputDevice d, System.Action onClosed = null)
    {
        if (d == null) return;
        if (instance == null) Create();
        if (instance.running) return;
        instance.closed = onClosed;
        instance.BeginPicker(d);
    }

    enum Phase { Idle, Wait, Hold, Done, Pick }

    // Stavke popisa "promijeni jednu tipku": radnje u paru se podešavaju zajedno.
    static readonly (string label, DriverInput.Act[] acts)[] PickItems =
    {
        ("Volan", new[] { DriverInput.Act.SteerRight, DriverInput.Act.SteerLeft }),
        ("Gas", new[] { DriverInput.Act.Gas }),
        ("Kočnica / rikverc", new[] { DriverInput.Act.Brake }),
        ("Puna kočnica", new[] { DriverInput.Act.FullBrake }),
        ("Ručna kočnica", new[] { DriverInput.Act.Handbrake }),
        ("Pogled lijevo/desno", new[] { DriverInput.Act.LookRight, DriverInput.Act.LookLeft }),
        ("Vrati na cestu", new[] { DriverInput.Act.Reset }),
        ("Pauza", new[] { DriverInput.Act.Pause }),
        ("Izbornik gore/dolje", new[] { DriverInput.Act.MenuUp, DriverInput.Act.MenuDown }),
        ("Potvrdi u izborniku", new[] { DriverInput.Act.Submit }),
        ("Natrag u izborniku", new[] { DriverInput.Act.Back }),
        ("Svjetla (način)", new[] { DriverInput.Act.Lights }),
        ("Duga svjetla", new[] { DriverInput.Act.HighBeam }),
        ("Truba", new[] { DriverInput.Act.Horn }),
    };

    readonly List<int> queue = new List<int>();   // indeksi u Steps koji se podešavaju
    int queuePos;
    bool single;                                   // promjena jedne radnje (vraća se na popis)
    readonly Dictionary<AxisControl, float> lastMove = new Dictionary<AxisControl, float>();
    readonly HashSet<AxisControl> alwaysNoisy = new HashSet<AxisControl>();
    string rejectMessage;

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
        if (phase == Phase.Pick)
        {
            bool back = (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || DriverInput.BackPressed ||
                        DriverInput.PausePressed;
            if (back) { Finish(false); return; }
            if (canvasGo != null) GamepadUI.KeepSelection(canvasGo.transform);
            return;
        }
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            if (single) { result = pickBackup; ShowPicker(); }   // odustani - stare veze ostaju
            else Finish(false);
            return;
        }
        if (!single && phase != Phase.Done && keyboard != null && keyboard.spaceKey.wasPressedThisFrame) { NextStep(); return; }
        // Backspace = vrati se korak natrag (ako je prethodni krivo upisan).
        if (!single && phase != Phase.Done && queuePos > 0 && keyboard != null && keyboard.backspaceKey.wasPressedThisFrame)
        {
            queuePos--;
            result[(int)Steps[queue[queuePos]].act] = null;
            ResetMeasure();
            SetPhase(Phase.Idle);
            ShowStep("");
            return;
        }

        float t = Time.unscaledTime - phaseStart;
        switch (phase)
        {
            case Phase.Idle:
            {
                // Čekaj da se SVE smiri barem IdleTime (palica koja se vraća u sredinu nakon
                // prošlog koraka se još miče). Prije se pomak u tom trenutku zapamtio kao
                // "šum" i palica se u sljedećem koraku nije mogla odabrati.
                bool allStill = true;
                foreach (var c in controls)
                {
                    float v = c.ReadValue();
                    if (!rest.ContainsKey(c)) { rest[c] = v; lastMove[c] = t; noise[c] = 0f; continue; }
                    if (Mathf.Abs(v - rest[c]) > IdleMoveDelta) { rest[c] = v; lastMove[c] = t; }
                    if (!alwaysNoisy.Contains(c) && t - lastMove[c] < IdleTime) allStill = false;
                }
                bool timeout = t >= IdleMaxTime;
                if (t >= IdleTime && (allStill || timeout))
                {
                    foreach (var c in controls)
                    {
                        bool moving = t - lastMove[c] < IdleTime;
                        if (moving && timeout) alwaysNoisy.Add(c);     // npr. žiroskop - miče se stalno
                        noise[c] = alwaysNoisy.Contains(c) ? 1f : 0f;
                        rest[c] = c.ReadValue();
                    }
                    SetPhase(Phase.Wait);
                }
                break;
            }

            case Phase.Wait:
            {
                var step = Steps[stepIndex];
                AxisControl best = null;
                rejectMessage = null;
                float bestDelta = DetectDelta;
                foreach (var c in controls)
                {
                    if (noise[c] > NoiseDelta || IsUsed(c, step)) continue;
                    float d = Mathf.Abs(c.ReadValue() - rest[c]);
                    if (d > bestDelta) { best = c; bestDelta = d; }
                }
                if (best == null) LogRejected(step);
                if (best != null)
                {
                    candidate = best;
                    candidatePeak = best.ReadValue();
                    SetPhase(Phase.Hold);
                }
                else if (step.optional && !single && t > OptionalTimeout)
                {
                    NextStep();
                }
                else
                {
                    ShowStep(step.optional && !single ? $"(preskačem za {Mathf.CeilToInt(OptionalTimeout - t)} s)" : "");
                    if (rejectMessage != null)
                        body.text = step.text + "\n\n<size=45%><color=#FFB060>" + rejectMessage + "</color></size>";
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
                if (Time.unscaledTime >= doneUntil)
                {
                    if (single) ShowPicker();
                    else Finish(true);
                }
                break;
        }
    }

    void Begin(InputDevice d)
    {
        device = d;
        running = true;
        single = false;
        queue.Clear();
        for (int i = 0; i < Steps.Length; i++) queue.Add(i);
        queuePos = 0;
        stepIndex = queue[0];
        result = new DriverInput.Binding[(int)DriverInput.Act.Count];
        alwaysNoisy.Clear();
        StartSession(d);
        BuildUI();
        ResetMeasure();
        SetPhase(Phase.Idle);
        ShowStep("");
        Debug.Log($"[Input] Podešavanje kontrolera: {d.displayName} ({d.layout}), {controls.Count} kontrola.");
    }

    // Zajedničko za puno podešavanje i popis: kontrole uređaja, igra stoji.
    void StartSession(InputDevice d)
    {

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

        var names = new List<string>();
        foreach (var c in controls) names.Add(c.path.Substring(d.path.Length + 1));
        Debug.Log($"[Input] kontrole za podešavanje: {string.Join(", ", names)}");
    }

    void Finish(bool save)
    {
        UnblockMenuBehind();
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

    // ------------------------------------------------------------------
    // Promjena jedne radnje
    // ------------------------------------------------------------------
    void BeginPicker(InputDevice d)
    {
        device = d;
        running = true;
        single = true;
        alwaysNoisy.Clear();
        result = DriverInput.CurrentBindings(d);
        StartSession(d);
        ShowPicker();
    }

    void ShowPicker()
    {
        phase = Phase.Pick;
        DriverInput.Suspended = false;                       // izbornik popisa radi i kontrolerom
        if (disabledEs == null) disabledEs = EventSystem.current;
        if (disabledEs != null) disabledEs.enabled = true;
        if (EventSystem.current == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            disabledEs = es.GetComponent<EventSystem>();
        }

        BuildUI();
        canvasGo.AddComponent<GraphicRaycaster>();
        BlockMenuBehind();
        var dimImg = canvasGo.transform.Find("Dim")?.GetComponent<Image>();
        if (dimImg != null) dimImg.color = new Color(0f, 0f, 0f, 0.96f);   // izbornik iza se ne vidi
        title.text = "Promijeni jednu tipku";
        title.rectTransform.anchoredPosition = new Vector2(0f, 430f);
        body.text = "";
        footer.text = $"{device.displayName}\nOdaberi radnju    Esc / B = gotovo";
        footer.rectTransform.anchoredPosition = new Vector2(0f, -440f);

        Button first = null;
        int rows = Mathf.CeilToInt(PickItems.Length / 2f);
        for (int i = 0; i < PickItems.Length; i++)
        {
            int index = i;
            var item = PickItems[i];
            string current = BindingText(item.acts);
            float x = i < rows ? -400f : 400f;
            float y = 300f - (i % rows) * 92f;
            var b = MakeButton($"{item.label}:  <color=#B8B8B8>{current}</color>", new Vector2(x, y), () => PickItem(index));
            if (first == null) first = b;
        }
        MakeButton("Gotovo", new Vector2(400f, 300f - (rows - 1) * 92f - (PickItems.Length % 2 == 1 ? 0f : 92f)), () => Finish(false));
        if (EventSystem.current != null && first != null) EventSystem.current.SetSelectedGameObject(first.gameObject);
    }

    string BindingText(DriverInput.Act[] acts)
    {
        var parts = new List<string>();
        foreach (var a in acts)
        {
            var b = result[(int)a];
            string p = b != null && b.control != null ? b.path : "-";
            if (acts.Length > 1 && b != null && b.control != null && !(b.control is ButtonControl))
                p += (b.peak - b.rest) > 0f ? " +" : " -";
            if (!parts.Contains(p)) parts.Add(p);
        }
        return string.Join(" / ", parts);
    }

    DriverInput.Binding[] pickBackup;

    // Gumbi izbornika iza popisa (Postavke) ne smiju biti dostupni strelicama / d-padom
    // ni mišem - isključi im interakciju dok je popis otvoren, pa je vrati na kraju.
    readonly List<Selectable> blocked = new List<Selectable>();

    void BlockMenuBehind()
    {
        if (blocked.Count > 0) return;
        foreach (var sel in FindObjectsByType<Selectable>(FindObjectsSortMode.None))
        {
            if (sel == null || !sel.interactable) continue;
            if (canvasGo != null && sel.transform.IsChildOf(canvasGo.transform)) continue;
            sel.interactable = false;
            blocked.Add(sel);
        }
    }

    void UnblockMenuBehind()
    {
        foreach (var sel in blocked)
            if (sel != null) sel.interactable = true;
        blocked.Clear();
    }

    void PickItem(int index)
    {
        pickBackup = (DriverInput.Binding[])result.Clone();
        queue.Clear();
        foreach (var a in PickItems[index].acts)
            for (int i = 0; i < Steps.Length; i++)
                if (Steps[i].act == a) { queue.Add(i); result[(int)a] = null; }   // stara veza ne smije smetati
        if (queue.Count == 0) return;
        queuePos = 0;
        stepIndex = queue[0];

        // Podešavanje: ulaz isključen, izbornik ne reagira.
        DriverInput.Suspended = true;
        if (disabledEs != null) disabledEs.enabled = false;
        BuildUI();
        ResetMeasure();
        SetPhase(Phase.Idle);
        ShowStep("");
    }

    Button MakeButton(string text, Vector2 pos, UnityEngine.Events.UnityAction click)
    {
        var go = new GameObject("Button", typeof(RectTransform));
        go.transform.SetParent(canvasGo.transform, false);
        var img = go.AddComponent<Image>();
        var b = go.AddComponent<Button>();
        b.targetGraphic = img;
        b.onClick.AddListener(click);
        ((RectTransform)go.transform).anchoredPosition = pos;
        var label = Label("Text", Vector2.zero, new Vector2(740f, 72f), 30f);
        label.transform.SetParent(go.transform, false);
        label.rectTransform.anchoredPosition = Vector2.zero;
        label.text = text;
        MenuStyle.Apply(b, new Vector2(760f, 76f));
        return b;
    }

    void NextStep()
    {
        queuePos++;
        if (queuePos < queue.Count) stepIndex = queue[queuePos];
        if (queuePos >= queue.Count && single)
        {
            DriverInput.SaveMapping(device, result);
            phase = Phase.Done;
            doneUntil = Time.unscaledTime + 1.0f;
            title.text = "Spremljeno";
            body.text = "";
            footer.text = "";
            return;
        }
        if (queuePos >= queue.Count)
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
        lastMove.Clear();
        candidate = null;
        rejectMessage = null;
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
            string path = c.path.Substring(device.path.Length + 1);
            string why = n > NoiseDelta ? "miče se i u mirovanju (šum)" : "već je zauzeto: " + UsedBy(c, step);
            rejectMessage = $"{path} - {why}";
            if (!rejectLogged) Debug.Log($"[Input] {step.act}: pritisnuto {path}, ali odbijeno - {why}");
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
            if (ArePair(step.act, (DriverInput.Act)i))
            {
                // Isti smjer iste osi nije drugi smjer.
                float now = c.ReadValue() - rest[c];
                if (Mathf.Sign(now) != Mathf.Sign(b.peak - b.rest)) continue;
            }
            return true;
        }
        return false;
    }

    static bool ArePair(DriverInput.Act a, DriverInput.Act b)
    {
        foreach (var s in Steps)
            if ((s.act == a && s.pair == b) || (s.act == b && s.pair == a)) return true;
        return false;
    }

    string UsedBy(AxisControl c, Step step)
    {
        for (int i = 0; i < result.Length; i++)
            if (result[i] != null && result[i].control == c) return DriverInput.ActName((DriverInput.Act)i);
        return "?";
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
        title.text = single ? "Promjena tipke" : $"Podešavanje kontrolera  ({queuePos + 1}/{queue.Count})";
        body.text = phase == Phase.Idle ? step.text + "\n\n<size=50%>pusti sve tipke...</size>" : step.text;
        footer.text = single
            ? $"{device.displayName}\nEsc = natrag na popis (bez promjene)"
            : $"{device.displayName}\nSpace = preskoči korak    Backspace = korak natrag    Esc = odustani    {extra}";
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
