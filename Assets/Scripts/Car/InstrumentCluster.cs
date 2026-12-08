using System.Collections.Generic;
using UnityEngine;
using TMPro;

// Instrumenti na ploči: brzinomjer i okretomjer s kazaljkama, digitalna brzina
// i stupanj prijenosa. Gradi ih Cockpit na mjestu brojčanika iz modela
// (SpeedGauge / TachGauge) - skale se crtaju u teksturu pri pokretanju.
//
// Okretaji motora su SIMULIRANI samo za prikaz: fizika auta nema mjenjač, pa se
// okretaji računaju iz brzine kotača i automatskog mjenjača sa 6 stupnjeva.
public class InstrumentCluster : MonoBehaviour
{
    [Header("Skale")]
    public float speedMax = 240f;
    public float rpmMax = 8000f;
    public float redline = 6500f;

    [Header("Simulirani motor i mjenjač (samo prikaz)")]
    public float idleRpm = 850f;
    public float[] gearRatios = { 3.60f, 2.19f, 1.41f, 1.12f, 0.92f, 0.78f };
    public float reverseRatio = 3.30f;
    public float finalDrive = 3.70f;
    [Tooltip("Promjena u viši stupanj pri punom gasu (o/min).")]
    public float upshiftRpm = 5000f;
    [Tooltip("Promjena u viši stupanj pri laganom gasu / krstarenju (o/min).")]
    public float upshiftLightRpm = 2300f;
    [Tooltip("Promjena u niži stupanj pri punom gasu (kickdown, o/min).")]
    public float downshiftRpm = 3000f;
    [Tooltip("Promjena u niži stupanj bez gasa (o/min).")]
    public float downshiftLightRpm = 1300f;
    [Tooltip("Najmanji razmak između dvije promjene stupnja (s).")]
    public float minShiftInterval = 0.7f;

    // Za bilježenje podataka ili HUD.
    public float EngineRpm { get; private set; }
    public string GearLabel { get; private set; } = "1";

    const float StartDeg = 210f;   // 0 na skali: dolje lijevo
    const float SweepDeg = 240f;   // skala ide u smjeru kazaljke do dolje desno (dno ostaje slobodno)

    CarController car;
    Transform speedNeedle, rpmNeedle;
    TextMeshPro speedText, gearText;
    TextMeshPro lowBeamText, highBeamText;   // kontrolne oznake svjetala između brojčanika
    Headlights headlights;
    int gear = 1;
    float wheelRadius = 0.32f;
    int lastSpeed = -1;
    string lastGear;
    readonly List<Object> owned = new List<Object>();

    public void Build(CarController car, Vector3 speedCenter, Vector3 tachCenter, float radius, Material needleMat,
                      Material ringMat)
    {
        this.car = car;
        if (car.rearLeft != null) wheelRadius = car.rearLeft.radius;

        speedNeedle = BuildDial("SpeedDial", speedCenter, radius, speedMax, 20f, 10f, 40f, 0f, needleMat,
                                v => v.ToString("0"), "km/h", ringMat, out speedText);
        rpmNeedle = BuildDial("TachDial", tachCenter, radius, rpmMax, 1000f, 500f, 1000f, redline, needleMat,
                              v => (v / 1000f).ToString("0"), "x1000", ringMat, out gearText);
        speedText.text = "0";
        gearText.text = "1";
        EngineRpm = idleRpm;

        // Kontrolne oznake svjetala - između brojčanika, u gornjoj polovici (donju skriva volan).
        Vector3 mid = (speedCenter + tachCenter) * 0.5f;
        lowBeamText = Text(transform, "LowBeamTell", "SVJETLA", mid + new Vector3(0f, radius * 0.55f, -0.002f),
                           radius * 0.12f, new Color(0.35f, 1f, 0.45f));
        highBeamText = Text(transform, "HighBeamTell", "DUGA", mid + new Vector3(0f, radius * 0.30f, -0.002f),
                            radius * 0.12f, new Color(0.35f, 0.6f, 1f));
        lowBeamText.gameObject.SetActive(false);
        highBeamText.gameObject.SetActive(false);
    }

