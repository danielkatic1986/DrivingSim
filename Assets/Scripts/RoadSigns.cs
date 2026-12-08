using System.Collections.Generic;
using TMPro;
using UnityEngine;

// Prometni znakovi za autocestu (izgled prema hrvatskim znakovima, pojednostavljeno):
//   ograničenje brzine  - bijeli krug s crvenim rubom i brojem
//   opasan zavoj        - bijeli trokut s crvenim rubom i crnom strelicom (lijevo/desno)
//   tunel               - plavi kvadrat s bijelim portalom tunela
//   autocesta           - zeleni kvadrat s bijelim simbolom autoceste
// Znak gleda prema vozaču koji mu se približava (lokalni -Z), stražnja strana je siva.
// Meshevi i materijali se rade jednom i dijele između svih znakova.
public class RoadSigns
{
    public enum Extra { None, CurveLeft, CurveRight, Tunnel, Motorway }

    const float DiscRadius = 0.5f;          // promjer 1 m (autocesta)
    const float TriangleSide = 1.25f;
    const float SquareSide = 1.0f;
    const float BoardCenterHeight = 2.3f;   // središte donjeg znaka iznad tla
    const float Gap = 0.12f;                // razmak između znakova na stupu
    const float PoleRadius = 0.045f;

    // Razmak slojeva lica znaka (prema vozaču = -Z). Mora biti ~1 cm: s manjim razmakom
    // se na 50-100 m zbog preciznosti dubine slojevi miješaju i znak treperi.
    const float Layer1 = -0.012f;   // bijela ploha / bijeli simbol
    const float Layer2 = -0.024f;   // crni simbol / unutarnji otvor
    const float LayerText = -0.034f;
    const float LayerBack = 0.010f; // stražnja (siva) strana

    Material red, white, black, blue, green, back, pole;
    Mesh limitMesh, curveLeftMesh, curveRightMesh, tunnelMesh, motorwayMesh, poleMesh, infoMesh;
    TMP_FontAsset font;

    public RoadSigns()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        red = Mat(shader, "SignRed", new Color(0.78f, 0.06f, 0.06f));
        white = Mat(shader, "SignWhite", new Color(0.93f, 0.93f, 0.92f));
        black = Mat(shader, "SignBlack", new Color(0.03f, 0.03f, 0.03f));
        blue = Mat(shader, "SignBlue", new Color(0.04f, 0.25f, 0.62f));
        green = Mat(shader, "SignGreen", new Color(0.03f, 0.42f, 0.20f));
        back = Mat(shader, "SignBack", new Color(0.42f, 0.43f, 0.45f));
        pole = Mat(shader, "SignPole", new Color(0.55f, 0.56f, 0.58f));

