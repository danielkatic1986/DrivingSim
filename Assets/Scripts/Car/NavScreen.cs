using System.Collections.Generic;
using UnityEngine;
using TMPro;

// Središnji ekran: navigacija kao u pravom autu - shematska karta (siva cesta s plavom
// rutom po sredini, kao u Google Maps) nacrtana izravno iz putanje autoceste, oznaka
// auta, sat (doba dana iz TimeOfDay), preostalo do cilja i brzina.
// Nema tankih crta: crta od 1-2 piksela pri svakom pomaku auta skače između piksela i treperi.
//
// Karta se NE snima kamerom: prije je ortografska kamera s visine snimala stvarni svijet
// u RenderTexture, pa je noću ekran titrao (vidjela su se samo svjetla vozila koja se
// pale/gase, a URP Forward+ s dodatnim svjetlima u ortografskoj kameri zna treperiti).
// Ovako je slika ista danju i noću i nema dodatnog renderiranja scene.
public class NavScreen : MonoBehaviour
{
    [Tooltip("Pola visine prikazanog područja karte (m).")]
    public float mapHalfHeight = 32f;
    [Tooltip("Koliko je središte karte ispred auta (m) - auto je u donjem dijelu ekrana.")]
    public float lookAhead = 12f;

    [Header("Boje karte")]
    public Color backgroundColor = new Color(0.07f, 0.09f, 0.12f);
    public Color roadColor = new Color(0.36f, 0.39f, 0.44f);
    public Color routeColor = new Color(0.25f, 0.60f, 1.00f);
    [Tooltip("Koliko je cesta na karti šira od stvarne (čitljivost, kao u navigacijama).")]
    public float roadWidthScale = 1.3f;
    [Tooltip("Širina plave rute kao dio širine ceste (0-1).")]
    [Range(0.1f, 1f)] public float routeWidthFraction = 0.45f;

    CarController car;
    TimeOfDay timeOfDay;
    HighwayGenerator highway;
    TextMeshPro clockText, speedText, progressText, limitText;
    GameObject limitSign;
    int lastLimit = -1;
    bool lastOver;
    string lastProgress;
    Material bgMat, roadMat, routeMat, barMat, limitRedMat, limitWhiteMat;
    Mesh quadMesh, markerMesh, roadMesh, routeMesh, discMesh;
    static readonly Color SpeedNormalColor = new Color(0.85f, 0.92f, 1f);
    static readonly Color SpeedOverColor = new Color(1f, 0.32f, 0.28f);
    int lastMinute = -1, lastSpeed = -1;

    Vector2 halfSize;     // pola veličine ekrana (m, lokalno)
    float scale;          // metara ekrana po metru svijeta

    // Međuspremnici za gradnju mesha bez alokacija svaki frame.
    readonly List<Vector3> verts = new List<Vector3>();
    readonly List<int> tris = new List<int>();
    readonly List<Vector2> polyA = new List<Vector2>(8), polyB = new List<Vector2>(8);
    readonly List<Vector3> pathPos = new List<Vector3>(64);
    readonly List<Vector3> pathRight = new List<Vector3>(64);

