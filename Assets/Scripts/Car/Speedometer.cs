using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Brzinomjer: čita CarController.SpeedKmh i ispisuje "123 km/h" na ekran (HUD).
// Sam stvara overlay Canvas + tekst - dovoljno je dodati komponentu na auto.
// Kasnije se može zamijeniti kazaljkom na instrumentnoj ploči.
public class Speedometer : MonoBehaviour
{
    [Tooltip("Auto s fizikom. Ako prazno, traži na roditelju.")]
    public CarController car;
    [Tooltip("Veličina fonta.")]
    public float fontSize = 46f;
    [Tooltip("Boja teksta.")]
    public Color color = Color.white;
    [Tooltip("Odmak od donjeg-desnog kuta (px).")]
    public Vector2 margin = new Vector2(40f, 30f);

    TMP_Text label;
    GameObject canvasGo;
    int lastSpeed = -1;

    void Start()
    {
        if (car == null) car = GetComponentInParent<CarController>();
        if (car == null)
            Debug.LogWarning("Speedometer: nema CarController reference.");
        BuildUI();
    }

    void BuildUI()
    {
        canvasGo = new GameObject("SpeedometerCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        canvasGo.AddComponent<GraphicRaycaster>();

        var textGo = new GameObject("SpeedText");
        textGo.transform.SetParent(canvasGo.transform, false);
        label = textGo.AddComponent<TextMeshProUGUI>();
        label.fontSize = fontSize;
        label.color = color;
        label.alignment = TextAlignmentOptions.BottomRight;
        label.enableWordWrapping = false;

        var rt = label.rectTransform;
        rt.anchorMin = new Vector2(1f, 0f);  // donji-desni kut
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-margin.x, margin.y);
        rt.sizeDelta = new Vector2(400f, 120f);
    }

    void Update()
    {
        if (car == null || label == null) return;
        int speed = Mathf.RoundToInt(car.SpeedKmh);
        if (speed == lastSpeed) return;   // izbjegni per-frame string alokaciju
        lastSpeed = speed;
        label.text = speed + " km/h";
    }

    // Canvas je na scene rootu (neovisan o autu) - počisti ga sa sobom.
    void OnDestroy()
    {
        if (canvasGo != null) Destroy(canvasGo);
    }
}
