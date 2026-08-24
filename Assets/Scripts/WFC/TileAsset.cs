using UnityEngine;

[CreateAssetMenu(fileName = "TileAsset", menuName = "WFC/Tile Asset")]
public class TileAsset : ScriptableObject
{
    [Tooltip("Prefab pločice - mora imati TileData komponentu na root objektu.")]
    public TileData prefab;

    [Tooltip("Smije li se ova pločica rotirati za 90/180/270°. Isključi za simetrične ili nerotabilne pločice.")]
    public bool allowRotation = true;

    [Tooltip("Ako je uključeno, ova pločica se nikad ne smije naslanjati na DRUGU pločicu istog TileAsset-a (npr. kružni tok do kružnog toka) - socketi i dalje moraju odgovarati, ovo je dodatno ograničenje.")]
    public bool preventAdjacentSelf = false;
}
