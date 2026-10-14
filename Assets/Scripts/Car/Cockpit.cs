using UnityEngine;

// Placeholder interijer kokpita: instrumentna ploča + volan, građeni iz koda
// kao djeca "mount" transforma (CockpitCam). Volan je prsten (torus, s rupom) +
// glava + šipke, rotira se po kutu skretanja iz CarController-a. Pravi 3D
// model kasnije zamijeni vizuale - logika (rotacija, reference) ostaje.
public class Cockpit : MonoBehaviour
{
    [Tooltip("Auto s fizikom - čita kut skretanja. Ako prazno, traži na roditelju.")]
    public CarController car;
    [Tooltip("Roditelj interijera. Ako prazno, auto nađe CockpitCam (kamera u djeci).")]
    public Transform mount;

    [Header("Volan")]
    [Tooltip("Pozicija volana relativno na mount (naprijed +Z, dolje -Y).")]
    public Vector3 wheelLocalPos = new Vector3(0f, -0.2f, 0.5f);
    [Tooltip("Nagib stupa volana unatrag (stupnjevi od vodoravne).")]
    public float wheelTilt = 70f;
    [Tooltip("Polumjer volana (m).")]
    public float wheelRadius = 0.14f;
    [Tooltip("Debljina obruča volana, kao udio polumjera (0-0.5).")]
    [Range(0.03f, 0.3f)]
    public float rimThickness = 0.12f;
    [Tooltip("Koliko se volan okrene po 1° skretanja kotača (prijenosni omjer).")]
    public float steerToWheel = 9f;

    [Header("Instrumentna ploča")]
    public Vector3 dashLocalPos = new Vector3(0f, -0.24f, 0.55f);
    public Vector3 dashSize = new Vector3(1.3f, 0.08f, 0.2f);

    [Header("Izgled")]
    public Color interiorColor = new Color(0.1f, 0.1f, 0.12f);

    Transform wheelPivot;   // nagib + rotacija volana
    Transform wheelVisual;  // jedinični volan (major radius = 1), skalira se po wheelRadius
    Transform dash;
    Quaternion wheelBaseRot;
    Material mat;

    void Start()
    {
        if (car == null) car = GetComponentInParent<CarController>();
        if (mount == null)
        {
            var cam = GetComponentInChildren<Camera>();
            mount = cam != null ? cam.transform : transform;
        }
        if (car == null)
            Debug.LogWarning("Cockpit: nema CarController reference - volan se neće rotirati.");

        BuildDashboard();
        BuildWheel();
    }

    void Update()
    {
        if (mat != null) mat.color = interiorColor;

        if (dash != null)
        {
            dash.localPosition = dashLocalPos;
            dash.localScale = dashSize;
        }
        if (wheelPivot != null)
        {
            wheelPivot.localPosition = wheelLocalPos;
            if (wheelVisual != null) wheelVisual.localScale = Vector3.one * wheelRadius;
            // Volan se vrti oko stupa (lokalni Y pivota) suprotno kutu kotača.
            float wheelAngle = car != null ? -car.SteerAngle * steerToWheel : 0f;
            wheelPivot.localRotation = wheelBaseRot * Quaternion.Euler(0f, wheelAngle, 0f);
        }
    }

    void BuildDashboard()
    {
        dash = MakePrimitive(PrimitiveType.Cube, "Dashboard");
        dash.SetParent(mount, false);   // bez ovog ploča ostane na svjetskom ishodištu!
        dash.localPosition = dashLocalPos;
        dash.localScale = dashSize;
    }

    void BuildWheel()
    {
        // Pivot: nagnut unatrag - njegov lokalni Y je os stupa (rupa volana).
        wheelPivot = new GameObject("WheelPivot").transform;
        wheelPivot.SetParent(mount, false);
        wheelBaseRot = Quaternion.Euler(wheelTilt, 0f, 0f);

        // Jedinični volan (major radius = 1) -> cijeli se skalira po wheelRadius.
        wheelVisual = new GameObject("WheelVisual").transform;
        wheelVisual.SetParent(wheelPivot, false);

        // Obruč = prsten (torus) u XZ ravnini, rupa po Y. Ima šupljinu u sredini.
        var rim = new GameObject("WheelRim");
        rim.transform.SetParent(wheelVisual, false);
        rim.AddComponent<MeshFilter>().sharedMesh = BuildTorus(1f, rimThickness, 28, 12);
        Paint(rim.AddComponent<MeshRenderer>());

        // Glavčina u sredini (tanki disk).
        var hub = MakePrimitive(PrimitiveType.Cylinder, "WheelHub");
        hub.SetParent(wheelVisual, false);
        hub.localScale = new Vector3(0.35f, 0.04f, 0.35f);

        // Prečke: 3 tanke grede od glavčine do obruča (kut 90/210/330 = donja + dvije gornje).
        for (int i = 0; i < 3; i++)
        {
            var spoke = MakePrimitive(PrimitiveType.Cube, "WheelSpoke");
            spoke.SetParent(wheelVisual, false);
            spoke.localScale = new Vector3(0.9f, 0.05f, 0.09f);
            spoke.localPosition = Vector3.zero;
            spoke.localRotation = Quaternion.Euler(0f, 90f + i * 120f, 0f);
        }
    }

    // Torus mesh: prsten u XZ ravnini (rupa po Y osi). major = polumjer prstena,
    // minor = debljina cijevi (udio majora).
    Mesh BuildTorus(float major, float minor, int majorSeg, int minorSeg)
    {
        int stride = minorSeg + 1;
        var verts = new Vector3[(majorSeg + 1) * stride];
        var tris = new int[majorSeg * minorSeg * 6];
        int vi = 0;
        for (int i = 0; i <= majorSeg; i++)
        {
            float u = (float)i / majorSeg * Mathf.PI * 2f;
            float cu = Mathf.Cos(u), su = Mathf.Sin(u);
            for (int j = 0; j <= minorSeg; j++)
            {
                float v = (float)j / minorSeg * Mathf.PI * 2f;
                float r = major + minor * Mathf.Cos(v);
                verts[vi++] = new Vector3(r * cu, minor * Mathf.Sin(v), r * su);
            }
        }
        int ti = 0;
        for (int i = 0; i < majorSeg; i++)
            for (int j = 0; j < minorSeg; j++)
            {
                int a = i * stride + j, b = (i + 1) * stride + j;
                int c = (i + 1) * stride + (j + 1), d = i * stride + (j + 1);
                tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                tris[ti++] = a; tris[ti++] = c; tris[ti++] = d;
            }
        var mesh = new Mesh { name = "WheelTorus" };
        mesh.vertices = verts;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // Primitiv bez collidera (da ne dira fiziku auta), obojan interiorColor-om.
    Transform MakePrimitive(PrimitiveType type, string name)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        Paint(go.GetComponent<Renderer>());
        return go.transform;
    }

    // Zajednički materijal (jedan za sve dijelove interijera) - boja live-podesiva.
    void Paint(Renderer rend)
    {
        if (rend == null) return;
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            mat = shader != null ? new Material(shader) : rend.material;
            mat.color = interiorColor;
        }
        rend.sharedMaterial = mat;
    }

    // Runtime materijal se ne čisti sam - uništi ga da ne leaka do scene unload.
    void OnDestroy()
    {
        if (mat != null) Destroy(mat);
    }
}
