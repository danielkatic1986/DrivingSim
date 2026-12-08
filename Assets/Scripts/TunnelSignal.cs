using TMPro;
using UnityEngine;

// Semafor i zaustavna crta na ulazu u tunel (kao na hrvatskim autocestama): normalno
// zeleno. Kritični događaj "tunel zatvoren" (CriticalEventManager) preko Close / SetState
// prebaci semafor na određenoj zaustavnoj crti na žuto pa crveno, a promjenjiva ploča
// iznad semafora javi nesreću. Semafori se grade s chunkovima ceste (HighwayGenerator) i
// nestaju s njima - stanje je zato statično (po udaljenosti crte na ruti).
public class TunnelSignal : MonoBehaviour
{
    // Zatvorena crta (m po ruti) i njeno stanje. -1 = svi tuneli otvoreni.
    public static float ClosedLine = -1f;
    public static TrafficLightState ClosedState = TrafficLightState.Green;
    public static string Message = "";

    public static void Close(float line, TrafficLightState state, string message)
    {
        ClosedLine = line;
        ClosedState = state;
        Message = message;
    }

    public static void OpenAll()
    {
        ClosedLine = -1f;
        ClosedState = TrafficLightState.Green;
        Message = "";
    }

    float lineDistance;
    Renderer[] redR, yellowR, greenR;
    TextMeshPro vms;
    TrafficLightState shown = (TrafficLightState)(-1);
    string shownMsg;
    TimeOfDay tod;
    float shownGlow = -1f;

    static Material housingMat, poleMat, lineMat, offMat, vmsMat;
    static Material redOn, yellowOn, greenOn;

    public static TunnelSignal Create(Transform chunk, Vector3 pathPos, Quaternion rot, Vector3 right,
                                      float sideOffset, float medianHalf, float medianTop, float roadEdge,
                                      float roadHeight, float lineDistance)
    {
        EnsureMaterials();
        var root = new GameObject("TunnelSignal");
        root.transform.SetParent(chunk, false);
        root.transform.localPosition = pathPos;
        root.transform.localRotation = rot;
        var s = root.AddComponent<TunnelSignal>();
        s.lineDistance = lineDistance;

        // Zaustavna crta preko obje trake u smjeru vožnje.
        float laneStart = medianHalf, laneEnd = roadEdge;
        var line = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(line.GetComponent<Collider>());
        line.name = "StopLine";
        line.transform.SetParent(root.transform, false);
        line.transform.localPosition = new Vector3((laneStart + laneEnd) * 0.5f, roadHeight + 0.012f, 0f);
        line.transform.localScale = new Vector3(laneEnd - laneStart, 0.01f, 0.5f);
        line.GetComponent<Renderer>().sharedMaterial = lineMat;

        // Semafor desno i lijevo (na srednjem zidu), da se vidi iz obje trake.
        var lists = new System.Collections.Generic.List<Renderer>[3];
        for (int k = 0; k < 3; k++) lists[k] = new System.Collections.Generic.List<Renderer>();
        TextMeshPro vmsText = null;
        vmsText = s.Head(root.transform, new Vector3(sideOffset, 0f, 0f), lists, true);
        s.Head(root.transform, new Vector3(0f, medianTop, 0f), lists, false);
        s.redR = lists[0].ToArray();
        s.yellowR = lists[1].ToArray();
        s.greenR = lists[2].ToArray();
        s.vms = vmsText;
        s.Apply(true);
        return s;
    }

