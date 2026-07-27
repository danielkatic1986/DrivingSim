using UnityEngine;

// Oznake rubova (socketi). Zasad dvije; nove se lako dodaju u ovaj popis.
public enum Socket
{
    Trava,
    Cesta
}

// Kategorije — za uključivanje/isključivanje u postavkama igre.
public enum TileCategory
{
    Nature,
    Road,
    Intersection,
    Building,
    Decoration
}

public class TileData : MonoBehaviour
{
    [Header("Socketi (rubovi)")]
    public Socket north = Socket.Trava;   // +Z (naprijed)
    public Socket east  = Socket.Trava;   // +X (desno)
    public Socket south = Socket.Trava;   // -Z (natrag)
    public Socket west  = Socket.Trava;   // -X (lijevo)

    [Header("Klasifikacija")]
    public TileCategory category = TileCategory.Nature;

    [Tooltip("Koliko često se pločica pojavljuje. 1 = normalno, manje = rjeđe, više = češće.")]
    public float weight = 1f;
}