    void Update()
    {
        if (car == null || speedNeedle == null) return;

        float kmh = car.SpeedKmh;
        SetNeedle(speedNeedle, kmh / speedMax);

        UpdateEngine();
        SetNeedle(rpmNeedle, EngineRpm / rpmMax);

        int s = Mathf.RoundToInt(kmh);
        if (s != lastSpeed) { lastSpeed = s; speedText.text = s.ToString(); }
        if (GearLabel != lastGear) { lastGear = GearLabel; gearText.text = GearLabel; }

        if (headlights == null) headlights = car.GetComponent<Headlights>();
        bool low = headlights != null && headlights.IsOn;
        bool high = headlights != null && headlights.IsHighOn;
        // Oznaka svjetala je uvijek vidljiva i pokazuje način: zeleno = svijetle,
        // sivo AUTO = automatski (dan), narančasto = ručno ugašena.
        if (lowBeamText != null && headlights != null)
        {
            string text; Color col;
            switch (Headlights.CurrentMode)
            {
                case Headlights.Mode.Auto:
                    text = low ? "SVJETLA  AUTO" : "AUTO";
                    col = low ? new Color(0.35f, 1f, 0.45f) : new Color(0.55f, 0.58f, 0.62f);
                    break;
                case Headlights.Mode.On:
                    text = "SVJETLA";
                    col = new Color(0.35f, 1f, 0.45f);
                    break;
                default:
                    text = "SVJETLA ISKLJ.";
                    col = new Color(1f, 0.62f, 0.15f);
                    break;
            }
            if (lowBeamText.text != text) lowBeamText.text = text;
            if (lowBeamText.color != col) lowBeamText.color = col;
            if (!lowBeamText.gameObject.activeSelf) lowBeamText.gameObject.SetActive(true);
        }
        if (highBeamText != null && highBeamText.gameObject.activeSelf != high) highBeamText.gameObject.SetActive(high);
    }

    void UpdateEngine()
    {
        // Okretaji i stupanj dolaze iz pogona auta (Drivetrain) - isti koji daje vuču.
        if (car.useDrivetrain && car.drivetrain != null)
        {
            EngineRpm = Mathf.Lerp(EngineRpm, car.drivetrain.Rpm, 1f - Mathf.Exp(-20f * Time.deltaTime));
            GearLabel = car.ForwardSpeed < -0.3f ? "R" : car.drivetrain.GearLabel;
            return;
        }

        // Stari model (bez Drivetraina): samo prikaz iz brzine kotača.
        float fwd = car.ForwardSpeed;
        float wheelRpm = Mathf.Abs(fwd) / (2f * Mathf.PI * wheelRadius) * 60f;
        float ratio;
        if (fwd < -0.3f) { GearLabel = "R"; ratio = reverseRatio; }
        else
        {
            float atGear = wheelRpm * gearRatios[gear - 1] * finalDrive;
            if (atGear > upshiftRpm && gear < gearRatios.Length) gear++;
            else if (atGear < downshiftLightRpm && gear > 1) gear--;
            GearLabel = gear.ToString();
            ratio = gearRatios[gear - 1];
        }
        float target = Mathf.Max(wheelRpm * ratio * finalDrive, idleRpm);
        EngineRpm = Mathf.Lerp(EngineRpm, Mathf.Min(target, rpmMax), 1f - Mathf.Exp(-10f * Time.deltaTime));
    }

    static void SetNeedle(Transform pivot, float fraction)
    {
        float deg = StartDeg - SweepDeg * Mathf.Clamp01(fraction);
        pivot.localRotation = Quaternion.Euler(0f, 0f, deg - 90f);   // igla u mirovanju gleda gore (+Y)
    }