    // Stup, kućište s tri svjetla (lice prema vozaču = -Z) i, na desnom, promjenjiva ploča.
    TextMeshPro Head(Transform root, Vector3 basePos, System.Collections.Generic.List<Renderer>[] lists, bool withVms)
    {
        const float h = 3.2f;   // visina središta kućišta
        var pole = Prim(root, PrimitiveType.Cylinder, "Pole", poleMat, basePos + new Vector3(0f, h * 0.5f, 0.1f),
                        Quaternion.identity, new Vector3(0.12f, h * 0.5f, 0.12f));
        var housing = Prim(root, PrimitiveType.Cube, "Housing", housingMat, basePos + new Vector3(0f, h, 0f),
                           Quaternion.identity, new Vector3(0.42f, 1.15f, 0.25f));
        for (int k = 0; k < 3; k++)
        {
            float y = h + 0.34f - k * 0.34f;   // crveno gore, žuto, zeleno dolje
            var lamp = Prim(root, PrimitiveType.Cylinder, "Lamp" + k, offMat, basePos + new Vector3(0f, y, -0.13f),
                            Quaternion.Euler(90f, 0f, 0f), new Vector3(0.26f, 0.012f, 0.26f));
            lists[k].Add(lamp.GetComponent<Renderer>());
        }
        if (!withVms) return null;

        // Promjenjiva ploča (VMS) iznad semafora - prazna dok je tunel otvoren.
        Prim(root, PrimitiveType.Cube, "VmsBoard", vmsMat, basePos + new Vector3(-0.6f, h + 1.25f, 0f),
             Quaternion.identity, new Vector3(2.2f, 0.9f, 0.15f));
        var go = new GameObject("VmsText");
        go.transform.SetParent(root, false);
        go.transform.localPosition = basePos + new Vector3(-0.6f, h + 1.25f, -0.09f);
        var t = go.AddComponent<TextMeshPro>();
        if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
        t.color = new Color(1f, 0.72f, 0.15f);
        t.fontStyle = FontStyles.Bold;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true;
        t.fontSizeMax = 3f;
        t.fontSizeMin = 1f;
        t.rectTransform.sizeDelta = new Vector2(2f, 0.75f);
        t.text = "";
        return t;
    }

    static GameObject Prim(Transform parent, PrimitiveType type, string name, Material mat, Vector3 pos, Quaternion rot, Vector3 scale)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    void Update() => Apply(false);

    void Apply(bool force)
    {
        var state = Mathf.Abs(lineDistance - ClosedLine) < 1f ? ClosedState : TrafficLightState.Green;
        string msg = state == TrafficLightState.Green ? "" : Message;
        if (force || state != shown)
        {
            shown = state;
            SetLamps(redR, state == TrafficLightState.Red ? redOn : offMat);
            SetLamps(yellowR, state == TrafficLightState.Yellow ? yellowOn : offMat);
            SetLamps(greenR, state == TrafficLightState.Green ? greenOn : offMat);
        }
        if (vms != null && (force || msg != shownMsg)) { shownMsg = msg; vms.text = msg; }

        // Noću TimeOfDay zatamni sliku (postExposure) - svjetla to nadoknade (dijeljeni materijali).
        if (tod == null) tod = FindAnyObjectByType<TimeOfDay>();
        float glow = tod != null && tod.PostExposure < 0f ? Mathf.Pow(2f, -tod.PostExposure) : 1f;
        if (Mathf.Abs(glow - shownGlow) > 0.01f)
        {
            shownGlow = glow;
            redOn.SetColor("_EmissionColor", new Color(1f, 0.05f, 0.03f) * 4f * glow);
            yellowOn.SetColor("_EmissionColor", new Color(1f, 0.65f, 0.05f) * 4f * glow);
            greenOn.SetColor("_EmissionColor", new Color(0.1f, 1f, 0.35f) * 3f * glow);
        }
    }

    static void SetLamps(Renderer[] rs, Material m)
    {
        if (rs == null) return;
        foreach (var r in rs) if (r != null) r.sharedMaterial = m;
    }

    static void EnsureMaterials()
    {
        if (housingMat != null) return;
        housingMat = Lit(new Color(0.06f, 0.06f, 0.07f));
        poleMat = Lit(new Color(0.55f, 0.56f, 0.58f));
        lineMat = Lit(new Color(0.92f, 0.92f, 0.9f));
        offMat = Lit(new Color(0.08f, 0.08f, 0.09f));
        vmsMat = Lit(new Color(0.02f, 0.02f, 0.025f));
        redOn = Lit(new Color(0.9f, 0.05f, 0.03f), new Color(1f, 0.05f, 0.03f) * 4f);
        yellowOn = Lit(new Color(0.95f, 0.6f, 0.05f), new Color(1f, 0.65f, 0.05f) * 4f);
        greenOn = Lit(new Color(0.1f, 0.85f, 0.3f), new Color(0.1f, 1f, 0.35f) * 3f);
    }

    static Material Lit(Color c, Color? emission = null)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var m = new Material(shader) { color = c };
        if (emission.HasValue)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission.Value);
        }
        return m;
    }
}
