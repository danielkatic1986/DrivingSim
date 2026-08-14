using System.Collections.Generic;
using UnityEngine;

// Proceduralno generira mesh pločice (trava, cesta, razdjelna linija) umjesto
// statičnih Cube-ova u prefabu. Visina SVAKOG vrha računa se bilinearno iz ista
// 4 ugla pločice koje koristi i TerrainGenerator (isti coord*tileSize == coord*heightGridSize
// kutovi) - pa je svaki rub pločice matematički identična funkcija onome što susjedna
// pločica (i teren ispod) računa za taj isti rub, bez obzira na to koliko je teren
// unutar pločice zakrivljen. To je razlika od stare metode (jedna kruta ravnina
// prosječnog nagiba za cijelu pločicu), koja je ostavljala sićušne pukotine.
//
// Smjerovi ceste (north/east/south/west) koje WFCTileGenerator prosljeđuje su već
// KONAČNI, svjetski smjerovi (iz TileVariant.sockets nakon WFC rotacije) - objekt
// se više uopće ne rotira, cijela orijentacija je zapečena izravno u mesh.
[RequireComponent(typeof(TileData))]
public class TileVisual : MonoBehaviour
{
    [Header("Materijali")]
    public Material groundMaterial;
    public Material roadMaterial;
    public Material lineMaterial;

    [Header("Dimenzije")]
    [Tooltip("Ukupna širina ceste (obje trake zajedno, jedna po svakom smjeru vožnje).")]
    public float roadWidth = 6f;
    [Tooltip("Širina razdjelne linije po sredini ceste.")]
    public float lineWidth = 0.25f;
    [Tooltip("Broj segmenata kojima se aproksimira zaobljeni zavoj - veće = glađi luk.")]
    public int curveSegments = 16;

    [Header("Visinski offseti (protiv z-fightinga)")]
    [Tooltip("Diže WFC travu iznad stvarnog terrain mesha ispod (koji koristi identičnu bilinearnu formulu, pa bi bez ovoga ležali na potpuno istoj visini - z-fighting).")]
    public float groundLift = 0.05f;
    public float roadLift = 0.1f;
    public float lineLift = 0.03f;

    float h00, h10, h01, h11, half;

    static readonly int[] QuadTris = { 0, 2, 1, 1, 2, 3 };

    // h00/h10/h01/h11 = visine SW/SE/NW/NE ugla pločice (svjetske Y koordinate).
    public void Build(float h00, float h10, float h01, float h11, float tileSize,
        bool north, bool east, bool south, bool west)
    {
        this.h00 = h00; this.h10 = h10; this.h01 = h01; this.h11 = h11;
        half = tileSize * 0.5f;

        BuildGround();

        int roadCount = (north ? 1 : 0) + (east ? 1 : 0) + (south ? 1 : 0) + (west ? 1 : 0);
        if (roadCount != 2) return;

        if (north && south) BuildStraight(alongZ: true);
        else if (east && west) BuildStraight(alongZ: false);
        else BuildCurve(north, east, south, west);
    }

    // Bilinearna visina terena na lokalnoj (x,z) unutar pločice - identična formula
    // kao TerrainGenerator.BilinearGridHeight svedena na jednu ćeliju heightGridSize == tileSize.
    float Height(float lx, float lz)
    {
        float fx = (lx + half) / (2f * half);
        float fz = (lz + half) / (2f * half);
        float hx0 = Mathf.Lerp(h00, h10, fx);
        float hx1 = Mathf.Lerp(h01, h11, fx);
        return Mathf.Lerp(hx0, hx1, fz);
    }

    Vector3 Lifted(float lx, float lz, float lift) => new Vector3(lx, Height(lx, lz) + lift, lz);

    void BuildGround()
    {
        var verts = new[]
        {
            Lifted(-half, -half, groundLift),
            Lifted(half, -half, groundLift),
            Lifted(-half, half, groundLift),
            Lifted(half, half, groundLift),
        };
        var go = CreatePiece("Ground", verts, QuadTris, groundMaterial);
        var collider = go.AddComponent<MeshCollider>();
        collider.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
    }

