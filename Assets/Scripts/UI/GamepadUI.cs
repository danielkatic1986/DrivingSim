using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Izbornici s gamepadom: Unity UI se gamepadom kreće samo ako je neki gumb odabran.
// SelectFirst odabere najgornji (pa najljeviji) aktivni gumb; KeepSelection ga vrati
// kad se gamepad pomakne, a odabir je izgubljen (npr. klik mišem u prazno), i malo
// poveća odabrani gumb da se jasno vidi gdje je fokus (zadana boja odabira je preblijeda).
public static class GamepadUI
{
    const float SelectedScale = 1.04f;   // uz narančastu boju odabira (MenuStyle)

    static GameObject scaled;
    static Vector3 scaledOriginal;

    public static void SelectFirst(Transform root = null)
    {
        var es = EventSystem.current;
        if (es == null) return;

        Button best = null;
        Vector3 bestPos = Vector3.zero;
        var buttons = root != null
            ? root.GetComponentsInChildren<Button>(false)
            : Object.FindObjectsByType<Button>(FindObjectsSortMode.None);
        foreach (var b in buttons)
        {
            if (!b.isActiveAndEnabled || !b.interactable) continue;
            Vector3 p = b.transform.position;
            if (best == null || p.y > bestPos.y + 1f || (Mathf.Abs(p.y - bestPos.y) <= 1f && p.x < bestPos.x))
            {
                best = b;
                bestPos = p;
            }
        }
        if (best != null) es.SetSelectedGameObject(best.gameObject);
        UpdateHighlight();
    }

    // Pozivati svaki frame dok je izbornik otvoren.
    public static void KeepSelection(Transform root = null)
    {
        var es = EventSystem.current;
        if (es == null) return;

        var pad = Gamepad.current;
        var sel = es.currentSelectedGameObject;
        bool lost = sel == null || !sel.activeInHierarchy;

        // Kontroler koji Unity ne vidi kao Gamepad (podešen u ControllerSetup) -
        // Unity UI ga ne zna koristiti, pa kretanje i potvrdu radimo ovdje.
        bool manual = DriverInput.ManualMenu;
        Vector2 nav = manual ? DriverInput.MenuNav : Vector2.zero;
        bool submit = manual && DriverInput.MenuSubmit;

        if (lost)
        {
            bool padUsed = pad != null &&
                (pad.dpad.ReadValue().sqrMagnitude > 0.25f || pad.leftStick.ReadValue().sqrMagnitude > 0.25f ||
                 pad.buttonSouth.wasPressedThisFrame);
            if (padUsed || nav != Vector2.zero || submit) SelectFirst(root);
        }
        else if (manual)
        {
            if (nav != Vector2.zero)
            {
                var s = sel.GetComponent<Selectable>();
                Selectable next = null;
                if (s != null)
                    next = nav.y > 0f ? s.FindSelectableOnUp() : nav.y < 0f ? s.FindSelectableOnDown()
                         : nav.x > 0f ? s.FindSelectableOnRight() : s.FindSelectableOnLeft();
                if (next != null) es.SetSelectedGameObject(next.gameObject);
            }
            else if (submit)
            {
                ExecuteEvents.Execute(sel, new BaseEventData(es), ExecuteEvents.submitHandler);
            }
        }
        UpdateHighlight();
    }

    // Makni odabir (npr. kad se izbornik zatvori) da A/Enter ne aktivira skriveni gumb.
    public static void ClearSelection()
    {
        var es = EventSystem.current;
        if (es != null) es.SetSelectedGameObject(null);
        UpdateHighlight();
    }

    static void UpdateHighlight()
    {
        var es = EventSystem.current;
        GameObject sel = es != null ? es.currentSelectedGameObject : null;
        if (sel != null && !sel.activeInHierarchy) sel = null;
        if (sel == scaled) return;

        if (scaled != null) scaled.transform.localScale = scaledOriginal;
        scaled = sel;
        if (scaled != null)
        {
            scaledOriginal = scaled.transform.localScale;
            scaled.transform.localScale = scaledOriginal * SelectedScale;
        }
    }
}
