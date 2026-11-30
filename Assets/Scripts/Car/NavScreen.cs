using UnityEngine;
using UnityEngine.Rendering.Universal;
using TMPro;

// Središnji ekran: navigacija - karta odozgo (ortografska kamera prati auto,
// smjer vožnje je uvijek gore), oznaka auta, sat (doba dana iz TimeOfDay) i brzina.
public class NavScreen : MonoBehaviour
{
    [Tooltip("Pola visine prikazanog područja karte (m).")]
    public float mapHalfHeight = 45f;
    [Tooltip("Koliko je središte karte ispred auta (m) - auto je u donjem dijelu ekrana.")]
    public float lookAhead = 18f;
    public float cameraHeight = 150f;

    CarController car;
    TimeOfDay timeOfDay;
    Camera cam;
    RenderTexture rt;
    TextMeshPro clockText, speedText, progressText;
    string lastProgress;
    Material screenMat, barMat;
    Mesh quadMesh, markerMesh;
    int lastMinute = -1, lastSpeed = -1;

    // center/size u lokalnom prostoru auta; ekran gleda prema vozaču (-Z).
    public void Build(CarController car, Vector3 center, Vector2 size, Material markerMat)
    {
        this.car = car;
        timeOfDay = FindAnyObjectByType<TimeOfDay>();

        transform.SetParent(car.transform, false);
        transform.localPosition = center;
        transform.localRotation = Quaternion.identity;

        int texW = 512, texH = Mathf.Max(64, Mathf.RoundToInt(texW * size.y / size.x));
        rt = new RenderTexture(texW, texH, 16) { name = "NavScreen_RT" };
        rt.Create();

        var camGo = new GameObject("NavCamera");            // ne prati nagib auta - zato nije dijete
        cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = mapHalfHeight;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = cameraHeight + 100f;
        cam.targetTexture = rt;
        cam.depth = -6f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) { data.renderShadows = false; data.renderPostProcessing = false; }

        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Unlit/Texture");

        // Slika karte
        quadMesh = Quad(size.x * 0.5f, size.y * 0.5f);
        screenMat = new Material(unlit) { name = "NavScreen", mainTexture = rt, color = new Color(0.95f, 0.97f, 1f) };
        Child("Map", Vector3.zero, quadMesh, screenMat);

        // Oznaka auta (strelica) - auto je lookAhead metara ispod središta karte.
        float markerY = -lookAhead / (2f * mapHalfHeight) * size.y;
        float s = size.y * 0.07f;
        markerMesh = new Mesh
        {
            name = "NavMarker",
            vertices = new[] { new Vector3(0f, s, 0f), new Vector3(s * 0.65f, -s * 0.7f, 0f),
                               new Vector3(0f, -s * 0.35f, 0f), new Vector3(-s * 0.65f, -s * 0.7f, 0f) },
            triangles = new[] { 3, 0, 2, 2, 0, 1 },
        };
        markerMesh.RecalculateNormals();
        markerMesh.RecalculateBounds();
        Child("Marker", new Vector3(0f, markerY, -0.001f), markerMesh, markerMat);

        // Gornja traka: sat lijevo, brzina desno
        float barH = size.y * 0.17f;
        barMat = new Material(unlit) { name = "NavBar", color = new Color(0.05f, 0.07f, 0.1f) };
        var bar = Child("TopBar", new Vector3(0f, size.y * 0.5f - barH * 0.5f, -0.0008f),
                        Quad(size.x * 0.5f, barH * 0.5f), barMat);
        bar.name = "TopBar";

        // Tri fiksna polja (sat | preostalo | brzina) - tekst se po potrebi smanji da ne
        // uđe u susjedno polje.
        float barY = size.y * 0.5f - barH * 0.5f;
        clockText = Label("Clock", new Vector3(-size.x * 0.36f, barY, -0.0015f),
                          barH * 0.58f, TextAlignmentOptions.Left, size.x * 0.24f);
        speedText = Label("Speed", new Vector3(size.x * 0.33f, barY, -0.0015f),
                          barH * 0.58f, TextAlignmentOptions.Right, size.x * 0.30f);
        // Preostalo do cilja scenarija (ScenarioManager), u sredini trake.
        progressText = Label("Progress", new Vector3(0f, barY, -0.0015f),
                             barH * 0.58f, TextAlignmentOptions.Center, size.x * 0.34f);
        progressText.color = new Color(1f, 0.82f, 0.45f);
    }

    void LateUpdate()
    {
        if (car == null || cam == null) return;

        Vector3 fwd = car.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();

        cam.transform.position = car.transform.position + fwd * lookAhead + Vector3.up * cameraHeight;
        cam.transform.rotation = Quaternion.LookRotation(Vector3.down, fwd);   // smjer vožnje = gore

        float hour = timeOfDay != null ? timeOfDay.CurrentHour
                                       : (float)System.DateTime.Now.TimeOfDay.TotalHours;
        int minute = Mathf.FloorToInt(hour * 60f) % (24 * 60);
        if (minute != lastMinute)
        {
            lastMinute = minute;
            clockText.text = $"{minute / 60:00}:{minute % 60:00}";
        }
        var scenario = ScenarioManager.Active;
        string progress = scenario != null && scenario.showProgressOnNavScreen ? scenario.ProgressText : "";
        if (progress != lastProgress)
        {
            lastProgress = progress;
            progressText.text = progress;
        }

        int kmh = Mathf.RoundToInt(car.SpeedKmh);
        if (kmh != lastSpeed)
        {
            lastSpeed = kmh;
            speedText.text = kmh + " km/h";
        }
    }

    GameObject Child(string childName, Vector3 pos, Mesh mesh, Material mat)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = pos;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    TextMeshPro Label(string labelName, Vector3 pos, float height, TextAlignmentOptions align, float width)
    {
        var go = new GameObject(labelName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = pos;
        var t = go.AddComponent<TextMeshPro>();
        t.fontSize = height * 10f;          // TMP (3D): 10 pt ≈ 1 m
        t.color = new Color(0.85f, 0.92f, 1f);
        t.alignment = align;
        t.enableWordWrapping = false;
        t.enableAutoSizing = true;          // dulji tekst se smanji umjesto da prijeđe u susjedno polje
        t.fontSizeMax = height * 10f;
        t.fontSizeMin = height * 4f;
        t.rectTransform.sizeDelta = new Vector2(width, height * 1.4f);
        return t;
    }

    // Pravokutnik u ravnini XY vidljiv s -Z strane (prema vozaču).
    static Mesh Quad(float w, float h)
    {
        var m = new Mesh
        {
            name = "NavQuad",
            vertices = new[] { new Vector3(-w, -h, 0f), new Vector3(w, -h, 0f), new Vector3(w, h, 0f), new Vector3(-w, h, 0f) },
            uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
            triangles = new[] { 0, 3, 2, 0, 2, 1 },
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    void OnDestroy()
    {
        if (cam != null) { cam.targetTexture = null; Destroy(cam.gameObject); }
        if (rt != null) { rt.Release(); Destroy(rt); }
        if (screenMat != null) Destroy(screenMat);
        if (barMat != null) Destroy(barMat);
        if (quadMesh != null) Destroy(quadMesh);
        if (markerMesh != null) Destroy(markerMesh);
    }
}
