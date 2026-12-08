using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

// Panel "Postavke" za glavni izbornik i pauzu. Gradi se u kodu od postojećeg gumba
// izbornika (template), pa ne treba ništa slagati u sceni.
// Sadrži: stanje kontrolera, tester (što Unity vidi kad pritisneš tipku i na koju je
// radnju vezana), podešavanje kontrolera (ControllerSetup) i brisanje podešavanja.
public class SettingsPanel : MonoBehaviour
{
    public const float ButtonSpacing = 92f;

    Action onClose;
    Button setupButton, singleButton, clearButton;
    TextMeshProUGUI status, tester;
    string message;
    float messageUntil;

    // Tester: vrijednost svake kontrole u mirovanju, za aktivni kontroler.
    InputDevice testDevice;
    readonly List<AxisControl> testControls = new List<AxisControl>();
    readonly Dictionary<AxisControl, float> testRest = new Dictionary<AxisControl, float>();
    string lastPressed;

    public bool IsOpen => gameObject.activeSelf;

    public static SettingsPanel Create(Transform parent, Button template, Action onClose)
    {
        var go = new GameObject("SettingsPanel", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var p = go.AddComponent<SettingsPanel>();
        p.onClose = onClose;
        p.Build(template);
        go.SetActive(false);
        return p;
    }

    void Build(Button template)
    {
        var templateText = template.GetComponentInChildren<TMP_Text>(true);
        TMP_FontAsset font = templateText != null ? templateText.font : null;

        var heading = MakeText("Heading", new Vector2(0f, 200f), new Vector2(900f, 90f), 60f, font);
        heading.text = "POSTAVKE";

        status = MakeText("Status", new Vector2(0f, 118f), new Vector2(1300f, 80f), 30f, font);
        status.fontStyle = FontStyles.Normal;

        tester = MakeText("Tester", new Vector2(0f, 52f), new Vector2(1300f, 50f), 26f, font);
        tester.fontStyle = FontStyles.Normal;
        tester.color = new Color(0.8f, 0.8f, 0.8f, 1f);

        setupButton = MakeButton(template, "Podesi kontroler", new Vector2(0f, -40f), OnSetup);
        singleButton = MakeButton(template, "Promijeni jednu tipku", new Vector2(0f, -40f - ButtonSpacing), OnSingle);
        clearButton = MakeButton(template, "Obriši podešavanje", new Vector2(0f, -40f - 2f * ButtonSpacing), OnClear);
        // Doba dana i vrijeme se biraju uz scenarij (Vozi > Uvjeti vožnje).
        MakeButton(template, "Natrag", new Vector2(0f, -40f - 3f * ButtonSpacing - 24f), Close);

        var hint = MakeText("Hint", new Vector2(0f, -505f), new Vector2(1300f, 40f), 24f, font);
        hint.fontStyle = FontStyles.Normal;
        hint.color = new Color(0.75f, 0.75f, 0.75f, 1f);
        hint.text = "A / Enter = odaberi      B / Esc = natrag";
    }

    public void Open()
    {
        gameObject.SetActive(true);
        lastPressed = null;
        testDevice = null;
        Refresh();
        GamepadUI.SelectFirst(transform);
    }

    public void Close()
    {
        if (!IsOpen) return;
        gameObject.SetActive(false);
        onClose?.Invoke();
    }

    void Update()
    {
        if (ControllerSetup.IsRunning)
        {
            testDevice = null;   // nakon podešavanja ponovno izmjeri mirovanje
            return;
        }
        Refresh();
        GamepadUI.KeepSelection(transform);
    }

    void Refresh()
    {
        var d = DriverInput.ActiveDevice;
        string s;
        if (d == null) s = "Kontroler: <color=#FF8080>nije spojen</color>";
        else if (DriverInput.HasMapping(d)) s = $"Kontroler: {d.displayName}  <color=#7CFC7C>(podešen)</color>";
        else if (d is Gamepad) s = $"Kontroler: {d.displayName}  (standardni raspored)";
        else s = $"Kontroler: {d.displayName}  <color=#FFD060>(nije podešen)</color>";
        if (Time.unscaledTime < messageUntil) s += "\n<size=85%>" + message + "</size>";
        status.text = s;

        UpdateTester(d);

        bool canClear = d != null && DriverInput.HasMapping(d);
        if (clearButton.interactable != canClear)
        {
            clearButton.interactable = canClear;
            MenuStyle.SetDimmed(clearButton, !canClear);
            // Ne ostavljaj odabir na gumbu koji više ne radi.
            var es = EventSystem.current;
            if (!canClear && es != null && es.currentSelectedGameObject == clearButton.gameObject)
                es.SetSelectedGameObject(setupButton.gameObject);
        }
    }

    // Pokaže zadnju kontrolu koju je igrač pomaknuo/pritisnuo i na koje je radnje vezana.
    void UpdateTester(InputDevice d)
    {
        if (d != testDevice)
        {
            testDevice = d;
            testControls.Clear();
            testRest.Clear();
            lastPressed = null;
            if (d != null)
            {
                foreach (var c in d.allControls)
                {
                    if (c is AxisControl a && c.children.Count == 0 && !c.noisy)
                    {
                        testControls.Add(a);
                        // Tipke miruju na 0 (i ako je neka baš sad pritisnuta, npr. A kojim je panel otvoren).
                        testRest[a] = a is ButtonControl ? 0f : a.ReadValue();
                    }
                }
            }
        }

        if (d == null)
        {
            tester.text = "";
            return;
        }

        AxisControl best = null;
        float bestDelta = 0.6f;
        foreach (var c in testControls)
        {
            float delta = Mathf.Abs(c.ReadValue() - testRest[c]);
            if (delta > bestDelta && (best == null || !c.synthetic || best.synthetic))
            {
                best = c;
                bestDelta = delta;
            }
        }
        if (best != null)
        {
            string path = best.path.Substring(d.path.Length + 1);
            string acts = DriverInput.ActsUsing(d, best);
            lastPressed = $"{path}  =  {(string.IsNullOrEmpty(acts) ? "<color=#FFD060>nije vezano ni na što</color>" : acts)}";
        }

        tester.text = lastPressed != null
            ? "Zadnje pritisnuto: " + lastPressed
            : "Pritisni bilo koju tipku na kontroleru za provjeru.";
    }

    void OnSetup()
    {
        var d = DriverInput.ActiveDevice;
        if (d == null)
        {
            Flash("Spoji kontroler i pokušaj ponovno.");
            return;
        }
        ControllerSetup.Open(d, () =>
        {
            if (this != null && IsOpen) GamepadUI.SelectFirst(transform);
        });
    }

    // Samo jedna radnja (npr. gas) - ostale veze ostaju.
    void OnSingle()
    {
        var d = DriverInput.ActiveDevice;
        if (d == null)
        {
            Flash("Spoji kontroler i pokušaj ponovno.");
            return;
        }
        ControllerSetup.OpenPicker(d, () =>
        {
            if (this != null && IsOpen) GamepadUI.SelectFirst(transform);
        });
    }

    void OnClear()
    {
        var d = DriverInput.ActiveDevice;
        if (d == null) return;
        DriverInput.ClearMapping(d);
        Flash(d is Gamepad ? "Podešavanje obrisano - vrijedi standardni raspored."
                           : "Podešavanje obrisano - kontroler treba ponovno podesiti.");
    }

    void Flash(string text)
    {
        message = text;
        messageUntil = Time.unscaledTime + 4f;
    }

    // ------------------------------------------------------------------
    // Pomoćne funkcije (koriste ih i MainMenu i PauseMenu)
    // ------------------------------------------------------------------

    // Gumb čiji je onClick u sceni povezan na zadanu metodu (npr. "QuitGame").
    public static Button FindByMethod(Button[] buttons, string method)
    {
        foreach (var b in buttons)
        {
            if (b == null) continue;
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                if (b.onClick.GetPersistentMethodName(i) == method) return b;
        }
        return null;
    }

    // Umetne novi gumb iznad gumba "before", posloži sve gumbe tog izbornika u stupac
    // s jednakim razmakom i svima da isti izgled (MenuStyle).
    public static Button InsertMenuButton(Button before, string label, UnityAction click)
    {
        var parent = before.transform.parent;
        var beforeRt = (RectTransform)before.transform;
        var nb = MakeButton(before, label, beforeRt.anchoredPosition + new Vector2(0f, 1f), click, parent);
        nb.transform.SetSiblingIndex(before.transform.GetSiblingIndex());
        Restack(parent);
        return nb;
    }

    // Izravni gumbi ispod root: od najgornjeg prema dolje, s razmakom ButtonSpacing.
    public static void Restack(Transform root)
    {
        var list = new List<RectTransform>();
        foreach (Transform c in root)
        {
            var b = c.GetComponent<Button>();
            if (b == null) continue;
            MenuStyle.Apply(b);
            list.Add((RectTransform)c);
        }
        if (list.Count == 0) return;
        list.Sort((a, b) => b.anchoredPosition.y.CompareTo(a.anchoredPosition.y));
        float top = list[0].anchoredPosition.y;
        for (int i = 0; i < list.Count; i++)
            list[i].anchoredPosition = new Vector2(list[i].anchoredPosition.x, top - i * ButtonSpacing);
    }

    Button MakeButton(Button template, string label, Vector2 pos, UnityAction click) =>
        MakeButton(template, label, pos, click, transform);

    static Button MakeButton(Button template, string label, Vector2 pos, UnityAction click, Transform parent)
    {
        var b = Instantiate(template, parent);
        b.name = label + "Button";
        b.gameObject.SetActive(true);
        b.interactable = true;
        b.onClick = new Button.ButtonClickedEvent();   // makni veze kopirane s templatea
        b.onClick.AddListener(click);

        var rt = (RectTransform)b.transform;
        rt.anchoredPosition = pos;

        var tmp = b.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = label;
        else
        {
            var legacy = b.GetComponentInChildren<Text>(true);
            if (legacy != null) legacy.text = label;
        }
        MenuStyle.Apply(b);
        return b;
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
