using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public enum ScenarioGoal
{
    Duration,   // vozi zadano vrijeme
    Distance,   // prijeđi zadanu udaljenost
}

// Scenarij vožnje: početak (naslov, cilj, odbrojavanje), vožnja do cilja (trajanje ili
// udaljenost) i kraj (auto se zaustavi, prikaže se rezultat). Ista igra služi i za
// zabavu i za istraživanje - uvod, rezultat i prikaz preostalog mogu se isključiti.
//
// Ako u sceni nema ScenarioManagera, sam se stvori uz auto kojim upravlja igrač.
// Za vlastite postavke dodaj komponentu na neki objekt u sceni.
public class ScenarioManager : MonoBehaviour
{
    public static ScenarioManager Active { get; private set; }

    [Header("Scenarij")]
    [Tooltip("Naziv, opis, trajanje i događaje uzmi iz scenarija odabranog u izborniku (ScenarioCatalog).")]
    public bool useSelectedScenario = true;
    public string scenarioName = "Autocesta";
    [TextArea] public string description =
        "Vozi autocestom do kraja scenarija.\nDrži se svoje trake i izbjegavaj sudare.";
    public ScenarioGoal goal = ScenarioGoal.Duration;
    [Tooltip("Trajanje vožnje (min) - za cilj 'Duration'.")]
    public float durationMinutes = 15f;
    [Tooltip("Udaljenost (km) - za cilj 'Distance'.")]
    public float distanceKm = 20f;

    [Header("Početak")]
    [Tooltip("Prikaži naslov i opis scenarija prije odbrojavanja.")]
    public bool showIntro = true;
    public float introSeconds = 4f;
    [Tooltip("Odbrojavanje prije polaska (s). 0 = bez odbrojavanja.")]
    public int countdownSeconds = 3;

    [Header("Tijekom vožnje")]
    [Tooltip("Preostalo vrijeme / udaljenost na ekranu u autu (navigacija).")]
    public bool showProgressOnNavScreen = true;

    [Header("Kraj")]
    [Tooltip("Prikaži zaslon s rezultatom. Isključi za istraživanje ako rezultat ne smije utjecati na ispitanika.")]
    public bool showResults = true;
    public string mainMenuScene = "MainMenu";

    public enum State { Intro, Countdown, Driving, Finished }
    public State Current { get; private set; } = State.Intro;

    // Rezultat (i za bilježenje podataka u fazi 3)
    public float ElapsedSeconds { get; private set; }
    public float DistanceMeters { get; private set; }
    public float MaxSpeedKmh { get; private set; }
    public float AverageSpeedKmh => ElapsedSeconds > 1f ? DistanceMeters / ElapsedSeconds * 3.6f : 0f;
    public int Crashes => car != null ? car.CrashCount - crashesAtStart : 0;
    public int Resets => car != null ? car.ResetCount - resetsAtStart : 0;
    public int BarrierHits => car != null ? car.BarrierHits - barrierAtStart : 0;
    public int SpeedViolations => speedMonitor != null ? speedMonitor.Violations : 0;
    public float SecondsOverLimit => speedMonitor != null ? speedMonitor.SecondsOverLimit : 0f;
    public SpeedMonitor Speed => speedMonitor;
    public CriticalEventManager Events => events;
    public ScenarioDefinition Definition { get; private set; }
    public int Score => Mathf.Max(0, 100 - 15 * Crashes - 10 * Resets - 5 * SpeedViolations);
    public float Progress01 => goal == ScenarioGoal.Duration
        ? Mathf.Clamp01(ElapsedSeconds / Mathf.Max(1f, durationMinutes * 60f))
        : Mathf.Clamp01(DistanceMeters / Mathf.Max(1f, distanceKm * 1000f));

    public event System.Action ScenarioStarted;
    public event System.Action ScenarioFinished;

    CarController car;
    SpeedMonitor speedMonitor;
    CriticalEventManager events;
    int loggedCrashes, loggedResets;
    float stateTime;
    int crashesAtStart, resetsAtStart, barrierAtStart, loggedBarrier;
    bool hornDown;
    float hornStart;
    public int HornCount { get; private set; }
    public int PauseCount { get; private set; }
    public float PausedSeconds { get; private set; }   // ukupno trajanje pauza (stvarno vrijeme)
    float pauseStart = -1f;
    GameObject canvasGo, overlay, resultsPanel;
    TextMeshProUGUI bigText, smallText;

