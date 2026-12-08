using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Panel "Statistika" u pauzi: ista statistika kao na kraju vožnje (ScenarioManager.GetStats),
// ali za vožnju do sada. Gradi se u kodu od gumba izbornika pauze, kao SettingsPanel.
public class StatsPanel : MonoBehaviour
{
    Action onClose;
    TextMeshProUGUI title, names, values;

    public bool IsOpen => gameObject.activeSelf;

    public static StatsPanel Create(Transform parent, Button template, Action onClose)
    {
        var go = new GameObject("StatsPanel", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var p = go.AddComponent<StatsPanel>();
        p.onClose = onClose;
        p.Build(template);
        go.SetActive(false);
        return p;
    }

    void Build(Button template)
    {
        var templateText = template.GetComponentInChildren<TMP_Text>(true);
        TMP_FontAsset font = templateText != null ? templateText.font : null;

        MakeText("Heading", new Vector2(0f, 300f), new Vector2(900f, 90f), 60f, font).text = "STATISTIKA";
        title = MakeText("Scenario", new Vector2(0f, 235f), new Vector2(1300f, 50f), 30f, font);
        title.fontStyle = FontStyles.Normal;

        names = MakeText("StatNames", new Vector2(-140f, 0f), new Vector2(440f, 420f), 30f, font);
        names.fontStyle = FontStyles.Normal;
        names.alignment = TextAlignmentOptions.Left;
        values = MakeText("StatValues", new Vector2(200f, 0f), new Vector2(240f, 420f), 30f, font);
        values.alignment = TextAlignmentOptions.Right;

        var b = Instantiate(template, transform);
        b.name = "NatragButton";
        b.gameObject.SetActive(true);
        b.interactable = true;
        b.onClick = new Button.ButtonClickedEvent();
        b.onClick.AddListener(Close);
        ((RectTransform)b.transform).anchoredPosition = new Vector2(0f, -280f);
        var tmp = b.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = "Natrag";
        MenuStyle.Apply(b);
    }

    public void Open()
    {
        gameObject.SetActive(true);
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
        Refresh();
        GamepadUI.KeepSelection(transform);
    }

    void Refresh()
    {
        var sm = ScenarioManager.Active;
        if (sm == null)
        {
            title.text = "Nema aktivnog scenarija.";
            names.text = values.text = "";
            return;
        }
        title.text = sm.StatsTitle;
        sm.GetStats(out string n, out string v);
        names.text = n;
        values.text = v;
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
