using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Pauza u gameplayu: Esc pauzira/nastavlja (Time.timeScale 0/1) i prikazuje panel.
// Gumbe poveži: Nastavi -> Resume, Glavni meni -> GoToMainMenu, Izlaz -> QuitGame.
public class PauseMenu : MonoBehaviour
{
    [Tooltip("Panel pauze - skriven dok se ne pritisne Esc.")]
    public GameObject panel;
    [Tooltip("Ime scene glavnog menija (mora biti u Build Settings).")]
    public string mainMenuSceneName = "MainMenu";

    bool paused;

    void Update()
    {
        // Update ide na nescaled vremenu, pa Esc radi i dok je pauza (timeScale 0).
        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame)
            SetPaused(!paused);
    }

    void SetPaused(bool value)
    {
        paused = value;
        if (panel != null) panel.SetActive(paused);
        Time.timeScale = paused ? 0f : 1f;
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