    // ------------------------------------------------------------------
    // Automatsko stvaranje
    // ------------------------------------------------------------------
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (FindAnyObjectByType<ScenarioManager>() != null) return;
        foreach (var c in FindObjectsByType<CarController>(FindObjectsSortMode.None))
            if (c.acceptInput)
            {
                new GameObject("ScenarioManager").AddComponent<ScenarioManager>();
                return;
            }
    }

    void Awake() => Active = this;

    void OnDestroy()
    {
        if (Active == this) Active = null;
        if (canvasGo != null) Destroy(canvasGo);
        // Vožnja prekinuta (izlaz u izbornik, Ponovi, zatvaranje igre) - zatvori dnevnik.
        if (SessionLog.IsOpen && Current == State.Driving)
            SessionLog.End(($"prekinuto; vrijeme_s={ElapsedSeconds:0.0}; put_m={DistanceMeters:0}; " +
                            $"prekoracenja={SpeedViolations}; pauze={PauseCount}; " +
                            $"pauze_s={PausedSeconds + (pauseStart >= 0f ? Time.realtimeSinceStartup - pauseStart : 0f):0.0}").Replace(',', '.'));
    }

    void Start()
    {
        foreach (var c in FindObjectsByType<CarController>(FindObjectsSortMode.None))
            if (c.acceptInput) { car = c; break; }
        if (car == null)
        {
            Debug.LogWarning("[Scenarij] nema auta kojim upravlja igrač - scenarij se ne pokreće.");
            enabled = false;
            return;
        }

        if (useSelectedScenario)
        {
            Definition = ScenarioCatalog.Current;
            scenarioName = Definition.name;
            description = Definition.description;
            goal = ScenarioGoal.Duration;
            durationMinutes = Definition.durationMinutes;
        }

        GameSettings.ApplyTimeOfDay();   // dan / noć / izmjena (Postavke)
        var highwayGen = FindAnyObjectByType<HighwayGenerator>();
        if (highwayGen != null) GameSettings.ApplyVisibility(highwayGen.halfLength);
        speedMonitor = gameObject.AddComponent<SpeedMonitor>();
        speedMonitor.Init(car, this);
        events = gameObject.AddComponent<CriticalEventManager>();
        events.Init(this, car, Definition);
        if (Definition != null && Definition.guidedTraining)
            gameObject.AddComponent<TrainingGuide>().Init(this, car);
        BuildOverlay();
        car.SetControlsLocked(true);
        Enter(showIntro ? State.Intro : State.Countdown);
    }

    void Update()
    {
        if (car == null) return;
        stateTime += Time.deltaTime;

        switch (Current)
        {
            case State.Intro:
                if (stateTime >= introSeconds) Enter(State.Countdown);
                break;

            case State.Countdown:
                int left = Mathf.CeilToInt(countdownSeconds - stateTime);
                if (left > 0) bigText.text = left.ToString();
                else Enter(State.Driving);
                break;

            case State.Driving:
                // "KRENI!" kratko ostane na ekranu, pa nestane.
                if (overlay.activeSelf && stateTime > 1.2f) overlay.SetActive(false);

                float speedKmh = car.SpeedKmh;
                if (Crashes != loggedCrashes)
                {
                    loggedCrashes = Crashes;
                    SessionLog.Event("sudar", speedKmh, CurrentLimit, DistanceMeters,
                        $"ukupno={Crashes}; s={car.LastCrashWith}; brzina_udarca_kmh={car.LastCrashImpactKmh:0.0}".Replace(',', '.'));
                }
                // Truba: početak i trajanje.
                bool horn = DriverInput.Horn;
                if (horn && !hornDown) { hornDown = true; hornStart = Time.time; SessionLog.Event("truba", speedKmh, CurrentLimit, DistanceMeters, ""); HornCount++; }
                else if (!horn && hornDown)
                {
                    hornDown = false;
                    SessionLog.Event("truba_kraj", speedKmh, CurrentLimit, DistanceMeters,
                        $"trajanje_s={(Time.time - hornStart):0.00}".Replace(',', '.'));
                }
                if (BarrierHits != loggedBarrier)
                {
                    loggedBarrier = BarrierHits;
                    SessionLog.Event("udarac_ograda", speedKmh, CurrentLimit, DistanceMeters,
                        $"ukupno={BarrierHits}; brzina_udarca_kmh={car.LastBarrierImpactKmh:0.0}".Replace(',', '.'));
                }
                if (Resets != loggedResets)
                {
                    loggedResets = Resets;
                    SessionLog.Event("vracanje", speedKmh, CurrentLimit, DistanceMeters, $"ukupno={Resets}");
                }
                ElapsedSeconds += Time.deltaTime;
                DistanceMeters += speedKmh / 3.6f * Time.deltaTime;
                MaxSpeedKmh = Mathf.Max(MaxSpeedKmh, speedKmh);
                if (Progress01 >= 1f) Finish();
                break;

            case State.Finished:
                // Enter i A na kontroleru idu kroz UI (Submit) na odabrani gumb.
                if (resultsPanel != null) GamepadUI.KeepSelection(resultsPanel.transform);
                break;
        }
    }

    void Enter(State s)
    {
        Current = s;
        stateTime = 0f;
        switch (s)
        {
            case State.Intro:
                overlay.SetActive(true);
                bigText.text = scenarioName;
                smallText.text = description + "\n\n" + GoalText();
                break;

            case State.Countdown:
                if (countdownSeconds <= 0) { Enter(State.Driving); return; }
                overlay.SetActive(true);
                bigText.text = countdownSeconds.ToString();
                smallText.text = GoalText();
                break;

            case State.Driving:
                crashesAtStart = car.CrashCount;
                resetsAtStart = car.ResetCount;
                barrierAtStart = car.BarrierHits;
                loggedBarrier = 0;
                car.SetControlsLocked(false);
                bigText.text = "KRENI!";
                smallText.text = "";
                overlay.SetActive(countdownSeconds > 0 || showIntro);
                Debug.Log($"[Scenarij] početak: {scenarioName} ({GoalText()}) u {System.DateTime.Now:HH:mm:ss}");
                loggedCrashes = 0;
                loggedResets = 0;
                SessionLog.Begin(scenarioName, StartDetails());
                ScenarioStarted?.Invoke();
                break;
        }
    }

    // Sve što određuje uvjete vožnje - za red 'pocetak' u dnevniku (ponovljivost).
    string StartDetails()
    {
        var hw = FindAnyObjectByType<HighwayGenerator>();
        var tm = TrafficManager.Instance;
        string s = $"id={(Definition != null ? Definition.id : "rucno")}; cilj={GoalText()}; " +
                   $"doba_dana={GameSettings.DayLabel(GameSettings.Day)}; vrijeme={GameSettings.WeatherLabel(GameSettings.Weather)}; " +
                   $"seed_ceste={(hw != null ? hw.RoadSeed : 0)}; zavoji={(hw != null ? hw.turnChance : 0f):0.###}; " +
                   $"promet={(tm != null ? tm.level.ToString() : "nema")}; seed_prometa={(tm != null ? tm.seed : 0)}; " +
                   $"tolerancija_kmh={(speedMonitor != null ? speedMonitor.toleranceKmh : 0f)}; " +
                   $"dogadaji={(events != null ? events.ScheduleText() : "")}; verzija={Application.version}";
        return s.Replace(',', '.');
    }

    // Završi scenarij ručno (npr. iz drugog skripta) ili kad se dosegne cilj.
    public void Finish()
    {
        if (Current == State.Finished) return;
        Current = State.Finished;
        stateTime = 0f;
        car.SetControlsLocked(true);
        if (speedMonitor != null) speedMonitor.Flush();

        Debug.Log($"[Scenarij] kraj: {scenarioName} | vrijeme {FormatTime(ElapsedSeconds)} | " +
                  $"put {DistanceMeters / 1000f:F2} km | prosjek {AverageSpeedKmh:F0} km/h | " +
                  $"najveća {MaxSpeedKmh:F0} km/h | sudari {Crashes} | vraćanja {Resets} | " +
                  $"prekoračenja brzine {SpeedViolations} ({SecondsOverLimit:F0} s) | ocjena {Score}");
        SessionLog.End(
            ($"vrijeme_s={ElapsedSeconds:0.0}; put_m={DistanceMeters:0}; prosjek_kmh={AverageSpeedKmh:0.0}; " +
             $"najveca_kmh={MaxSpeedKmh:0.0}; sudari={Crashes}; udarci_ograda={BarrierHits}; vracanja={Resets}; " +
             $"prekoracenja={SpeedViolations}; s_iznad_ogranicenja={SecondsOverLimit:0.0}; " +
             $"kd_pojavljeni={EventsTriggered}; kd_preskoceni={(events != null ? events.Skipped : 0)}; " +
             $"kd_s_reakcijom={(events != null ? events.Reacted : 0)}; kd_prosjecni_rt_ms={(events != null ? events.AverageReactionMs : 0f):0}; " +
             $"kd_sudari={(events != null ? events.EventCrashes : 0)}; pauze={PauseCount}; pauze_s={PausedSeconds:0.0}; " +
             $"ocjena={Score}").Replace(',', '.'),
            car.SpeedKmh, CurrentLimit, DistanceMeters);
        ScenarioFinished?.Invoke();

        if (showResults) ShowResults();
    }

    int EventsTriggered => events != null ? events.Triggered : 0;

    // Pauza (PauseMenu): upisuje se u dnevnik, jer t_ms teče i dok je igra pauzirana.
    public void OnPauseChanged(bool paused)
    {
        if (Current != State.Driving || car == null) return;
        if (paused && pauseStart < 0f)
        {
            pauseStart = Time.realtimeSinceStartup;
            PauseCount++;
            SessionLog.Event("pauza", car.SpeedKmh, CurrentLimit, DistanceMeters, $"ukupno={PauseCount}");
        }
        else if (!paused && pauseStart >= 0f)
        {
            float d = Time.realtimeSinceStartup - pauseStart;
            pauseStart = -1f;
            PausedSeconds += d;
            SessionLog.Event("nastavak", car.SpeedKmh, CurrentLimit, DistanceMeters,
                $"trajanje_s={d:0.0}".Replace(',', '.'));
        }
    }

    // Trenutno ograničenje brzine na mjestu auta (0 = nepoznato).
    public int CurrentLimit => speedMonitor != null ? speedMonitor.CurrentLimit : 0;

    // Tekst za ekran u autu: preostalo vrijeme ili udaljenost.
    public string ProgressText
    {
        get
        {
            if (Current != State.Driving) return Current == State.Finished ? "Cilj" : "";
            if (goal == ScenarioGoal.Duration)
                return "Još " + FormatTime(Mathf.Max(0f, durationMinutes * 60f - ElapsedSeconds));
            return $"Još {Mathf.Max(0f, distanceKm - DistanceMeters / 1000f):F1} km";
        }
    }

    string GoalText() => goal == ScenarioGoal.Duration
        ? $"Cilj: vozi {durationMinutes:0.#} min"
        : $"Cilj: prijeđi {distanceKm:0.#} km";

    static string FormatTime(float seconds)
    {
        int s = Mathf.FloorToInt(seconds);
        return $"{s / 60}:{s % 60:00}";
    }

    static string Grade(int score) =>
        score >= 90 ? "Odlično" :
        score >= 75 ? "Vrlo dobro" :
        score >= 60 ? "Dobro" :
        score >= 40 ? "Dovoljno" : "Potrebno još vježbe";

    void Restart()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    void GoToMenu()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(mainMenuScene);
    }

    // ------------------------------------------------------------------
    // Sučelje (gradi se u kodu)
    // ------------------------------------------------------------------
    void BuildOverlay()
    {
        canvasGo = new GameObject("ScenarioCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        canvasGo.AddComponent<GraphicRaycaster>();

        overlay = new GameObject("Intro");
        overlay.transform.SetParent(canvasGo.transform, false);
        Stretch(overlay.AddComponent<RectTransform>());

        bigText = Label(overlay.transform, "Title", new Vector2(0f, 120f), new Vector2(1400f, 220f), 120f, FontStyles.Bold);
        smallText = Label(overlay.transform, "Subtitle", new Vector2(0f, -110f), new Vector2(1400f, 300f), 40f, FontStyles.Normal);
        overlay.SetActive(false);
    }

    void ShowResults()
    {
        overlay.SetActive(false);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        EnsureEventSystem();

        resultsPanel = new GameObject("Results");
        resultsPanel.transform.SetParent(canvasGo.transform, false);
        var dim = resultsPanel.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.55f);
        Stretch(dim.rectTransform);

        var panel = new GameObject("Panel");
        panel.transform.SetParent(resultsPanel.transform, false);
        var bg = panel.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.09f, 0.11f, 0.94f);
        bg.rectTransform.sizeDelta = new Vector2(820f, 840f);

        Label(panel.transform, "Title", new Vector2(0f, 330f), new Vector2(760f, 80f), 56f, FontStyles.Bold).text = "Vožnja završena";
        Label(panel.transform, "Scenario", new Vector2(0f, 265f), new Vector2(760f, 50f), 30f, FontStyles.Normal).text = scenarioName;

        GetStats(out string names, out string values);
        var left = Label(panel.transform, "StatNames", new Vector2(-120f, 40f), new Vector2(400f, 420f), 30f, FontStyles.Normal);
        left.alignment = TextAlignmentOptions.Left;
        left.text = names;
        var right = Label(panel.transform, "StatValues", new Vector2(180f, 40f), new Vector2(240f, 420f), 30f, FontStyles.Bold);
        right.alignment = TextAlignmentOptions.Right;
        right.text = values;

        var score = Label(panel.transform, "Score", new Vector2(0f, -210f), new Vector2(760f, 70f), 46f, FontStyles.Bold);
        score.text = $"Ocjena: {Score} / 100 - {Grade(Score)}";

        var retry = MakeButton(panel.transform, "Ponovi (Enter / A)", new Vector2(-190f, -320f), Restart);
        MakeButton(panel.transform, "Glavni izbornik", new Vector2(190f, -320f), GoToMenu);

        // Ponovi je odmah odabran: Enter / A ga aktivira, strelice / d-pad mijenjaju gumb.
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(retry);
    }

    // Statistika vožnje (dva stupca: nazivi i vrijednosti) - za zaslon na kraju i za pauzu.
    public void GetStats(out string names, out string values)
    {
        names = "Vrijeme\nPrijeđeno\nProsječna brzina\nNajveća brzina\nSudari\nUdarci u ogradu\nVraćanja na cestu\n" +
                "Prekoračenja brzine\nVrijeme iznad ograničenja";
        values =
            $"{FormatTime(ElapsedSeconds)}\n{DistanceMeters / 1000f:F1} km\n{AverageSpeedKmh:F0} km/h\n" +
            $"{MaxSpeedKmh:F0} km/h\n{Crashes}\n{BarrierHits}\n{Resets}\n{SpeedViolations}\n{FormatTime(SecondsOverLimit)}";
        if (EventsTriggered > 0)
        {
            names += "\nKritične situacije\nProsječno vrijeme reakcije";
            values += $"\n{EventsTriggered}\n" +
                      (events.Reacted > 0 ? $"{events.AverageReactionMs / 1000f:F2} s" : "-");
        }
    }

    public string StatsTitle => $"{scenarioName}  ·  {ProgressText}  ·  ocjena {Score} / 100";

    static void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        var es = new GameObject("EventSystem");
        es.AddComponent<EventSystem>();
        es.AddComponent<InputSystemUIInputModule>();
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    static TextMeshProUGUI Label(Transform parent, string objName, Vector2 pos, Vector2 size, float fontSize, FontStyles style)
    {
        var go = new GameObject(objName);
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.outlineWidth = 0.15f;
        t.outlineColor = new Color32(0, 0, 0, 200);
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = size;
        return t;
    }

    static GameObject MakeButton(Transform parent, string text, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject("Button_" + text);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = new Color(0.2f, 0.42f, 0.75f, 1f);
        img.rectTransform.anchoredPosition = pos;
        img.rectTransform.sizeDelta = new Vector2(340f, 80f);
        var btn = go.AddComponent<UnityEngine.UI.Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        var label = Label(go.transform, "Label", Vector2.zero, new Vector2(340f, 80f), 32f, FontStyles.Bold);
        label.text = text;
        label.outlineWidth = 0f;
        MenuStyle.Apply(btn, new Vector2(360f, 80f));   // isti izgled kao gumbi izbornika
        return go;
    }
}
