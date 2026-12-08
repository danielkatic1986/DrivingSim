using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

// F12 = snimka zaslona (PNG, s cijelim sučeljem) u bilo kojoj sceni.
// Editor: <projekt>/Screenshots/, build: <persistentDataPath>/Screenshots/.
// Ime: snimka_GGGGMMDD_HHMMSS[_scenarij_MM-SS].png (vrijeme vožnje ako vožnja traje).
// Tijekom vožnje se upisuje i u dnevnik (snimka_zaslona) - lakše uparivanje s podacima.
public class ScreenshotKey : MonoBehaviour
{
    string message;
    float messageUntil;
    int messageFromFrame;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (FindAnyObjectByType<ScreenshotKey>() != null) return;
        var go = new GameObject("ScreenshotKey");
        DontDestroyOnLoad(go);
        go.AddComponent<ScreenshotKey>();
    }

    public static string Directory
    {
        get
        {
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots"));
#else
            return Path.Combine(Application.persistentDataPath, "Screenshots");
#endif
        }
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null || !kb.f12Key.wasPressedThisFrame) return;

        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            string name = $"snimka_{System.DateTime.Now:yyyyMMdd_HHmmss}";
            var sm = ScenarioManager.Active;
            if (sm != null && sm.Current == ScenarioManager.State.Driving)
            {
                int s = Mathf.FloorToInt(sm.ElapsedSeconds);
                string id = sm.Definition != null ? sm.Definition.id : "voznja";
                name += $"_{id}_{s / 60:00}-{s % 60:00}";
            }
            string path = Path.Combine(Directory, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            if (sm != null && sm.Current == ScenarioManager.State.Driving)
                SessionLog.Event("snimka_zaslona", 0f, sm.CurrentLimit, sm.DistanceMeters, Path.GetFileName(path));
            Debug.Log("[Snimka] " + path);
            message = "Snimka spremljena: " + name + ".png";
        }
        catch (System.Exception e)
        {
            message = "Snimka nije spremljena: " + e.Message;
        }
        messageUntil = Time.unscaledTime + 2.5f;
        messageFromFrame = Time.frameCount + 2;   // snimka nastaje na kraju ovog framea
    }

    // Kratka poruka u kutu (nakon snimanja, pa se ne vidi na samoj snimci).
    void OnGUI()
    {
        if (Time.frameCount < messageFromFrame || Time.unscaledTime > messageUntil || string.IsNullOrEmpty(message)) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(14, Screen.height / 50) };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(16f, Screen.height - style.fontSize * 2.5f, Screen.width - 32f, style.fontSize * 2f), message, style);
    }
}
