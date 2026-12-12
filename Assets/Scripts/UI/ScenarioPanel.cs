using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Panel "Odabir scenarija" u glavnom izborniku (gumb Vozi), u dva koraka:
//   1) scenarij (trening / zahtjevni / monotoni)
//   2) uvjeti vožnje: oznaka ispitanika, doba dana (dan / noć / izmjena) i vrijeme (vedro / magla), pa Kreni.
// Gradi se u kodu od postojećeg gumba izbornika, kao SettingsPanel. Sve se pamti
// (ScenarioCatalog.SelectedIndex, GameSettings) i vrijedi i za "Ponovi" na kraju vožnje.
public class ScenarioPanel : MonoBehaviour
{
    Action onClose;
    Action onStart;
    Button[] scenarioButtons;
    Button backButton, dayButton, weatherButton, startButton, conditionsBack;
    TextMeshProUGUI info, heading;
    TMP_InputField participant;
    float infoY;

    // Upisuje li se oznaka ispitanika (tada Backspace briše slovo, a ne vraća natrag).
    public bool IsTyping => participant != null && participant.isFocused;
    bool conditionsStep;
    int shownIndex = -1;

    public bool IsOpen => gameObject.activeSelf;

    public static ScenarioPanel Create(Transform parent, Button template, Action onStart, Action onClose)
    {
        var go = new GameObject("ScenarioPanel", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var p = go.AddComponent<ScenarioPanel>();
        p.onStart = onStart;
        p.onClose = onClose;
        p.Build(template);
        go.SetActive(false);
        return p;
    }

    void Build(Button template)
    {
        var templateText = template.GetComponentInChildren<TMP_Text>(true);
        TMP_FontAsset font = templateText != null ? templateText.font : null;

        heading = MakeText("Heading", new Vector2(0f, 250f), new Vector2(1200f, 90f), 60f, font);
        heading.text = "ODABIR SCENARIJA";

        var all = ScenarioCatalog.All;
        scenarioButtons = new Button[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            int index = i;
            var def = all[i];
            scenarioButtons[i] = MakeButton(template, $"{def.name}  ·  {def.durationMinutes:0} min",
                new Vector2(0f, 150f - i * SettingsPanel.ButtonSpacing), () => Pick(index));
        }
        float y = 150f - all.Length * SettingsPanel.ButtonSpacing - 24f;
        backButton = MakeButton(template, "Natrag", new Vector2(0f, y), Close);

        // Korak 2: uvjeti vožnje (prvi red: oznaka ispitanika).
        float sp = SettingsPanel.ButtonSpacing;
        participant = MakeInput(new Vector2(0f, 150f), font);
        dayButton = MakeButton(template, DayText(), new Vector2(0f, 150f - sp), OnDay);
        weatherButton = MakeButton(template, WeatherText(), new Vector2(0f, 150f - 2f * sp), OnWeather);
        startButton = MakeButton(template, "Kreni", new Vector2(0f, 150f - 3f * sp - 24f), () => onStart?.Invoke());
        conditionsBack = MakeButton(template, "Natrag", new Vector2(0f, 150f - 4f * sp - 24f), ShowScenarios);

        info = MakeText("Info", new Vector2(0f, y - 150f), new Vector2(1300f, 170f), 28f, font);
        infoY = y - 150f;
        info.fontStyle = FontStyles.Normal;
        info.color = new Color(0.85f, 0.85f, 0.85f, 1f);

        var hint = MakeText("Hint", new Vector2(0f, -440f), new Vector2(1300f, 40f), 24f, font);
        hint.fontStyle = FontStyles.Normal;
        hint.color = new Color(0.75f, 0.75f, 0.75f, 1f);
        hint.text = "A / Enter = vozi      B / Esc = natrag";
    }

    public void Open()
    {
        gameObject.SetActive(true);
        ShowScenarios();
    }

    void SetStep(bool conditions)
    {
        conditionsStep = conditions;
        foreach (var b in scenarioButtons) b.gameObject.SetActive(!conditions);
        backButton.gameObject.SetActive(!conditions);
        dayButton.gameObject.SetActive(conditions);
        weatherButton.gameObject.SetActive(conditions);
        startButton.gameObject.SetActive(conditions);
        conditionsBack.gameObject.SetActive(conditions);
        participant.gameObject.SetActive(conditions);
        // U uvjetima ima jedan red više, pa opis ide niže (ispod gumba Natrag).
        info.rectTransform.anchoredPosition = new Vector2(0f, conditions ? infoY - 60f : infoY);
        shownIndex = -1;
    }

    void ShowConditions()
    {
        SetStep(true);
        heading.text = "UVJETI VOŽNJE";
        SetLabel(dayButton, DayText());
        SetLabel(weatherButton, WeatherText());
        participant.SetTextWithoutNotify(GameSettings.ParticipantId);
        var es = EventSystem.current;
        if (es != null) es.SetSelectedGameObject(startButton.gameObject);
        UpdateInfo();
    }

    // Natrag iz uvjeta (B / Esc) - vraća na odabir scenarija; iz scenarija zatvara panel.
    public void Back()
    {
        if (conditionsStep) ShowScenarios();
        else Close();
    }

    void ShowScenarios()
    {
        SetStep(false);
        heading.text = "ODABIR SCENARIJA";
        // Odabran je zadnji vožen scenarij.
        var es = EventSystem.current;
        if (es != null) es.SetSelectedGameObject(scenarioButtons[ScenarioCatalog.SelectedIndex].gameObject);
        else GamepadUI.SelectFirst(transform);
        UpdateInfo();
    }

    public void Close()
    {
        if (!IsOpen) return;
        gameObject.SetActive(false);
        onClose?.Invoke();
    }

    void Update()
    {
        GamepadUI.KeepSelection(transform);
        UpdateInfo();
    }

    // Opis scenarija na kojem je odabir (miš / d-pad).
    void UpdateInfo()
    {
        int idx = -1;
        var es = EventSystem.current;
        var sel = es != null ? es.currentSelectedGameObject : null;
        for (int i = 0; i < scenarioButtons.Length; i++)
            if (sel == scenarioButtons[i].gameObject) idx = i;
        if (conditionsStep)
        {
            var c = ScenarioCatalog.Current;
            info.text = $"{c.name}  ·  {c.durationMinutes:0} min  ·  {ScenarioCatalog.TrafficLabel(c.traffic)}\n" +
                        "<size=85%><color=#B0B0B0>Magla smanjuje vidljivost na oko 150 m.</color></size>";
            return;
        }
        if (idx == shownIndex) return;
        shownIndex = idx;
        if (idx < 0) { info.text = ""; return; }

        var d = ScenarioCatalog.All[idx];
        string events = d.maxEvents > 0 ? "s kritičnim situacijama" : "bez kritičnih situacija";
        info.text = d.description.Replace("\n", " ") +
                    $"\n<size=85%><color=#B0B0B0>{d.durationMinutes:0} min · {ScenarioCatalog.TrafficLabel(d.traffic)} · " +
                    $"{events}</color></size>";
    }

    void Pick(int index)
    {
        ScenarioCatalog.SelectedIndex = index;
        ShowConditions();
    }

    static string DayText() => "Doba dana: " + GameSettings.DayLabel(GameSettings.Day);
    static string WeatherText() => "Vrijeme: " + GameSettings.WeatherLabel(GameSettings.Weather);

    void OnDay()
    {
        GameSettings.Day = (DayMode)(((int)GameSettings.Day + 1) % 3);
        SetLabel(dayButton, DayText());
    }

    void OnWeather()
    {
        GameSettings.Weather = GameSettings.Weather == WeatherMode.Clear ? WeatherMode.Fog : WeatherMode.Clear;
        SetLabel(weatherButton, WeatherText());
    }

    static void SetLabel(Button b, string text)
    {
        var t = b.GetComponentInChildren<TMP_Text>(true);
        if (t != null) t.text = text;
    }

    Button MakeButton(Button template, string label, Vector2 pos, UnityEngine.Events.UnityAction click)
    {
        var b = Instantiate(template, transform);
        b.name = label + "Button";
        b.gameObject.SetActive(true);
        b.interactable = true;
        b.onClick = new Button.ButtonClickedEvent();   // makni veze kopirane s templatea
        b.onClick.AddListener(click);
        ((RectTransform)b.transform).anchoredPosition = pos;

        var tmp = b.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = label;
        else
        {
            var legacy = b.GetComponentInChildren<Text>(true);
            if (legacy != null) legacy.text = label;
        }
        MenuStyle.Apply(b, new Vector2(560f, 72f));
        return b;
    }

    // Polje za oznaku ispitanika (slova, brojke, - i _; najviše 20 znakova). Prazno = bez oznake.
    TMP_InputField MakeInput(Vector2 pos, TMP_FontAsset font)
    {
        var go = new GameObject("ParticipantInput", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(560f, 72f);
        var bg = go.AddComponent<Image>();
        bg.color = new Color(0.1f, 0.11f, 0.13f, 0.95f);

        var area = new GameObject("TextArea", typeof(RectTransform));
        area.transform.SetParent(go.transform, false);
        var art = (RectTransform)area.transform;
        art.anchorMin = Vector2.zero;
        art.anchorMax = Vector2.one;
        art.offsetMin = new Vector2(20f, 6f);
        art.offsetMax = new Vector2(-20f, -6f);
        area.AddComponent<RectMask2D>();

        TextMeshProUGUI Child(string n, string text, Color c)
        {
            var t = new GameObject(n, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            t.transform.SetParent(area.transform, false);
            var r = t.rectTransform;
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;
            if (font != null) t.font = font;
            t.fontSize = 30f;
            t.color = c;
            t.alignment = TextAlignmentOptions.Center;
            t.text = text;
            return t;
        }

        var placeholder = Child("Placeholder", "Oznaka ispitanika (npr. P07)", new Color(0.6f, 0.6f, 0.6f, 1f));
        placeholder.fontStyle = FontStyles.Italic;
        var text = Child("Text", "", Color.white);

        var input = go.AddComponent<TMP_InputField>();
        input.targetGraphic = bg;
        input.textViewport = art;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.characterLimit = 20;
        input.onValidateInput = (s, i, c) => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '\0';
        input.onValueChanged.AddListener(v => GameSettings.ParticipantId = v);
        return input;
    }

    TextMeshProUGUI MakeText(string objName, Vector2 pos, Vector2 size, float fontSize, TMP_FontAsset font)
    {
        var go = new GameObject(objName, typeof(RectTransform));
        go.transform.SetParent(transform, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = fontSize;
        t.fontStyle = FontStyles.Bold;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        t.richText = true;
        t.raycastTarget = false;
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = size;
        return t;
    }
}
