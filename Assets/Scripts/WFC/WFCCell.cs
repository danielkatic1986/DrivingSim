using System.Collections.Generic;
using UnityEngine;

// Jedna ćelija WFC mreže - drži preostale moguće varijante (domenu) za tu poziciju.
public class WFCCell
{
    public readonly Vector2Int coord;
    public List<TileVariant> domain;

    public WFCCell(Vector2Int coord, List<TileVariant> initialDomain)
    {
        this.coord = coord;
        domain = new List<TileVariant>(initialDomain);
    }

    public bool Collapsed => domain.Count == 1;
    public bool Contradicted => domain.Count == 0;
    public int Entropy => domain.Count;
    public TileVariant Result => domain[0];
}
