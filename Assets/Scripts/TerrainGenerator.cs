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
    public float noiseScale = 0.015f; // "zumiranost" noisea (manje = blaži brežuljci, prevelik uz tileSize=10 razdvaja susjedne pločice)
    public float heightMultiplier = 3f; // koliko su brežuljci visoki
    public float waterLevel = 1f;   // za kasnije ćemo korisiti da cesta izbjegava vodu

    [Tooltip("Razmak rijetke mreže kutova (u svjetskim jedinicama) s koje se bilinearno interpolira visina terena. MORA biti jednak WFCTileGenerator.tileSize - tako i teren i pločice čitaju iste kutne visine pa se rubovi uvijek poklapaju, čak i kad je pločica nagnuta.")]
    public float heightGridSize = 10f;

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
        // Manji raspon (±1000, ne ±100000) - Mathf.PerlinNoise gubi preciznost i zna vratiti divlje
        // vrijednosti (mini "planine") kad su ulazne koordinate prevelike, a ovo je i dalje dovoljno
        // da različiti seedovi daju vidljivo drugačiji krajolik.
        float seedOffsetX = prng.Next(-1000, 1000);
        float seedOffsetZ = prng.Next(-1000, 1000);

        for(int z=0; z<=zSize; z++)
        {
            for (int x=0; x<=xSize; x++)
            {
                float worldX = x + offset.x;
                float worldZ = z + offset.y;
                float y = BilinearGridHeight(worldX, worldZ, seedOffsetX, seedOffsetZ);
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

    // Visina terena je bilinearna interpolacija PerlinNoise-a uzorkovanog SAMO na kutovima rijetke
    // mreže (razmak heightGridSize). Budući da dvije susjedne ćelije dijele iste kutne vrijednosti,
    // teren (i svaka pločica koja koristi istu mrežu) uvijek je point na dijeljenom rubu - nema šavova.
    float BilinearGridHeight(float worldX, float worldZ, float seedOffsetX, float seedOffsetZ)
    {
        int cx = Mathf.FloorToInt(worldX / heightGridSize);
        int cz = Mathf.FloorToInt(worldZ / heightGridSize);
        float fx = (worldX / heightGridSize) - cx;
        float fz = (worldZ / heightGridSize) - cz;

        float h00 = CornerHeight(cx, cz, seedOffsetX, seedOffsetZ);
        float h10 = CornerHeight(cx + 1, cz, seedOffsetX, seedOffsetZ);
        float h01 = CornerHeight(cx, cz + 1, seedOffsetX, seedOffsetZ);
        float h11 = CornerHeight(cx + 1, cz + 1, seedOffsetX, seedOffsetZ);

        float hx0 = Mathf.Lerp(h00, h10, fx);
        float hx1 = Mathf.Lerp(h01, h11, fx);
        return Mathf.Lerp(hx0, hx1, fz);
    }

    float CornerHeight(int cx, int cz, float seedOffsetX, float seedOffsetZ)
    {
        float sampleX = (cx * heightGridSize + seedOffsetX) * noiseScale;
        float sampleZ = (cz * heightGridSize + seedOffsetZ) * noiseScale;
        return Mathf.PerlinNoise(sampleX, sampleZ) * heightMultiplier;
    }

    void UpdateMesh()
    {
        mesh.Clear();
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
    }

    // Ista formula kao u CreateShape() - koristi WFCTileGenerator da pločicu postavi
    // na visinu terena na toj poziciji, bez potrebe za instanciranim meshom.
    public static float SampleHeight(float worldX, float worldZ, int seed, float noiseScale, float heightMultiplier)
    {
        System.Random prng = new System.Random(seed);
        // Manji raspon (±1000, ne ±100000) - Mathf.PerlinNoise gubi preciznost i zna vratiti divlje
        // vrijednosti (mini "planine") kad su ulazne koordinate prevelike, a ovo je i dalje dovoljno
        // da različiti seedovi daju vidljivo drugačiji krajolik.
        float seedOffsetX = prng.Next(-1000, 1000);
        float seedOffsetZ = prng.Next(-1000, 1000);
        float sampleX = (worldX + seedOffsetX) * noiseScale;
        float sampleZ = (worldZ + seedOffsetZ) * noiseScale;
        return Mathf.PerlinNoise(sampleX, sampleZ) * heightMultiplier;
    }
}
