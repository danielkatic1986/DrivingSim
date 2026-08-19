using UnityEngine;

// Proceduralno generira travnati mesh pločice. Visina SVAKOG vrha računa se bilinearno iz
// ista 4 ugla pločice koje koristi i TerrainGenerator (isti coord*tileSize == coord*heightGridSize
// kutovi) - pa je svaki rub pločice matematički identična funkcija onome što susjedna
// pločica (i teren ispod) računa za taj isti rub, bez obzira na to koliko je teren
// unutar pločice zakrivljen.
//
// Cesta/raskrižje/zavoj/itd. su danas kruti autorski prefabovi (vidi WFCTileGenerator.BuildTile) -
// ovo se koristi ISKLJUČIVO za travu, koja nema cestovnih rubova.
[RequireComponent(typeof(TileData))]
public class TileVisual : MonoBehaviour
{
    public Material groundMaterial;

    [Tooltip("Diže WFC travu iznad stvarnog terrain mesha ispod (koji koristi identičnu bilinearnu formulu, pa bi bez ovoga ležali na potpuno istoj visini - z-fighting).")]
    public float groundLift = 0.05f;

    static readonly int[] QuadTris = { 0, 2, 1, 1, 2, 3 };

    // h00/h10/h01/h11 = visine SW/SE/NW/NE ugla pločice (svjetske Y koordinate).
    public void Build(float h00, float h10, float h01, float h11, float tileSize)
    {
        float half = tileSize * 0.5f;

        Vector3 Lifted(float lx, float lz)
        {
            float fx = (lx + half) / (2f * half);
            float fz = (lz + half) / (2f * half);
            float hx0 = Mathf.Lerp(h00, h10, fx);
            float hx1 = Mathf.Lerp(h01, h11, fx);
            return new Vector3(lx, Mathf.Lerp(hx0, hx1, fz) + groundLift, lz);
        }

        var verts = new[]
        {
            Lifted(-half, -half),
            Lifted(half, -half),
            Lifted(-half, half),
            Lifted(half, half),
        };

        var go = new GameObject("Ground");
        go.transform.SetParent(transform, false);

        var mesh = new Mesh { name = "Ground" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(QuadTris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = groundMaterial;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
    }
}
