using UnityEngine;

[CreateAssetMenu(fileName = "TileAsset", menuName = "WFC/Tile Asset")]
public class TileAsset : ScriptableObject
{
    [Tooltip("Prefab pločice - mora imati TileData komponentu na root objektu.")]
    public TileData prefab;

    [Tooltip("Smije li se ova pločica rotirati za 90/180/270°. Isključi za simetrične ili nerotabilne pločice.")]
    public bool allowRotation = true;
}
