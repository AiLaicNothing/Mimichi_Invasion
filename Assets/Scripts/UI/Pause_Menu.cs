using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Esc toggles the pause panel. Pausing freezes time (Time.timeScale = 0), pauses audio
/// and frees the cursor. Player scripts check Pause_Menu.IsPaused to ignore input.
/// Put this on an always-active object (e.g. the Canvas), NOT on the panel it hides.
/// </summary>
public class Pause_Menu : MonoBehaviour
{
    public static bool IsPaused { get; private set; }

    [SerializeField] private GameObject pausePanel;
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button quitButton;

    [Tooltip("Scene loaded by the Quit button. Must be in Build Profiles > Scene List.")]
    [SerializeField] private string menuSceneName = "MainMenu";

    private Player_InputsReciver inputs;

    private void Awake()
    {
        if (resumeButton != null) resumeButton.onClick.AddListener(Resume);
        if (quitButton != null) quitButton.onClick.AddListener(QuitToMenu);

        SetPaused(false);
    }

    private void Update()
    {
        if (inputs == null)
        {
            Player_Network local = Player_Network.Local;
            if (local != null) inputs = local.GetComponent<Player_InputsReciver>();
            if (inputs == null) return;
        }

        // The game over screen takes over. (While spectating you can still pause to quit.)
        if (Death_UI.IsShowing) return;

        if (inputs.hasPaused) SetPaused(!IsPaused);
    }

    public void Pause() => SetPaused(true);
    public void Resume() => SetPaused(false);

    public void QuitToMenu()
    {
        SetPaused(false); // never carry timeScale = 0 into the next scene
        Cursor.lockState = CursorLockMode.None;
        Match_Flow.QuitToMenu(menuSceneName); // multiplayer: leaves the session first
    }

    private void SetPaused(bool paused)
    {
        IsPaused = paused;

        if (pausePanel != null) pausePanel.SetActive(paused);

        // Can't freeze time in multiplayer: the match goes on for the others.
        bool freeze = paused && !Match_Flow.IsOnline;
        Time.timeScale = freeze ? 0f : 1f;
        AudioListener.pause = freeze;

        Cursor.visible = true;
        Cursor.lockState = paused ? CursorLockMode.None : CursorLockMode.Confined;
    }

    private void OnDestroy()
    {
        // Scene unloaded while paused: restore global state.
        if (IsPaused)
        {
            IsPaused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
        }
    }
}
