using UnityEngine;
using UnityEngine.Rendering.Universal;

// Retrovizor: kamera na mjestu stakla renderira pogled unatrag u RenderTexture,
// a staklo ga prikazuje. Staklo je zakrenuto kao pravi retrovizor podešen za
// vozača: normala je simetrala smjera prema očima i smjera pogleda (viewDir),
// pa vozač u njemu vidi upravo ono što snima kamera. Slika je zrcalna jer je
// u = 1 na strani stakla koja je vozaču lijevo.
public class CarMirror : MonoBehaviour
{
    Camera cam;
    RenderTexture rt;
    Material glassMat;
    Mesh glassMesh, housingMesh;

    const float Roundness = 4f;   // eksponent superelipse: 2 = elipsa, veće = uglatije

    // Sve pozicije i smjerovi su u lokalnom prostoru auta (car).
    public static CarMirror Create(string mirrorName, Transform car, Vector3 center, Vector2 glassSize,
                                   Vector3 eye, Vector3 viewDir, float verticalFov, int texHeight,
                                   Material housingMat, Vector3 housingSize, bool addCollider = false)
    {
        Vector3 v = viewDir.normalized;
        Vector3 n = ((eye - center).normalized + v).normalized;

        var go = new GameObject(mirrorName);
        go.transform.SetParent(car, false);
        go.transform.localPosition = center;
        go.transform.localRotation = Quaternion.LookRotation(n, Vector3.up);   // +Z = prema vozaču

        var mirror = go.AddComponent<CarMirror>();
        mirror.Build(car, center, n, glassSize, v, verticalFov, texHeight, housingMat, housingSize);

        // Vanjski retrovizor strši 15-20 cm iz auta - bez collidera bi prolazio kroz zidove.
        if (addCollider)
        {
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0f, -housingSize.z * 0.5f);
            col.size = housingSize;
        }
        return mirror;
    }

    void Build(Transform car, Vector3 center, Vector3 n, Vector2 glassSize, Vector3 viewDir,
               float verticalFov, int texHeight, Material housingMat, Vector3 housingSize)
    {
        // Zaobljeno kućište iza stakla (kupola zaobljenog pravokutnika).
        if (housingMat != null)
        {
            housingMesh = Housing(housingSize.x * 0.5f, housingSize.y * 0.5f, housingSize.z,
                                  glassSize.x * 0.5f, glassSize.y * 0.5f);
            var housing = new GameObject("Housing");
            housing.transform.SetParent(transform, false);
            housing.AddComponent<MeshFilter>().sharedMesh = housingMesh;
            housing.AddComponent<MeshRenderer>().sharedMaterial = housingMat;
        }

        // Slika
        int texWidth = Mathf.Max(16, Mathf.RoundToInt(texHeight * glassSize.x / glassSize.y));
        // 24-bitna dubina: sa 16 bita i near 0.05 na 20 m se ne razlikuju plohe bliže od ~12 cm
        // (stakla kamiona, tanki dijelovi i sjene u retrovizoru su treperili).
        rt = new RenderTexture(texWidth, texHeight, 24) { name = name + "_RT" };
        rt.Create();

        var camGo = new GameObject(name + "Camera");
        camGo.transform.SetParent(car, false);
        camGo.transform.localPosition = center + n * 0.01f;
        camGo.transform.localRotation = Quaternion.LookRotation(viewDir, Vector3.up);
        cam = camGo.AddComponent<Camera>();
        cam.targetTexture = rt;
        cam.fieldOfView = verticalFov;
        cam.nearClipPlane = 0.15f;   // veći near = bolja preciznost dubine (manje treperenja)
        cam.farClipPlane = 400f;
        cam.depth = -5f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            data.renderShadows = false;
            data.renderPostProcessing = false;
        }

        // Staklo: zaobljeni pravokutnik vidljiv s +Z strane (prema vozaču).
        glassMesh = GlassMesh(glassSize.x * 0.5f, glassSize.y * 0.5f, 48);

        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Texture");
        glassMat = new Material(shader) { name = name + "_Glass", mainTexture = rt, color = new Color(0.9f, 0.92f, 0.95f) };

        var glass = new GameObject("Glass");
        glass.transform.SetParent(transform, false);
        glass.AddComponent<MeshFilter>().sharedMesh = glassMesh;
        glass.AddComponent<MeshRenderer>().sharedMaterial = glassMat;
    }

    // Točka na rubu zaobljenog pravokutnika (superelipsa) za kut t.
    static Vector2 Rim(float a, float b, float t)
    {
        float c = Mathf.Cos(t), s = Mathf.Sin(t);
        float e = 2f / Roundness;
        return new Vector2(a * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), e),
                           b * Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), e));
    }

    static Mesh GlassMesh(float a, float b, int segments)
    {
        var v = new Vector3[segments + 1];
        var uv = new Vector2[segments + 1];
        var t = new int[segments * 3];
        v[0] = Vector3.zero;
        uv[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < segments; i++)
        {
            Vector2 p = Rim(a, b, i * Mathf.PI * 2f / segments);
            v[i + 1] = new Vector3(p.x, p.y, 0f);
            uv[i + 1] = new Vector2(0.5f + p.x / (2f * a), 0.5f + p.y / (2f * b));
        }
        for (int i = 0; i < segments; i++)
        {
            // kut raste -> normala +Z (lice prema vozaču)
            t[i * 3] = 0; t[i * 3 + 1] = i + 1; t[i * 3 + 2] = (i + 1) % segments + 1;
        }
        var m = new Mesh { name = "MirrorGlass", vertices = v, uv = uv, triangles = t };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Kupola iza stakla: prsteni zaobljenog pravokutnika koji se prema natrag
    // smanjuju (kao četvrtina elipse u presjeku). Prednji prsten je malo veći od stakla.
    static Mesh Housing(float a, float b, float depth, float glassA, float glassB)
    {
        const int seg = 40, rings = 8;
        var v = new Vector3[seg * (rings + 1)];
        var n = new Vector3[v.Length];
        for (int r = 0; r <= rings; r++)
        {
            float th = r / (float)rings * Mathf.PI * 0.5f;
            float sc = Mathf.Max(Mathf.Cos(th), 0.08f);
            float z = -0.002f - depth * Mathf.Sin(th);
            for (int i = 0; i < seg; i++)
            {
                Vector2 p = Rim(a, b, i * Mathf.PI * 2f / seg) * sc;
                v[r * seg + i] = new Vector3(p.x, p.y, z);
                // normala elipsoida - prema van i natrag
                n[r * seg + i] = new Vector3(p.x / (a * a), p.y / (b * b), (z + 0.002f) / (depth * depth)).normalized;
            }
        }
        var tris = new System.Collections.Generic.List<int>();
        Vector3 inside = new Vector3(0f, 0f, -depth * 0.4f);
        for (int r = 0; r < rings; r++)
            for (int i = 0; i < seg; i++)
            {
                int a0 = r * seg + i, a1 = r * seg + (i + 1) % seg;
                int b0 = a0 + seg, b1 = a1 + seg;
                AddTri(tris, v, inside, a0, a1, b1);
                AddTri(tris, v, inside, a0, b1, b0);
            }
        // Poklopac straga (zadnji prsten je mali, zatvori ga) + prednji okvir oko stakla.
        int back = v.Length, bezel = back + 1;
        var vv = new Vector3[v.Length + 1 + seg * 2];
        var nn = new Vector3[vv.Length];
        v.CopyTo(vv, 0); n.CopyTo(nn, 0);
        vv[back] = new Vector3(0f, 0f, -0.002f - depth);
        nn[back] = Vector3.back;
        for (int i = 0; i < seg; i++)
        {
            float t = i * Mathf.PI * 2f / seg;
            Vector2 o = Rim(a, b, t), g = Rim(glassA, glassB, t) * 0.98f;
            vv[bezel + i * 2] = new Vector3(o.x, o.y, -0.001f);
            vv[bezel + i * 2 + 1] = new Vector3(g.x, g.y, -0.001f);
            nn[bezel + i * 2] = nn[bezel + i * 2 + 1] = Vector3.forward;
        }
        for (int i = 0; i < seg; i++)
        {
            AddTri(tris, vv, inside, back, rings * seg + i, rings * seg + (i + 1) % seg);
            int o0 = bezel + i * 2, g0 = o0 + 1, o1 = bezel + ((i + 1) % seg) * 2, g1 = o1 + 1;
            AddTri(tris, vv, inside, o0, o1, g1);
            AddTri(tris, vv, inside, o0, g1, g0);
            // spoj okvira s kupolom (prednji prsten kupole je na z = -0.002)
            AddTri(tris, vv, inside, o0, i, (i + 1) % seg);
            AddTri(tris, vv, inside, o0, (i + 1) % seg, o1);
        }

        var m = new Mesh { name = "MirrorHousing", vertices = vv, normals = nn, triangles = tris.ToArray() };
        m.RecalculateBounds();
        return m;
    }

    // Trokut okrenut prema van (u Unityju je lice na strani cross(b-a, c-a)).
    static void AddTri(System.Collections.Generic.List<int> tris, Vector3[] v, Vector3 inside, int i0, int i1, int i2)
    {
        Vector3 a = v[i0], b = v[i1], c = v[i2];
        Vector3 f = Vector3.Cross(b - a, c - a);
        if (Vector3.Dot(f, (a + b + c) / 3f - inside) < 0f) { int tmp = i1; i1 = i2; i2 = tmp; }
        tris.Add(i0); tris.Add(i1); tris.Add(i2);
    }

    void OnDestroy()
    {
        if (cam != null) cam.targetTexture = null;
        if (rt != null) { rt.Release(); Destroy(rt); }
        if (glassMat != null) Destroy(glassMat);
        if (glassMesh != null) Destroy(glassMesh);
        if (housingMesh != null) Destroy(housingMesh);
        if (cam != null) Destroy(cam.gameObject);
    }
}