    // center/size u lokalnom prostoru auta; ekran gleda prema vozaču (-Z).
    public void Build(CarController car, Vector3 center, Vector2 size, Material markerMat)
    {
        this.car = car;
        timeOfDay = FindAnyObjectByType<TimeOfDay>();
        highway = FindAnyObjectByType<HighwayGenerator>();

        transform.SetParent(car.transform, false);
        transform.localPosition = center;
        transform.localRotation = Quaternion.identity;

        halfSize = size * 0.5f;
        scale = size.y / (2f * mapHalfHeight);

        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Unlit/Color");

        // Slojevi (prema vozaču = -Z): pozadina, cesta, ruta, oznaka, traka, tekst - 1 mm razmaka.
        quadMesh = Quad(halfSize.x, halfSize.y);
        bgMat = new Material(unlit) { name = "NavBackground", color = backgroundColor };
        Child("Map", Vector3.zero, quadMesh, bgMat);

        roadMat = new Material(unlit) { name = "NavRoad", color = roadColor };
        routeMat = new Material(unlit) { name = "NavRoute", color = routeColor };
        roadMesh = DynamicMesh("NavRoadMesh");
        routeMesh = DynamicMesh("NavRouteMesh");
        Child("Road", new Vector3(0f, 0f, -0.001f), roadMesh, roadMat);
        Child("Route", new Vector3(0f, 0f, -0.002f), routeMesh, routeMat);

        // Oznaka auta (strelica) - auto je lookAhead metara ispod središta karte.
        float markerY = -lookAhead * scale;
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
        Child("Marker", new Vector3(0f, markerY, -0.003f), markerMesh, markerMat);

        // Gornja traka: sat lijevo, preostalo u sredini, brzina desno
        float barH = size.y * 0.17f;
        barMat = new Material(unlit) { name = "NavBar", color = new Color(0.05f, 0.07f, 0.1f) };
        Child("TopBar", new Vector3(0f, size.y * 0.5f - barH * 0.5f, -0.004f),
              Quad(size.x * 0.5f, barH * 0.5f), barMat);

        // Tri fiksna polja (sat | preostalo | brzina) - tekst se po potrebi smanji da ne
        // uđe u susjedno polje.
        float barY = size.y * 0.5f - barH * 0.5f;
        clockText = Label("Clock", new Vector3(-size.x * 0.36f, barY, -0.005f),
                          barH * 0.58f, TextAlignmentOptions.Left, size.x * 0.24f);
        speedText = Label("Speed", new Vector3(size.x * 0.33f, barY, -0.005f),
                          barH * 0.58f, TextAlignmentOptions.Right, size.x * 0.30f);
        progressText = Label("Progress", new Vector3(0f, barY, -0.005f),
                             barH * 0.58f, TextAlignmentOptions.Center, size.x * 0.34f);
        progressText.color = new Color(1f, 0.82f, 0.45f);

        // Znak trenutnog ograničenja brzine (dolje lijevo), kao u pravoj navigaciji.
        float r = size.y * 0.15f;
        limitSign = new GameObject("LimitSign");
        limitSign.transform.SetParent(transform, false);
        limitSign.transform.localPosition = new Vector3(-halfSize.x + r + size.y * 0.05f, -halfSize.y + r + size.y * 0.05f, 0f);
        discMesh = Disc(1f, 40);
        limitRedMat = new Material(unlit) { name = "NavLimitRed", color = new Color(0.85f, 0.08f, 0.08f) };
        limitWhiteMat = new Material(unlit) { name = "NavLimitWhite", color = new Color(0.96f, 0.96f, 0.96f) };
        var red = Child("Ring", new Vector3(0f, 0f, -0.0042f), discMesh, limitRedMat);
        red.transform.SetParent(limitSign.transform, false);
        red.transform.localScale = new Vector3(r, r, 1f);
        var white = Child("Face", new Vector3(0f, 0f, -0.0046f), discMesh, limitWhiteMat);
        white.transform.SetParent(limitSign.transform, false);
        white.transform.localScale = new Vector3(r * 0.78f, r * 0.78f, 1f);
        limitText = Label("LimitNumber", Vector3.zero, r * 0.75f, TextAlignmentOptions.Center, r * 1.4f);
        limitText.transform.SetParent(limitSign.transform, false);
        limitText.transform.localPosition = new Vector3(0f, 0f, -0.0052f);
        limitText.color = new Color(0.02f, 0.02f, 0.02f);
        limitText.fontStyle = FontStyles.Bold;
        limitSign.SetActive(false);
    }

    // Krug polumjera r u ravnini XY, lice prema -Z.
    static Mesh Disc(float r, int seg)
    {
        var v = new Vector3[seg + 1];
        var t = new int[seg * 3];
        v[0] = Vector3.zero;
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            v[i + 1] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
            t[i * 3] = 0;
            t[i * 3 + 1] = (i + 1) % seg + 1;
            t[i * 3 + 2] = i + 1;
        }
        var m = new Mesh { name = "NavDisc", vertices = v, triangles = t };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    void LateUpdate()
    {
        if (car == null) return;

        UpdateMap();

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

        // Ograničenje brzine i upozorenje (brzina crvena kad je iznad ograničenja).
        int limit = scenario != null ? scenario.CurrentLimit : 0;
        if (limit != lastLimit)
        {
            lastLimit = limit;
            limitSign.SetActive(limit > 0);
            if (limit > 0) limitText.text = limit.ToString();
        }
        bool over = scenario != null && scenario.Speed != null && scenario.Speed.IsOver;
        if (over != lastOver)
        {
            lastOver = over;
            speedText.color = over ? SpeedOverColor : SpeedNormalColor;
        }
    }