    void BuildStraight(bool alongZ)
    {
        float hw = roadWidth * 0.5f;
        float hl = lineWidth * 0.5f;

        Vector3[] roadVerts, lineVerts;
        if (alongZ)
        {
            roadVerts = new[]
            {
                Lifted(-hw, -half, roadLift), Lifted(hw, -half, roadLift),
                Lifted(-hw, half, roadLift), Lifted(hw, half, roadLift),
            };
            lineVerts = new[]
            {
                Lifted(-hl, -half, roadLift + lineLift), Lifted(hl, -half, roadLift + lineLift),
                Lifted(-hl, half, roadLift + lineLift), Lifted(hl, half, roadLift + lineLift),
            };
        }
        else
        {
            roadVerts = new[]
            {
                Lifted(-half, -hw, roadLift), Lifted(half, -hw, roadLift),
                Lifted(-half, hw, roadLift), Lifted(half, hw, roadLift),
            };
            lineVerts = new[]
            {
                Lifted(-half, -hl, roadLift + lineLift), Lifted(half, -hl, roadLift + lineLift),
                Lifted(-half, hl, roadLift + lineLift), Lifted(half, hl, roadLift + lineLift),
            };
        }

        CreatePiece("Road", roadVerts, QuadTris, roadMaterial);
        CreatePiece("CenterLine", lineVerts, QuadTris, lineMaterial);
    }

    // Zavoj = četvrtina kružnice oko onog ugla pločice koji dodiruje oba spojena ruba
    // (npr. sjever+istok -> luk oko SI ugla, od sredine sjevernog do sredine istočnog ruba).
    // Time se širina i centriranost luka na oba ruba točno poklapaju s ravnom cestom.
    void BuildCurve(bool north, bool east, bool south, bool west)
    {
        Vector3 center;
        float a0, a1;
        if (north && east) { center = new Vector3(half, 0, half); a0 = 180f; a1 = 270f; }
        else if (east && south) { center = new Vector3(half, 0, -half); a0 = 90f; a1 = 180f; }
        else if (south && west) { center = new Vector3(-half, 0, -half); a0 = 0f; a1 = 90f; }
        else { center = new Vector3(-half, 0, half); a0 = 270f; a1 = 360f; } // west && north

        BuildArc("Road", center, a0, a1, roadWidth * 0.5f, roadMaterial, roadLift);
        BuildArc("CenterLine", center, a0, a1, lineWidth * 0.5f, lineMaterial, roadLift + lineLift);
    }

    void BuildArc(string name, Vector3 center, float a0, float a1, float halfWidth, Material mat, float lift)
    {
        float inner = half - halfWidth;
        float outer = half + halfWidth;

        var verts = new List<Vector3>(curveSegments * 4);
        var tris = new List<int>(curveSegments * 6);

        for (int i = 0; i < curveSegments; i++)
        {
            float ang0 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (float)i / curveSegments);
            float ang1 = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, (float)(i + 1) / curveSegments);

            Vector3 dir0 = new Vector3(Mathf.Cos(ang0), 0f, Mathf.Sin(ang0));
            Vector3 dir1 = new Vector3(Mathf.Cos(ang1), 0f, Mathf.Sin(ang1));

            Vector3 pIn0 = center + dir0 * inner;
            Vector3 pOut0 = center + dir0 * outer;
            Vector3 pIn1 = center + dir1 * inner;
            Vector3 pOut1 = center + dir1 * outer;

            int b = verts.Count;
            verts.Add(Lifted(pIn0.x, pIn0.z, lift));
            verts.Add(Lifted(pOut0.x, pOut0.z, lift));
            verts.Add(Lifted(pIn1.x, pIn1.z, lift));
            verts.Add(Lifted(pOut1.x, pOut1.z, lift));

            tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
            tris.Add(b + 1); tris.Add(b + 2); tris.Add(b + 3);
        }

        CreatePiece(name, verts.ToArray(), tris.ToArray(), mat);
    }

    GameObject CreatePiece(string name, Vector3[] verts, int[] tris, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mat;

        return go;
    }
}
