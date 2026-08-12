using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "TileSet", menuName = "WFC/Tile Set")]
public class TileSet : ScriptableObject
{
    public List<TileAsset> tiles = new List<TileAsset>();
}