    // Brojčanik: disk s teksturom skale, brojevi (TMP), kazaljka i digitalni prikaz.
    Transform BuildDial(string dialName, Vector3 center, float radius, float maxValue, float majorStep,
                        float minorStep, float labelStep, float redFrom, Material needleMat,
                        System.Func<float, string> label, string unit, Material ringMat,
                        out TextMeshPro centerText)
    {
        var root = new GameObject(dialName).transform;
        root.SetParent(transform, false);
        root.localPosition = center;
        root.localRotation = Quaternion.identity;   // lice gleda prema vozaču (-Z)

        // Lice brojčanika
        var tex = DialTexture(512, maxValue, majorStep, minorStep, redFrom);
        var faceMat = Lit("DialFace", Color.white);
        faceMat.mainTexture = tex;
        if (faceMat.HasProperty("_EmissionMap"))
        {
            faceMat.EnableKeyword("_EMISSION");
            faceMat.SetTexture("_EmissionMap", tex);
            faceMat.SetColor("_EmissionColor", new Color(0.75f, 0.75f, 0.75f));
        }
        var face = new GameObject("Face");
        face.transform.SetParent(root, false);
        face.AddComponent<MeshFilter>().sharedMesh = Disc(radius, 64);
        face.AddComponent<MeshRenderer>().sharedMaterial = faceMat;

        // Kromirani obruč oko brojčanika
        if (ringMat != null)
        {
            var ring = new GameObject("Ring");
            ring.transform.SetParent(root, false);
            ring.transform.localPosition = new Vector3(0f, 0f, -0.0025f);
            ring.AddComponent<MeshFilter>().sharedMesh = Ring(radius * 0.985f, radius * 1.08f, 64);
            ring.AddComponent<MeshRenderer>().sharedMaterial = ringMat;
        }

        // Brojevi uz glavne crtice
        // Brojevi svakih labelStep (brzinomjer: 40 km/h - troznamenkasti brojevi svakih 20 se dodiruju)
        for (float v = 0f; v <= maxValue + 0.01f; v += labelStep)
        {
            float a = (StartDeg - SweepDeg * v / maxValue) * Mathf.Deg2Rad;
            var p = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius * 0.60f;
            bool red = redFrom > 0f && v >= redFrom;
            Text(root, "Label_" + v, label(v), p + Vector3.back * 0.0015f, radius * 0.17f,
                 red ? new Color(1f, 0.3f, 0.25f) : Color.white);
        }
        // Digitalni prikaz u gornjoj polovici - donji dio brojčanika skriva središte volana.
        centerText = Text(root, "Value", "", new Vector3(0f, radius * 0.33f, -0.0015f), radius * 0.22f,
                          Color.white);
        Text(root, "Unit", unit, new Vector3(0f, -radius * 0.40f, -0.0015f), radius * 0.11f,
             new Color(0.7f, 0.7f, 0.72f));

        // Kazaljka (os u središtu, malo ispred lica)
        var pivot = new GameObject("NeedlePivot").transform;
        pivot.SetParent(root, false);
        pivot.localPosition = new Vector3(0f, 0f, -0.004f);
        var needle = new GameObject("Needle");
        needle.transform.SetParent(pivot, false);
        needle.AddComponent<MeshFilter>().sharedMesh = NeedleMesh(radius * 0.045f, -radius * 0.15f, radius * 0.88f);
        needle.AddComponent<MeshRenderer>().sharedMaterial = needleMat;

        var cap = new GameObject("Cap");
        cap.transform.SetParent(root, false);
        cap.transform.localPosition = new Vector3(0f, 0f, -0.005f);
        cap.AddComponent<MeshFilter>().sharedMesh = Disc(radius * 0.09f, 20);
        cap.AddComponent<MeshRenderer>().sharedMaterial = Lit("DialCap", new Color(0.08f, 0.08f, 0.09f));

        SetNeedle(pivot, 0f);
        return pivot;
    }

    TextMeshPro Text(Transform parent, string objName, string text, Vector3 pos, float height, Color color)
    {
        var go = new GameObject(objName);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        var t = go.AddComponent<TextMeshPro>();
        t.text = text;
        t.fontSize = height * 10f;          // TMP (3D): 10 pt ≈ 1 m visine retka
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.enableWordWrapping = false;
        t.rectTransform.sizeDelta = new Vector2(height * 6f, height * 1.5f);
        return t;
    }

    // Skala: crtice po luku od 270°, crvena zona za okretomjer.
    Texture2D DialTexture(int size, float maxValue, float majorStep, float minorStep, float redFrom)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.anisoLevel = 4;
        owned.Add(tex);

        var bg = new Color(0.035f, 0.035f, 0.045f);
        var ring = new Color(0.45f, 0.46f, 0.5f);
        var white = new Color(0.95f, 0.95f, 0.95f);
        var minorCol = new Color(0.7f, 0.7f, 0.72f);
        var red = new Color(0.9f, 0.12f, 0.08f);
        float toArc = SweepDeg * Mathf.Deg2Rad / maxValue;   // vrijednost -> radijani

