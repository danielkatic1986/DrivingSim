using UnityEngine;
using UnityEngine.SceneManagement;

// Akcije glavnog menija. Poveži na gumbe: Vozi -> PlayGame, Izlaz -> QuitGame.
public class MainMenu : MonoBehaviour
{
    [Tooltip("Ime gameplay scene koja se učita na Vozi (mora biti u Build Settings).")]
    public string gameSceneName = "SampleScene";

    public void PlayGame()
    {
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
