using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Pauza u gameplayu: Esc / Start (Options) na kontroleru pauzira/nastavlja (Time.timeScale 0/1) i prikazuje panel.
// Gumbe poveži: Nastavi -> Resume, Glavni meni -> GoToMainMenu, Izlaz -> QuitGame.
// Gumb "Postavke" (podešavanje kontrolera) se doda sam ispod gumba Nastavi; B = natrag / nastavi.
public class PauseMenu : MonoBehaviour
{
    [Tooltip("Panel pauze - skriven dok se ne pritisne Esc.")]
    public GameObject panel;
    [Tooltip("Ime scene glavnog menija (mora biti u Build Settings).")]
    public string mainMenuSceneName = "MainMenu";

    bool paused;
    SettingsPanel settings;
    StatsPanel stats;
    GameObject[] pauseItems;

    void Start()
    {
        if (panel == null) return;
        var buttons = panel.GetComponentsInChildren<Button>(true);
        var before = SettingsPanel.FindByMethod(buttons, "GoToMainMenu") ?? SettingsPanel.FindByMethod(buttons, "QuitGame");
        if (before == null)
        {
            Debug.LogWarning("[Menu] U panelu pauze nema gumba Glavni meni/Izlaz - gumb Postavke nije dodan.");
            return;
        }
        var root = before.transform.parent;
        var settingsButton = SettingsPanel.InsertMenuButton(before, "Postavke", OpenSettings);
        SettingsPanel.InsertMenuButton(settingsButton, "Statistika", OpenStats);   // iznad Postavki

        // Gumbi pauze se skrivaju dok su otvorene postavke (naslov PAUZA i pozadina ostaju).
        var items = new System.Collections.Generic.List<GameObject>();
        foreach (Transform c in root)
            if (c.GetComponent<Button>() != null) items.Add(c.gameObject);
        pauseItems = items.ToArray();

        settings = SettingsPanel.Create(root, before, CloseSettings);
        stats = StatsPanel.Create(root, before, CloseSettings);
    }

    void Update()
    {
        if (ControllerSetup.IsRunning) return;

        // Update ide na nescaled vremenu, pa Esc radi i dok je pauza (timeScale 0).
        bool pause = DriverInput.PausePressed;             // Esc / Start
        bool back = paused && DriverInput.BackPressed;     // B / Backspace - samo u pauzi
        if (pause || back)
        {
            if (stats != null && stats.IsOpen) stats.Close();            // iz statistike natrag u pauzu
            else if (settings != null && settings.IsOpen) settings.Close();   // iz postavki natrag u pauzu
            else if (pause) SetPaused(!paused);
            else SetPaused(false);                                       // B u pauzi = nastavi
        }

        if (paused && panel != null && (settings == null || !settings.IsOpen) && (stats == null || !stats.IsOpen))
            GamepadUI.KeepSelection(panel.transform);
    }

    void SetPaused(bool value)
    {
        paused = value;
        if (!paused && settings != null && settings.IsOpen) settings.Close();
        if (!paused && stats != null && stats.IsOpen) stats.Close();
        if (panel != null) panel.SetActive(paused);
        Time.timeScale = paused ? 0f : 1f;
        if (ScenarioManager.Active != null) ScenarioManager.Active.OnPauseChanged(paused);   // dnevnik

        if (paused)
        {
            DriverInput.StopRumble();
            if (panel != null) GamepadUI.SelectFirst(panel.transform);
        }
        else
        {
            GamepadUI.ClearSelection();
        }
    }

    void OpenSettings()
    {
        foreach (var go in pauseItems) go.SetActive(false);
        settings.Open();
    }

    void OpenStats()
    {
        foreach (var go in pauseItems) go.SetActive(false);
        stats.Open();
    }

    void CloseSettings()
    {
        foreach (var go in pauseItems) go.SetActive(true);
        if (paused && panel != null) GamepadUI.SelectFirst(panel.transform);
    }

    public void Resume() => SetPaused(false);

    public void GoToMainMenu()
    {
        Time.timeScale = 1f; // vrati vrijeme prije prelaska (inače nova scena stoji)
        SceneManager.LoadScene(mainMenuSceneName);
    }

    public void QuitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }
}
