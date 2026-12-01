using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Jednak izgled svih gumba izbornika (glavni izbornik, pauza, postavke, rezultati):
// tamna poluprozirna podloga, bijeli tekst u jednom retku, narančasta kad je gumb
// odabran (mišem ili kontrolerom), svjetlija kad je miš iznad njega.
public static class MenuStyle
{
    public static readonly Color Normal = new Color(0.07f, 0.08f, 0.10f, 0.80f);
    public static readonly Color Hover = new Color(0.20f, 0.22f, 0.27f, 0.92f);
    public static readonly Color Accent = new Color(0.96f, 0.55f, 0.12f, 1f);
    public static readonly Color Pressed = new Color(0.78f, 0.40f, 0.05f, 1f);
    public static readonly Color Disabled = new Color(0.07f, 0.08f, 0.10f, 0.35f);

    public static readonly Vector2 DefaultSize = new Vector2(440f, 72f);

    public static void Apply(Button b) => Apply(b, DefaultSize);

    public static void Apply(Button b, Vector2 size)
    {
        if (b == null) return;

        var img = b.targetGraphic as Image;
        if (img == null) img = b.GetComponent<Image>();
        if (img != null)
        {
            img.sprite = null;          // ravni pravokutnik umjesto zadanog bijelog Unity gumba
            img.type = Image.Type.Simple;
            img.color = Color.white;    // boju daje ColorTint ispod
            b.targetGraphic = img;
        }

        b.transition = Selectable.Transition.ColorTint;
        var c = b.colors;
        c.normalColor = Normal;
        c.highlightedColor = Hover;
        c.selectedColor = Accent;
        c.pressedColor = Pressed;
        c.disabledColor = Disabled;
        c.colorMultiplier = 1f;
        c.fadeDuration = 0.08f;
        b.colors = c;

        ((RectTransform)b.transform).sizeDelta = size;

        foreach (var t in b.GetComponentsInChildren<TMP_Text>(true))
        {
            t.color = Color.white;
            t.enableAutoSizing = false;
            t.fontSize = 32f;
            t.fontStyle = FontStyles.Bold;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.alignment = TextAlignmentOptions.Center;
            t.outlineWidth = 0f;
            var rt = t.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
        SetDimmed(b, !b.interactable);
    }

    // Tekst gumba koji trenutno ne radi je blijed.
    public static void SetDimmed(Button b, bool dim)
    {
        foreach (var t in b.GetComponentsInChildren<TMP_Text>(true))
            t.alpha = dim ? 0.35f : 1f;
    }
}
