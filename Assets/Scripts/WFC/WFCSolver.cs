using System.Collections.Generic;
using UnityEngine;

// Čista rješavačka logika (bez Unity scene) - collapse + propagate nad beskonačnom Vector2Int mrežom.
// Ne radi backtracking: ako neka ćelija dođe do kontradikcije (prazna domena), odmah se prisilno
// kolabira na "fallback" (Tile_Grass) - jer trava ima "Trava" socket na sve 4 strane, pa je uvijek
// valjan (iako možda vizualno ne spaja cestu koja ju je tražila) izbor koji jamči da svaka ćelija
// dobije neki mesh. Bez ovoga bi kontradicirana ćelija ostala zauvijek prazna - rupa u tlu.
public class WFCSolver
{
    static readonly Direction[] AllDirections = { Direction.North, Direction.East, Direction.South, Direction.West };

    readonly List<TileVariant> allVariants;
    readonly TileVariant fallback;
    readonly System.Random rng;
    readonly Dictionary<Vector2Int, WFCCell> cells = new Dictionary<Vector2Int, WFCCell>();

    public WFCSolver(List<TileVariant> allVariants, int seed, TileVariant fallback)
    {
        this.allVariants = allVariants;
        this.fallback = fallback;
        rng = new System.Random(seed);
    }

    public WFCCell GetCell(Vector2Int coord) => cells.TryGetValue(coord, out var c) ? c : null;

    // Osigurava da ćelija postoji; nova ćelija se odmah suzi prema susjedima koji su već kolabirani.
    public WFCCell EnsureCell(Vector2Int coord)
    {
        if (cells.TryGetValue(coord, out var existing)) return existing;

        var cell = new WFCCell(coord, allVariants);
        cells[coord] = cell;

        foreach (var dir in AllDirections)
        {
            var neighborCoord = coord + SocketUtility.ToGridOffset(dir);
            if (!cells.TryGetValue(neighborCoord, out var neighbor) || !neighbor.Collapsed) continue;
            Socket required = neighbor.Result.Get(SocketUtility.Opposite(dir));
            var neighborAsset = neighbor.Result.asset;
            cell.domain.RemoveAll(v => v.Get(dir) != required || (neighborAsset.preventAdjacentSelf && v.asset == neighborAsset));
        }

        if (cell.domain.Count == 0)
        {
            Debug.LogWarning($"WFC kontradikcija na {coord} - vraćam se na travu.");
            cell.domain = new List<TileVariant> { fallback };
        }

        return cell;
    }

    // Prisilno postavlja ćeliju na točno određenu varijantu (npr. spawn point mora biti cesta).
    // Zaobilazi normalni collapse (ne provjerava je li varijanta uopće u trenutnoj domeni).
    public void ForceCollapse(Vector2Int coord, TileVariant variant)
    {
        var cell = EnsureCell(coord);
        cell.domain = new List<TileVariant> { variant };
        Propagate(coord);
    }

    // Kolabira ćeliju s najmanjom entropijom među danim koordinatama. Vraća false ako nema što kolabirati.
    public bool CollapseLowestEntropy(IEnumerable<Vector2Int> withinCoords)
    {
        WFCCell best = null;
        foreach (var coord in withinCoords)
        {
            var cell = EnsureCell(coord);
            if (cell.Collapsed || cell.Contradicted) continue;
            if (best == null || cell.Entropy < best.Entropy) best = cell;
        }

        if (best == null) return false;

        best.domain = new List<TileVariant> { WeightedPick(best.domain) };
        Propagate(best.coord);
        return true;
    }

    TileVariant WeightedPick(List<TileVariant> options)
    {
        float total = 0f;
        foreach (var o in options) total += Mathf.Max(0.0001f, o.Weight);

        double roll = rng.NextDouble() * total;
        double acc = 0;
        foreach (var o in options)
        {
            acc += Mathf.Max(0.0001f, o.Weight);
            if (roll <= acc) return o;
        }
        return options[options.Count - 1];
    }

    void Propagate(Vector2Int start)
    {
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var coord = queue.Dequeue();
            var cell = cells[coord];

            foreach (var dir in AllDirections)
            {
                var neighborCoord = coord + SocketUtility.ToGridOffset(dir);
                if (!cells.TryGetValue(neighborCoord, out var neighbor)) continue;
                if (neighbor.Collapsed) continue;

                var allowed = new HashSet<Socket>();
                var forbiddenAssets = new HashSet<TileAsset>();
                foreach (var variant in cell.domain)
                {
                    allowed.Add(variant.Get(dir));
                    if (variant.asset.preventAdjacentSelf) forbiddenAssets.Add(variant.asset);
                }

                Direction opposite = SocketUtility.Opposite(dir);
                int before = neighbor.domain.Count;
                neighbor.domain.RemoveAll(v => !allowed.Contains(v.Get(opposite)) || forbiddenAssets.Contains(v.asset));

                if (neighbor.domain.Count == 0)
                {
                    Debug.LogWarning($"WFC kontradikcija na {neighborCoord} - vraćam se na travu.");
                    neighbor.domain = new List<TileVariant> { fallback };
                }
                if (neighbor.domain.Count != before)
                    queue.Enqueue(neighborCoord);
            }
        }
    }
}