        var px = new Color[size * size];
        for (int j = 0; j < size; j++)
        {
            float y = (j + 0.5f) / size * 2f - 1f;
            for (int i = 0; i < size; i++)
            {
                float x = (i + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(x * x + y * y);
                Color c = bg;

                if (r >= 0.94f && r <= 1f) c = ring;
                else if (r < 0.94f && r > 0.70f)
                {
                    float deg = Mathf.Atan2(y, x) * Mathf.Rad2Deg;
                    float d = Mathf.Repeat(StartDeg - deg, 360f);
                    if (d <= SweepDeg + 0.5f)
                    {
                        float v = d / SweepDeg * maxValue;
                        bool inRed = redFrom > 0f && v >= redFrom;

                        float major = Mathf.Round(v / majorStep) * majorStep;
                        float minor = Mathf.Round(v / minorStep) * minorStep;
                        float majArc = Mathf.Abs(v - major) * toArc * r;
                        float minArc = Mathf.Abs(v - minor) * toArc * r;

                        if (inRed && r > 0.885f) c = red;                                  // crvena zona
                        if (r > 0.74f && r < 0.9f && majArc < 0.016f) c = inRed ? red : white;
                        else if (r > 0.81f && r < 0.9f && minArc < 0.007f) c = inRed ? red : minorCol;
                    }
                }
                px[j * size + i] = c;
            }
        }
        tex.SetPixels(px);
        tex.Apply(true, false);
        return tex;
    }

    // Disk u ravnini XY, lice prema -Z (prema vozaču), UV preko cijele teksture.
    Mesh Disc(float radius, int segments)
    {
        var v = new Vector3[segments + 2];
        var uv = new Vector2[segments + 2];
        var t = new int[segments * 3];
        v[0] = Vector3.zero;
        uv[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i <= segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            v[i + 1] = new Vector3(c * radius, s * radius, 0f);
            uv[i + 1] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);
        }
        for (int i = 0; i < segments; i++)
        {
            t[i * 3] = 0; t[i * 3 + 1] = i + 2; t[i * 3 + 2] = i + 1;   // u smjeru kazaljke gledano s -Z
        }
        var m = new Mesh { name = "Disc", vertices = v, uv = uv, triangles = t };
        m.RecalculateNormals();
        m.RecalculateBounds();
        owned.Add(m);
        return m;
    }

    // Prsten (obruč) u ravnini XY, lice prema -Z.
    Mesh Ring(float inner, float outer, int segments)
    {
        var v = new Vector3[(segments + 1) * 2];
        var t = new int[segments * 6];
        for (int i = 0; i <= segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            v[i * 2] = new Vector3(c * inner, s * inner, 0f);
            v[i * 2 + 1] = new Vector3(c * outer, s * outer, 0f);
        }
        for (int i = 0; i < segments; i++)
        {
            int i0 = i * 2, o0 = i * 2 + 1, i1 = i * 2 + 2, o1 = i * 2 + 3;
            t[i * 6] = i0; t[i * 6 + 1] = i1; t[i * 6 + 2] = o1;
            t[i * 6 + 3] = i0; t[i * 6 + 4] = o1; t[i * 6 + 5] = o0;
        }
        var m = new Mesh { name = "Ring", vertices = v, triangles = t };
        m.RecalculateNormals();
        m.RecalculateBounds();
        owned.Add(m);
        return m;
    }

    // Kazaljka: tanki trokutasti krak od repa (tail) do vrha (tip) po +Y.
    Mesh NeedleMesh(float halfWidth, float tail, float tip)
    {
        var v = new[]
        {
            new Vector3(-halfWidth, tail, 0f), new Vector3(halfWidth, tail, 0f),
            new Vector3(halfWidth * 0.35f, tip, 0f), new Vector3(-halfWidth * 0.35f, tip, 0f),
        };
        var m = new Mesh { name = "Needle", vertices = v, triangles = new[] { 0, 3, 2, 0, 2, 1 } };
        m.RecalculateNormals();
        m.RecalculateBounds();
        owned.Add(m);
        return m;
    }

    Material Lit(string matName, Color color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var mat = new Material(shader) { name = matName, color = color };
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.35f);
        owned.Add(mat);
        return mat;
    }

    void OnDestroy()
    {
        foreach (var o in owned)
            if (o != null) Destroy(o);
        owned.Clear();
    }
}