    // ------------------------------------------------------------------
    // Karta iz putanje ceste
    // ------------------------------------------------------------------
    void UpdateMap()
    {
        if (highway == null) highway = FindAnyObjectByType<HighwayGenerator>();
        if (highway == null) return;

        // Putanja od ~45 m iza do ~120 m ispred auta (u zavoju dio izađe s ekrana - odreže se).
        float step = Mathf.Max(0.5f, highway.stepLength);
        int nearest = highway.GetNearestPathIndex(car.transform.position);
        int from = nearest - Mathf.CeilToInt((mapHalfHeight - lookAhead + 20f) / step);
        int to = nearest + Mathf.CeilToInt((mapHalfHeight + lookAhead + 60f) / step);

        pathPos.Clear();
        pathRight.Clear();
        for (int i = Mathf.Max(0, from); i <= to; i++)
        {
            if (!highway.TryGetPathPoint(i, 0f, out Vector3 p, out float h)) break;
            if (pathPos.Count > 0 && (p - pathPos[pathPos.Count - 1]).sqrMagnitude < 0.01f) break; // kraj rute
            pathPos.Add(p);
            pathRight.Add(new Vector3(Mathf.Cos(h), 0f, -Mathf.Sin(h)));
        }

        // Okvir auta u ravnini (smjer vožnje = gore na ekranu).
        Vector3 fwd = car.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        Vector3 origin = car.transform.position;

        float rw = highway.roadHalfWidth * roadWidthScale;
        float rh = rw * routeWidthFraction;

        BuildBand(roadMesh, -rw, rw, origin, fwd, right);
        BuildBand(routeMesh, -rh, rh, origin, fwd, right);
    }

    // Traka između pomaka a i b od sredine ceste, odrezana na rub ekrana.
    void BuildBand(Mesh mesh, float a, float b, Vector3 origin, Vector3 fwd, Vector3 right)
    {
        verts.Clear();
        tris.Clear();
        for (int i = 0; i + 1 < pathPos.Count; i++)
        {
            polyA.Clear();
            polyA.Add(ToScreen(pathPos[i] + pathRight[i] * a, origin, fwd, right));
            polyA.Add(ToScreen(pathPos[i] + pathRight[i] * b, origin, fwd, right));
            polyA.Add(ToScreen(pathPos[i + 1] + pathRight[i + 1] * b, origin, fwd, right));
            polyA.Add(ToScreen(pathPos[i + 1] + pathRight[i + 1] * a, origin, fwd, right));
            ClipToScreen();
            if (polyA.Count < 3) continue;

            int start = verts.Count;
            foreach (var v in polyA) verts.Add(new Vector3(v.x, v.y, 0f));
            // Lepeza, trokuti okrenuti prema vozaču (-Z) - isti smjer kao Quad().
            for (int k = 1; k + 1 < polyA.Count; k++)
            {
                tris.Add(start);
                tris.Add(start + k + 1);
                tris.Add(start + k);
            }
        }
        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0, false);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(halfSize.x * 2f, halfSize.y * 2f, 0.01f));
    }

    Vector2 ToScreen(Vector3 world, Vector3 origin, Vector3 fwd, Vector3 right)
    {
        Vector3 d = world - origin;
        return new Vector2(Vector3.Dot(d, right) * scale, (Vector3.Dot(d, fwd) - lookAhead) * scale);
    }

    // Sutherland-Hodgman: odreži polyA na pravokutnik ekrana (rezultat ostaje u polyA).
    void ClipToScreen()
    {
        Clip(0, -halfSize.x, false);
        Clip(0, halfSize.x, true);
        Clip(1, -halfSize.y, false);
        Clip(1, halfSize.y, true);
    }

    void Clip(int axis, float limit, bool keepBelow)
    {
        polyB.Clear();
        int n = polyA.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 cur = polyA[i];
            Vector2 prev = polyA[(i + n - 1) % n];
            bool curIn = keepBelow ? cur[axis] <= limit : cur[axis] >= limit;
            bool prevIn = keepBelow ? prev[axis] <= limit : prev[axis] >= limit;
            if (curIn != prevIn)
            {
                float t = (limit - prev[axis]) / (cur[axis] - prev[axis]);
                polyB.Add(Vector2.Lerp(prev, cur, t));
            }
            if (curIn) polyB.Add(cur);
        }
        polyA.Clear();
        polyA.AddRange(polyB);
    }

    static Mesh DynamicMesh(string meshName)
    {
        var m = new Mesh { name = meshName };
        m.MarkDynamic();
        return m;
    }

    GameObject Child(string childName, Vector3 pos, Mesh mesh, Material mat)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = pos;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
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
        t.textWrappingMode = TextWrappingModes.NoWrap;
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
        foreach (var m in new Object[] { bgMat, roadMat, routeMat, barMat, limitRedMat, limitWhiteMat,
                                         quadMesh, markerMesh, roadMesh, routeMesh, discMesh })
            if (m != null) Destroy(m);
    }
}
