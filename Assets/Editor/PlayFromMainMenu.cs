using UnityEditor;
using UnityEditor.SceneManagement;

// Play u Editoru uvijek kreće od prve scene u Build Settings (glavni izbornik),
// bez obzira na to koja je scena otvorena za uređivanje.
// Isključuje se / uključuje u izborniku: DrivingSim > Play kreće od glavnog izbornika.
[InitializeOnLoad]
static class PlayFromMainMenu
{
    const string PrefKey = "DrivingSim.PlayFromMainMenu";
    const string MenuPath = "DrivingSim/Play kreće od glavnog izbornika";

    static PlayFromMainMenu()
    {
        EditorApplication.delayCall += Apply;
    }

    static bool Enabled
    {
        get => EditorPrefs.GetBool(PrefKey, true);
        set => EditorPrefs.SetBool(PrefKey, value);
    }

    [MenuItem(MenuPath)]
    static void Toggle()
    {
        Enabled = !Enabled;
        Apply();
    }

    [MenuItem(MenuPath, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, Enabled);
        return true;
    }

    static void Apply()
    {
        SceneAsset start = null;
        if (Enabled)
        {
            foreach (var s in EditorBuildSettings.scenes)
            {
                if (!s.enabled) continue;
                start = AssetDatabase.LoadAssetAtPath<SceneAsset>(s.path);
                break;
            }
        }
        EditorSceneManager.playModeStartScene = start;
    }
}
