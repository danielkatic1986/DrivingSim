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
    public int Score => Mathf.Max(0, 100 - 15 * Crashes - 10 * Resets);
    public float Progress01 => goal == ScenarioGoal.Duration
        ? Mathf.Clamp01(ElapsedSeconds / Mathf.Max(1f, durationMinutes * 60f))
        : Mathf.Clamp01(DistanceMeters / Mathf.Max(1f, distanceKm * 1000f));

    public event System.Action ScenarioStarted;
    public event System.Action ScenarioFinished;

    CarController car;
    float stateTime;
    int crashesAtStart, resetsAtStart;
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
                car.SetControlsLocked(false);
                bigText.text = "KRENI!";
                smallText.text = "";
                overlay.SetActive(countdownSeconds > 0 || showIntro);
                Debug.Log($"[Scenarij] početak: {scenarioName} ({GoalText()}) u {System.DateTime.Now:HH:mm:ss}");
                ScenarioStarted?.Invoke();
                break;
        }
    }

    // Završi scenarij ručno (npr. iz drugog skripta) ili kad se dosegne cilj.
    public void Finish()
    {
        if (Current == State.Finished) return;
        Current = State.Finished;
        stateTime = 0f;
        car.SetControlsLocked(true);

        Debug.Log($"[Scenarij] kraj: {scenarioName} | vrijeme {FormatTime(ElapsedSeconds)} | " +
                  $"put {DistanceMeters / 1000f:F2} km | prosjek {AverageSpeedKmh:F0} km/h | " +
                  $"najveća {MaxSpeedKmh:F0} km/h | sudari {Crashes} | vraćanja {Resets} | ocjena {Score}");
        ScenarioFinished?.Invoke();

        if (showResults) ShowResults();
    }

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
        bg.rectTransform.sizeDelta = new Vector2(820f, 700f);

        Label(panel.transform, "Title", new Vector2(0f, 280f), new Vector2(760f, 80f), 56f, FontStyles.Bold).text = "Vožnja završena";
        Label(panel.transform, "Scenario", new Vector2(0f, 215f), new Vector2(760f, 50f), 30f, FontStyles.Normal).text = scenarioName;

        string names = "Vrijeme\nPrijeđeno\nProsječna brzina\nNajveća brzina\nSudari\nVraćanja na cestu";
        string values =
            $"{FormatTime(ElapsedSeconds)}\n{DistanceMeters / 1000f:F1} km\n{AverageSpeedKmh:F0} km/h\n" +
            $"{MaxSpeedKmh:F0} km/h\n{Crashes}\n{Resets}";
        var left = Label(panel.transform, "StatNames", new Vector2(-120f, 30f), new Vector2(400f, 300f), 34f, FontStyles.Normal);
        left.alignment = TextAlignmentOptions.Left;
        left.text = names;
        var right = Label(panel.transform, "StatValues", new Vector2(180f, 30f), new Vector2(240f, 300f), 34f, FontStyles.Bold);
        right.alignment = TextAlignmentOptions.Right;
        right.text = values;

        var score = Label(panel.transform, "Score", new Vector2(0f, -170f), new Vector2(760f, 70f), 46f, FontStyles.Bold);
        score.text = $"Ocjena: {Score} / 100 - {Grade(Score)}";

        var retry = MakeButton(panel.transform, "Ponovi (Enter / A)", new Vector2(-190f, -280f), Restart);
        MakeButton(panel.transform, "Glavni izbornik", new Vector2(190f, -280f), GoToMenu);

        // Ponovi je odmah odabran: Enter / A ga aktivira, strelice / d-pad mijenjaju gumb.
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(retry);
    }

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
        t.enableWordWrapping = true;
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
