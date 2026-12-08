using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Vođeni trening (scenarij "trening"): na početku vožnje igrač redom izvršava zadatke
// (gas, kočnica, promjena trake, pogled, svjetla i duga svjetla, puno kočenje). Zadatak i tipke
// (tipkovnica i kontroler) pišu na vrhu ekrana; sljedeći dolazi kad se trenutni izvrši.
// Nakon zadnjeg slijedi slobodna vožnja do kraja treninga.
// Svaki izvršeni korak ide u dnevnik: trening_korak (korak, trajanje_s).
public class TrainingGuide : MonoBehaviour
{
    [Tooltip("Koliko dugo (s) se nakon izvršenog zadatka prikazuje 'Odlično!'.")]
    public float doneSeconds = 1.2f;

    struct Step
    {
        public string id, text, keys;
        public System.Func<TrainingGuide, bool> done;
        public float minSeconds;    // informativni korak: prođe sam nakon toliko sekundi
    }

    ScenarioManager scenario;
    CarController car;
    HighwayGenerator highway;
    Step[] steps;
    int index = -1;
    float stepStart, doneAt = -1f;
    bool lookedLeft, lookedRight;
    GameObject box;
    TextMeshProUGUI title, hint;

    public bool Finished => steps != null && index >= steps.Length;

    public void Init(ScenarioManager scenarioManager, CarController playerCar)
    {
        scenario = scenarioManager;
        car = playerCar;
        highway = FindAnyObjectByType<HighwayGenerator>();

        steps = new[]
        {
            new Step { id = "gas", text = "Ubrzaj do 50 km/h", keys = "W  ·  kontroler: RT",
                       done = g => g.car.SpeedKmh >= 50f },
            new Step { id = "kocnica", text = "Zakoči - uspori ispod 30 km/h", keys = "S  ·  kontroler: LT",
                       done = g => g.car.SpeedKmh < 30f },
            new Step { id = "gas2", text = "Ponovno ubrzaj do 70 km/h", keys = "W  ·  kontroler: RT",
                       done = g => g.car.SpeedKmh >= 70f },
            new Step { id = "lijeva_traka", text = "Prijeđi u lijevu traku", keys = "A / D  ·  kontroler: lijeva palica",
                       done = g => g.Lane() == 0 },
            new Step { id = "desna_traka", text = "Vrati se u desnu traku", keys = "A / D  ·  kontroler: lijeva palica",
                       done = g => g.Lane() == 1 },
            new Step { id = "pogled", text = "Pogledaj lijevo i desno (retrovizori, mrtvi kut)", keys = "Q / E  ·  kontroler: desna palica",
                       done = g => g.lookedLeft && g.lookedRight },
            new Step { id = "svjetla", text = "Upali svjetla (oznaka SVJETLA na ploči)", keys = "H  ·  kontroler: Select (mijenja AUTO / upaljena / ugašena)",
                       done = g => Headlights.CurrentMode == Headlights.Mode.On },
            new Step { id = "duga_svjetla", text = "Upali i ugasi duga svjetla (oznaka DUGA)", keys = "G  ·  kontroler: R3 (pritisni desnu palicu)",
                       done = g => g.highBeamToggles >= 2 },
            new Step { id = "svjetla_auto", text = "Vrati svjetla na AUTO", keys = "H  ·  kontroler: Select",
                       done = g => Headlights.CurrentMode == Headlights.Mode.Auto },
            new Step { id = "puno_kocenje", text = "Naglo zakoči do kraja (ispod 20 km/h)", keys = "Space  ·  kontroler: X",
                       done = g => DriverInput.FullBrake && g.car.SpeedKmh < 20f },
            new Step { id = "ogranicenja", text = "Prati znakove ograničenja brzine", keys = "Brzina na ploči postane crvena kad voziš prebrzo",
                       done = g => false, minSeconds = 6f },
            new Step { id = "vracanje", text = "Ako se zaglaviš ili izletiš, auto se vraća na cestu", keys = "R  ·  kontroler: Y  (bilježi se u rezultat)",
                       done = g => false, minSeconds = 6f },
        };

        BuildUi();
        Next();
    }

    int highBeamToggles;

    int Lane()
    {
        if (highway == null || !highway.TryGetRoutePosition(car.transform.position, out _, out float lat)) return -1;
        return highway.LaneAtLateral(lat);
    }

    void Update()
    {
        if (scenario == null || steps == null || Finished) return;
        if (Time.timeScale <= 0f) return;
        bool driving = scenario.Current == ScenarioManager.State.Driving;
        box.SetActive(driving);
        if (!driving) return;

        if (DriverInput.HighBeamPressed) highBeamToggles++;
        float look = DriverInput.Look;
        if (look < -0.6f) lookedLeft = true;
        if (look > 0.6f) lookedRight = true;

        if (doneAt >= 0f)
        {
            if (Time.time - doneAt >= doneSeconds) Next();
            return;
        }

        var s = steps[index];
        bool done = s.minSeconds > 0f ? Time.time - stepStart >= s.minSeconds : s.done(this);
        if (!done) return;

        float took = Time.time - stepStart;
        SessionLog.Event("trening_korak", car.SpeedKmh, scenario.CurrentLimit, scenario.DistanceMeters,
            $"korak={index + 1}; id={s.id}; trajanje_s={took.ToString("0.0", CultureInfo.InvariantCulture)}");
        doneAt = Time.time;
        title.text = "<color=#7CFC7C>Odlično!</color>";
        hint.text = "";
    }

    void Next()
    {
        index++;
        doneAt = -1f;
        stepStart = Time.time;
        lookedLeft = lookedRight = false;
        highBeamToggles = 0;
        if (Finished)
        {
            SessionLog.Event("trening_vodjeni_kraj", car.SpeedKmh, scenario.CurrentLimit, scenario.DistanceMeters, "");
            title.text = "Slobodna vožnja";
            hint.text = "Vozi desnom trakom do kraja treninga.";
            Destroy(box, 4f);
            return;
        }
        title.text = $"{index + 1}/{steps.Length}   {steps[index].text}";
        hint.text = steps[index].keys;
    }

    void BuildUi()
    {
        var canvasGo = new GameObject("TrainingCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        box = new GameObject("Zadatak");
        box.transform.SetParent(canvasGo.transform, false);
        var bg = box.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.06f, 0.08f, 0.72f);
        bg.raycastTarget = false;
        var rt = bg.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -30f);
        rt.sizeDelta = new Vector2(1100f, 130f);

        title = Text(box.transform, new Vector2(0f, 22f), 42f, FontStyles.Bold);
        hint = Text(box.transform, new Vector2(0f, -32f), 30f, FontStyles.Normal);
        hint.color = new Color(1f, 0.78f, 0.4f, 1f);
        box.SetActive(false);
    }

    static TextMeshProUGUI Text(Transform parent, Vector2 pos, float size, FontStyles style)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.fontSize = size;
        t.fontStyle = style;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        t.richText = true;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = new Vector2(1080f, 56f);
        return t;
    }
}
