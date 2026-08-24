using UnityEngine;

/*
    Kada zakačimo skriptu na objekt, Unity sam doda dvije komponente
    koje su nam nužne.

    MeshFilter je "spremnik" koji drži same podatke mesha (vrhove i trokute).
    MeshRenderer je onaj koji to zapravo iscrtava na ekran (s materijalom i bojom).

    Bez njih ništa se ne bi vidjelo.
*/
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class TerrainGenerator : MonoBehaviour
{
    public int xSize = 20;  // broj ćelija po širini
    public int zSize = 20;  // broj ćelija po dužini

    Mesh mesh;  // varijabla u koju spemamo naš mesh da mu možemo pristupiti
    Vector3[] vertices;
    int[] triangles;

    /*
        Ručni pomak koji mi kontroliramo.
        Kada to promijenimo, teren se pomiče ispod prozora.
        Ovaj offset ćemo kasnije postaviti na poziciju svakog chunka
        (npr. (20,0), (40,0)..) da se nastavljaju.

        Također offset je tipa Vector2, pa ima .x i .y. Ali taj .y kod nas
        predstavlja pomak po Z osi (dubini).
    */
    public Vector2 offset;

    [Tooltip("Sav WFC sadržaj (trava/cesta) sada počinje točno na Y=0 - ovaj teren je uvijek nevidljivo ispod njih, pa stoji malo NIŽE (umjesto da je trava dignuta iznad njega) da izbjegne z-fighting.")]
    public float y = -0.02f;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        Generate();
    }

    // Update is called once per frame
    void Update()
    {

    }

    public void Generate()
    {
        if(mesh == null)
        {
            mesh = new Mesh();  // novi prazni mesh
            GetComponent<MeshFilter>().mesh = mesh;     // dodijelimo mesh MeshFilter-u
        }

        CreateShape();
        UpdateMesh();  // pozivamo našu funkciju
    }

    // Ravna mreža (xSize + 1) x (zSize + 1) točaka na Y=0 - teren je samo podloga,
    // cijeli izgled svijeta (visina, oblik) dolazi isključivo iz WFC pločica.
    void CreateShape()
    {
        vertices = new Vector3[(xSize + 1) * (zSize + 1)];
        int i=0;

        for(int z=0; z<=zSize; z++)
        {
            for (int x=0; x<=xSize; x++)
            {
                vertices[i] = new Vector3(x, y, z);
                i++;
            }
        }

        // 2) TROKUTI - dva po svakoj ćeliji
        triangles = new int[xSize * zSize * 6];
        int vert = 0;
        int tris = 0;

        for(int z=0; z<xSize; z++)
        {
            for(int x=0; x<xSize; x++)
            {
                triangles[tris + 0] = vert + 0;
                triangles[tris + 1] = vert + xSize + 1;
                triangles[tris + 2] = vert + 1;
                triangles[tris + 3] = vert + 1;
                triangles[tris + 4] = vert + xSize + 1;
                triangles[tris + 5] = vert + xSize + 2;
                vert++;
                tris += 6;
            }
            vert++; // prekoči zadnji vrh reda da se ćelije ne omotaju
        }
    }

    void UpdateMesh()
    {
        mesh.Clear();
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
    }
}
