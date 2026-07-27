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
    public float noiseScale = 0.1f; // "zumiranost" noisea (manje = blaži brežuljci)
    public float heightMultiplier = 3f; // koliko su brežuljci visoki
    public float waterLevel = 1f;   // za kasnije ćemo korisiti da cesta izbjegava vodu
    Mesh mesh;  // varijabla u koju spemamo naš mesh da mu možemo pristupiti
    Vector3[] vertices;
    int[] triangles;

    public int seed = 0;    // promjena seeda = potpuno drugi teren
    /*
        Ručni pomak koji mi kontroliramo.
        Kada to promijenimo, teren se pomiče ispod prozora.
        Ovaj offset ćemo kasnije postaviti na poziciju svakog chunka
        (npr. (20,0), (40,0)..) da se nastavljaju.

        Također offset je tipa Vector2, pa ima .x i .y. Ali taj .y kod nas
        predstavlja pomak po Z osi (dubini).
    */
    public Vector2 offset;  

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

    void CreateShape()
    {
        // 1) VRHOVI, mreža (xSize + 1) x (zSize + 1) točaka
        vertices = new Vector3[(xSize + 1) * (zSize + 1)];
        int i=0;

        // Generira slučajne brojeve sa našim seed-om, isti seed daje isti teren.
        System.Random prng = new System.Random(seed);

        /*
            Iz generatora izvučemo veliki pomak.
            To je kao da kažemo da naš svijet počinje negdje daleko u polju,
            pa različiti seedovi daju posve različite krajolike.
        */
        float seedOffsetX = prng.Next(-100000, 100000);
        float seedOffsetZ = prng.Next(-100000, 100000);

        for(int z=0; z<=zSize; z++)
        {
            for (int x=0; x<=xSize; x++)
            {
                float sampleX = (x + offset.x + seedOffsetX) * noiseScale;
                float sampleZ = (z + offset.y + seedOffsetZ) * noiseScale;
                float y = Mathf.PerlinNoise(sampleX, sampleZ) * heightMultiplier;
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
