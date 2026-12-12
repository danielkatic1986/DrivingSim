using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Akcije glavnog menija. Poveži na gumbe: Vozi -> PlayGame, Izlaz -> QuitGame.
// Gumb "Postavke" (podešavanje kontrolera) se doda sam iznad gumba Izlaz; svi gumbi
// dobiju isti izgled (MenuStyle) i jednak razmak.
public class MainMenu : MonoBehaviour
{
    [Tooltip("Ime gameplay scene koja se učita na Vozi (mora biti u Build Settings).")]
    public string gameSceneName = "SampleScene";

    SettingsPanel settings;
    ScenarioPanel scenarios;
    Button[] menuButtons;

    void Start()
    {
        var quit = SettingsPanel.FindByMethod(
            FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None), "QuitGame");
        if (quit != null)
        {
            var root = quit.transform.parent;
            SettingsPanel.InsertMenuButton(quit, "Postavke", OpenSettings);
            menuButtons = DirectButtons(root);
            settings = SettingsPanel.Create(root, quit, CloseSettings);
            scenarios = ScenarioPanel.Create(root, quit, StartSelectedScenario, CloseSettings);
        }
        else Debug.LogWarning("[Menu] Nema gumba povezanog na QuitGame - gumb Postavke nije dodan.");

        // Kontroler: odaberi prvi gumb da se izbornik može voziti d-padom/stickom + A.
        GamepadUI.SelectFirst();
    }

    void Update()
    {
        if (ControllerSetup.IsRunning) return;
        if (scenarios != null && scenarios.IsOpen)
        {
            // Backspace dok se upisuje oznaka ispitanika briše slovo, ne vraća natrag.
            if (DriverInput.PausePressed || (DriverInput.BackPressed && !scenarios.IsTyping)) scenarios.Back();
            return;                                           // panel sam vodi odabir
        }
        if (settings != null && settings.IsOpen)
        {
            bool pause = DriverInput.PausePressed;            // Esc / Start
            bool back = DriverInput.BackPressed;              // B / Backspace
            if (pause || back) settings.Close();
            return;                                           // panel sam vodi odabir
        }
        GamepadUI.KeepSelection();
    }

    void OpenSettings()
    {
        foreach (var b in menuButtons) b.gameObject.SetActive(false);
        settings.Open();
    }

    void CloseSettings()
    {
        foreach (var b in menuButtons) b.gameObject.SetActive(true);
        GamepadUI.SelectFirst();
    }

    static Button[] DirectButtons(Transform root)
    {
        var list = new System.Collections.Generic.List<Button>();
        foreach (Transform c in root)
        {
            var b = c.GetComponent<Button>();
            if (b != null) list.Add(b);
        }
        return list.ToArray();
    }

    // Vozi: prvo odabir scenarija (trening / zahtjevni / monotoni), pa učitavanje vožnje.
    public void PlayGame()
    {
        if (scenarios == null || menuButtons == null) { StartSelectedScenario(); return; }
        foreach (var b in menuButtons) b.gameObject.SetActive(false);
        scenarios.Open();
    }

    void StartSelectedScenario()
    {
        Debug.Log($"[Menu] scenarij: {ScenarioCatalog.Current.name}");
        SceneManager.LoadScene(gameSceneName);
    }

    public void QuitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false; // Quit ne radi u Editoru
#endif
    }
}