        limitMesh = BuildLimit();
        curveLeftMesh = BuildCurve(-1f);
        curveRightMesh = BuildCurve(1f);
        tunnelMesh = BuildTunnel();
        motorwayMesh = BuildMotorway();
        infoMesh = BuildInfo();

        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        poleMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);

        font = TMP_Settings.defaultFontAsset;
    }

    static Material Mat(Shader s, string n, Color c)
    {
        var m = new Material(s) { name = n, color = c };
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f);
        return m;
    }

    // Stup sa znakovima. limit <= 0 = bez znaka ograničenja (samo extra).
    // groundY = visina podloge (lokalno), signs su složeni odozdo prema gore.
    public GameObject Create(Transform parent, Vector3 localPos, Quaternion localRot, float groundY, int limit, Extra extra)
    {
        var root = new GameObject(limit > 0 ? "Sign_" + limit : "Sign_" + extra);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = new Vector3(localPos.x, groundY, localPos.z);
        root.transform.localRotation = localRot;

        float y = BoardCenterHeight;
        float top = y;
        if (limit > 0)
        {
            Board(root.transform, "Limit", limitMesh, new[] { red, white, back }, y);
            Number(root.transform, limit, y);
            top = y + DiscRadius;
            y = top + Gap;
        }
        if (extra != Extra.None)
        {
            float h = extra == Extra.CurveLeft || extra == Extra.CurveRight ? TriangleSide * 0.866f : SquareSide;
            float centerY = limit > 0 ? y + h * 0.5f : y;
            Mesh m; Material[] mats;
            switch (extra)
            {
                case Extra.CurveLeft: m = curveLeftMesh; mats = new[] { red, white, black, back }; break;
                case Extra.CurveRight: m = curveRightMesh; mats = new[] { red, white, black, back }; break;
                case Extra.Tunnel: m = tunnelMesh; mats = new[] { blue, white, back }; break;
                default: m = motorwayMesh; mats = new[] { green, white, back }; break;
            }
            // Trokut: mesh je centriran na težište, a ne na sredinu visine.
            float meshCenterOffset = (extra == Extra.CurveLeft || extra == Extra.CurveRight) ? -h / 6f : 0f;
            Board(root.transform, extra.ToString(), m, mats, centerY + meshCenterOffset);
            top = centerY + h * 0.5f;
        }

        // Stup do vrha znakova (malo iza znaka).
        var p = new GameObject("Pole");
        p.transform.SetParent(root.transform, false);
        p.transform.localPosition = new Vector3(0f, top * 0.5f, 0.06f);
        p.transform.localScale = new Vector3(PoleRadius * 2f, top * 0.5f, PoleRadius * 2f); // cilindar je visok 2 jedinice
        p.AddComponent<MeshFilter>().sharedMesh = poleMesh;
        p.AddComponent<MeshRenderer>().sharedMaterial = pole;
        return root;
    }

    // Plava ploča s bijelim tekstom (npr. "TUNEL / 650 m / UPALI SVJETLA") i simbolom tunela.
    const float InfoW = 1.5f, InfoH = 1.7f;

    public GameObject CreateInfo(Transform parent, Vector3 localPos, Quaternion localRot, float groundY, string text)
    {
        var root = new GameObject("Sign_Info");
        root.transform.SetParent(parent, false);
        root.transform.localPosition = new Vector3(localPos.x, groundY, localPos.z);
        root.transform.localRotation = localRot;

        float centerY = BoardCenterHeight + InfoH * 0.5f - 0.3f;
        Board(root.transform, "Info", infoMesh, new[] { blue, white, back }, centerY);

        var go = new GameObject("Text");
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = new Vector3(0f, centerY - 0.28f, LayerText);
        var t = go.AddComponent<TextMeshPro>();
        if (font != null) t.font = font;
        t.text = text;
        t.color = new Color(0.95f, 0.95f, 0.95f);
        t.fontStyle = FontStyles.Bold;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true;
        t.fontSizeMax = 3.2f;
        t.fontSizeMin = 1f;
        t.lineSpacing = -10f;
        t.rectTransform.sizeDelta = new Vector2(InfoW * 0.9f, InfoH * 0.55f);

        float top = centerY + InfoH * 0.5f;
        var p = new GameObject("Pole");
        p.transform.SetParent(root.transform, false);
        p.transform.localPosition = new Vector3(0f, top * 0.5f, 0.06f);
        p.transform.localScale = new Vector3(PoleRadius * 2f, top * 0.5f, PoleRadius * 2f);
        p.AddComponent<MeshFilter>().sharedMesh = poleMesh;
        p.AddComponent<MeshRenderer>().sharedMaterial = pole;
        return root;
    }

    static Mesh BuildInfo()
    {
        var b = new Builder(3);   // 0 plavo, 1 bijelo, 2 stražnja
        float w = InfoW * 0.5f, h = InfoH * 0.5f;
        b.Poly(0, Rect(-w, -h, w, h), 0f);
        b.Poly(2, Rect(-w, -h, w, h), LayerBack, false);
        // Bijeli rub
        float e = 0.035f;
        b.Poly(1, Rect(-w + e, h - 2f * e, w - e, h - e), Layer1);
        b.Poly(1, Rect(-w + e, -h + e, w - e, -h + 2f * e), Layer1);
        b.Poly(1, Rect(-w + e, -h + e, -w + 2f * e, h - e), Layer1);
        b.Poly(1, Rect(w - 2f * e, -h + e, w - e, h - e), Layer1);
        // Simbol tunela u gornjem dijelu
        float sy = h - 0.42f;
        Arch(b, 1, 0.26f, sy - 0.22f, sy + 0.02f, Layer1);
        Arch(b, 0, 0.17f, sy - 0.22f, sy + 0.02f, Layer2);
        return b.Build("SignInfo");
    }

    static void Board(Transform parent, string n, Mesh mesh, Material[] mats, float centerY)
    {
        var go = new GameObject(n);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, centerY, 0f);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterials = mats;
    }

    void Number(Transform parent, int limit, float centerY)
    {
        var go = new GameObject("Number");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, centerY, LayerText);
        var t = go.AddComponent<TextMeshPro>();
        if (font != null) t.font = font;
        t.text = limit.ToString();
        t.color = new Color(0.02f, 0.02f, 0.02f);
        t.fontStyle = FontStyles.Bold;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true;
        t.fontSizeMax = 4.6f;     // TMP 3D: 10 pt ≈ 1 m retka
        t.fontSizeMin = 2f;
        t.rectTransform.sizeDelta = new Vector2(DiscRadius * 1.45f, DiscRadius * 0.9f);
    }

    // ------------------------------------------------------------------
    // Meshevi (ravnina XY, lice prema -Z; slojevi se razmiču prema -Z)
    // ------------------------------------------------------------------
    class Builder
    {
        readonly List<Vector3> v = new List<Vector3>();
        readonly List<List<int>> subs = new List<List<int>>();

        public Builder(int submeshes)
        {
            for (int i = 0; i < submeshes; i++) subs.Add(new List<int>());
        }

        // Konveksni poligon (točke u smjeru suprotnom od kazaljke u XY) na dubini z.
        // front = vidljiv s -Z (lice znaka), inače s +Z (stražnja strana).
        public void Poly(int sub, IList<Vector2> pts, float z, bool front = true)
        {
            int s = v.Count;
            foreach (var p in pts) v.Add(new Vector3(p.x, p.y, z));
            var t = subs[sub];
            for (int k = 1; k + 1 < pts.Count; k++)
            {
                if (front) { t.Add(s); t.Add(s + k + 1); t.Add(s + k); }
                else { t.Add(s); t.Add(s + k); t.Add(s + k + 1); }
            }
        }

        public Mesh Build(string n)
        {
            var m = new Mesh { name = n };
            m.SetVertices(v);
            m.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }

    static List<Vector2> Circle(float r, int seg = 40)
    {
        var l = new List<Vector2>(seg);
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            l.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
        }
        return l;
    }

    // Jednakostranični trokut s vrhom gore, centriran na težište.
    static List<Vector2> Triangle(float side)
    {
        float h = side * 0.866f;
        return new List<Vector2> { new Vector2(-side * 0.5f, -h / 3f), new Vector2(side * 0.5f, -h / 3f), new Vector2(0f, h * 2f / 3f) };
    }

    static List<Vector2> Rect(float x0, float y0, float x1, float y1) =>
        new List<Vector2> { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };

    static Mesh BuildLimit()
    {
        var b = new Builder(3);   // 0 crveno, 1 bijelo, 2 stražnja
        b.Poly(0, Circle(DiscRadius), 0f);
        b.Poly(1, Circle(DiscRadius * 0.78f), Layer1);
        b.Poly(2, Circle(DiscRadius), LayerBack, false);
        return b.Build("SignLimit");
    }

    static Mesh BuildCurve(float dir)
    {
        var b = new Builder(4);   // 0 crveno, 1 bijelo, 2 crno, 3 stražnja
        b.Poly(0, Triangle(TriangleSide), 0f);
        b.Poly(1, Triangle(TriangleSide * 0.70f), Layer1);
        b.Poly(3, Triangle(TriangleSide), LayerBack, false);

        // Strelica: ravni dio gore, pa se savije u stranu zavoja (Bezier), na kraju glava.
        float w = 0.035f, z = Layer2;
        Vector2 p0 = new Vector2(-0.07f * dir, -0.17f), p1 = new Vector2(-0.07f * dir, 0.10f), p2 = new Vector2(0.08f * dir, 0.10f);
        const int n = 10;
        Vector2 prev = p0;
        for (int i = 1; i <= n; i++)
        {
            float t = i / (float)n;
            Vector2 cur = (1 - t) * (1 - t) * p0 + 2 * (1 - t) * t * p1 + t * t * p2;
            Vector2 d = (cur - prev).normalized;
            Vector2 nrm = new Vector2(-d.y, d.x) * w;
            var quad = new List<Vector2> { prev - nrm, prev + nrm, cur + nrm, cur - nrm };
            if (Cross(quad) < 0f) quad.Reverse();
            b.Poly(2, quad, z);
            prev = cur;
        }
        var head = new List<Vector2> { new Vector2(p2.x, p2.y - 0.075f), new Vector2(p2.x + 0.11f * dir, p2.y), new Vector2(p2.x, p2.y + 0.075f) };
        if (Cross(head) < 0f) head.Reverse();
        b.Poly(2, head, z);
        return b.Build(dir < 0f ? "SignCurveLeft" : "SignCurveRight");
    }

    static Mesh BuildTunnel()
    {
        var b = new Builder(3);   // 0 plavo, 1 bijelo, 2 stražnja
        float h = SquareSide * 0.5f;
        b.Poly(0, Rect(-h, -h, h, h), 0f);
        b.Poly(2, Rect(-h, -h, h, h), LayerBack, false);
        // Portal tunela: bijeli luk, unutra plavi otvor.
        Arch(b, 1, 0.30f, -0.30f, 0.05f, Layer1);
        Arch(b, 0, 0.20f, -0.30f, 0.05f, Layer2);
        return b.Build("SignTunnel");
    }

    // Luk: pravokutnik od yBottom do ySpring + polukrug polumjera r iznad.
    static void Arch(Builder b, int sub, float r, float yBottom, float ySpring, float z)
    {
        b.Poly(sub, Rect(-r, yBottom, r, ySpring), z);
        var half = new List<Vector2>();
        const int seg = 16;
        for (int i = 0; i <= seg; i++)
        {
            float a = i * Mathf.PI / seg;
            half.Add(new Vector2(Mathf.Cos(a) * r, ySpring + Mathf.Sin(a) * r));
        }
        b.Poly(sub, half, z);
    }

    static Mesh BuildMotorway()
    {
        var b = new Builder(3);   // 0 zeleno, 1 bijelo, 2 stražnja
        float h = SquareSide * 0.5f;
        b.Poly(0, Rect(-h, -h, h, h), 0f);
        b.Poly(2, Rect(-h, -h, h, h), LayerBack, false);
        // Simbol autoceste: nadvožnjak preko dvije kolničke trake u perspektivi.
        float z = Layer1;
        b.Poly(1, Rect(-0.36f, 0.12f, 0.36f, 0.22f), z);                       // nadvožnjak
        b.Poly(1, new List<Vector2> { new Vector2(-0.34f, -0.36f), new Vector2(-0.08f, -0.36f), new Vector2(-0.04f, 0.10f), new Vector2(-0.10f, 0.10f) }, z);
        b.Poly(1, new List<Vector2> { new Vector2(0.08f, -0.36f), new Vector2(0.34f, -0.36f), new Vector2(0.10f, 0.10f), new Vector2(0.04f, 0.10f) }, z);
        return b.Build("SignMotorway");
    }

    // Predznak površine poligona (pozitivno = suprotno od kazaljke).
    static float Cross(List<Vector2> p)
    {
        float a = 0f;
        for (int i = 0; i < p.Count; i++)
        {
            var c = p[i];
            var d = p[(i + 1) % p.Count];
            a += c.x * d.y - d.x * c.y;
        }
        return a;
    }
}
