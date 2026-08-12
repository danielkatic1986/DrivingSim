using UnityEngine;
using System.Collections.Generic;

public class ChunkManager : MonoBehaviour
{
    public TerrainGenerator chunkPrefab;    // ovdje ide TerrainChunk prefab
    public Transform viewer;    // koha pratimo (kamera, auto)
    public int chunkSize = 20;  // MORA biti isto kao xSize i zSize
    public int viewDistance = 2;    // Koliko chunkova oko igrača

    [Tooltip("Opcionalno - ako je postavljen, pločice unutar chunka se odluče (i spawnaju) čim se chunk stvori, umjesto da čekaju WFCTileGenerator-ov vlastiti frontier. chunkSize mora biti cjelobrojni višekratnik tileSize.")]
    public WFCTileGenerator wfcGenerator;

    // popis koordinata koje smo već napravili, ključ je koordinata, vrijednost chunk
    // služi da ne stvaramo isti chunk dvaput
    Dictionary<Vector2Int, TerrainGenerator> chunks = new Dictionary<Vector2Int, TerrainGenerator>();

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        // u kojem je chunku igrač?
        // Pretvara metre u koordinatu chunka (npr x=45, chunkSize=20 -> chunk 2).
        int currentX = Mathf.FloorToInt(viewer.position.x / chunkSize);
        int currentZ = Mathf.FloorToInt(viewer.position.z / chunkSize);
        Vector2Int center = new Vector2Int(currentX, currentZ);

        // 1) UČITAVAMO chunkove u radijusu oko igrača
        for (int z = -viewDistance; z <= viewDistance; z++)
        {
            for(int x = -viewDistance; x <= viewDistance; x++)
            {
                Vector2Int coord = new Vector2Int(currentX + x, currentZ + z);
                if(!chunks.ContainsKey(coord))
                    CreateChunk(coord);
            }
        }

        // 2) IZBACUJEMO chunkove koji su predaleko
        List<Vector2Int> toRemove = new List<Vector2Int>();

        foreach(var pair in chunks)
        {
            Vector2Int coord = pair.Key;
            int distX = Mathf.Abs(coord.x - center.x);
            int distZ = Mathf.Abs(coord.y - center.y);
            if(distX > viewDistance || distZ > viewDistance)
                toRemove.Add(coord);
        }

        foreach(Vector2Int coord in toRemove)
        {
            Destroy(chunks[coord].gameObject);
            chunks.Remove(coord);
        }
    }

    /*
        Stvaramo chunk.
        worldPos = koordinata x veličina (gdje u svijetu stoji)
        spawnamo prefab
        postavimo offset
        i pozovemo Generate()
    */
    void CreateChunk(Vector2Int coord)
    {
        Vector3 worldPos = new Vector3(coord.x * chunkSize, 0f, coord.y * chunkSize);

        if (wfcGenerator != null)
        {
            int tilesPerSide = Mathf.RoundToInt(chunkSize / wfcGenerator.tileSize);
            Vector2Int tileMin = new Vector2Int(
                Mathf.FloorToInt(worldPos.x / wfcGenerator.tileSize),
                Mathf.FloorToInt(worldPos.z / wfcGenerator.tileSize));
            Vector2Int tileMax = tileMin + new Vector2Int(tilesPerSide - 1, tilesPerSide - 1);
            wfcGenerator.ResolveArea(tileMin, tileMax);
        }

        TerrainGenerator chunk = Instantiate(chunkPrefab, worldPos, Quaternion.identity, transform);
        chunk.xSize = chunkSize;
        chunk.zSize = chunkSize;
        chunk.offset = new Vector2(coord.x * chunkSize, coord.y * chunkSize);
        chunk.Generate();
        chunks.Add(coord, chunk);
    }
}
