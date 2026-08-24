using UnityEngine;

// Generira ravni travnati mesh pločice (Y = groundLift, konstantno) - teren više nema
// proceduralnu visinu (čisti WFC, bez Perlin šuma), pa trava ne treba pratiti nikakav
// oblik ispod sebe.
//
// Cesta/raskrižje/zavoj/itd. su kruti autorski prefabovi (vidi WFCTileGenerator.BuildTile) -
// ovo se koristi ISKLJUČIVO za travu, koja nema cestovnih rubova.
[RequireComponent(typeof(TileData))]
public class TileVisual : MonoBehaviour
{
    public Material groundMaterial;

    [Tooltip("Trava stoji na Y=0 (isto kao i sve ostale pločice - cesta je mrvicu iznad toga). Sam teren ispod je namjerno malo NIŽE od 0 (vidi TerrainGenerator.y), pa ne treba dizati travu da izbjegne z-fighting.")]
    public float groundLift = 0f;

    static readonly int[] QuadTris = { 0, 2, 1, 1, 2, 3 };

    public void Build(float tileSize)
    {
        float half = tileSize * 0.5f;

        var verts = new[]
        {
            new Vector3(-half, groundLift, -half),
            new Vector3(half, groundLift, -half),
            new Vector3(-half, groundLift, half),
            new Vector3(half, groundLift, half),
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
