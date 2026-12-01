using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;

public class Main_Menu : MonoBehaviour
{
    [Header("Scenes")]
    [Tooltip("Must be in Build Profiles > Scene List.")]
    [SerializeField] private string gameSceneName = "Game_World";

    [Header("Panels")]
    [SerializeField] private GameObject mainPanel;
    [SerializeField] private GameObject multiplayerPanel;
    [SerializeField] private GameObject hostPanel;
    [SerializeField] private GameObject joinPanel;
    [SerializeField] private GameObject lobbyPanel;
    [SerializeField] private GameObject optionsPanel;
    [FormerlySerializedAs("leaderboardPanel")]
    [SerializeField] private GameObject scoreboardPanel;

    [Header("Main Buttons")]
    [FormerlySerializedAs("playButton")]
    [SerializeField] private Button singleplayerButton;
    [SerializeField] private Button multiplayerButton;
    [FormerlySerializedAs("leaderboardButton")]
    [SerializeField] private Button scoreboardButton;
    [SerializeField] private Button optionsButton;
    [SerializeField] private Button quitButton;

    [Header("Multiplayer Panel")]
    [SerializeField] private Button hostButton;
    [SerializeField] private Button joinButton;
    [SerializeField] private Button multiplayerReturnButton;
    [Tooltip("Optional: the name other players see in the lobby.")]
    [SerializeField] private TMP_InputField playerNameInput;
    [Tooltip("Optional: shows messages like 'The host closed the match'.")]
    [SerializeField] private TextMeshProUGUI multiplayerMessageText;

    [Header("Back Buttons")]
    [SerializeField] private Button optionsBackButton;
    [FormerlySerializedAs("leaderboardBackButton")]
    [SerializeField] private Button scoreboardBackButton;

    [Header("Audio")]
    [Tooltip("Same mixer as Options_Menu (optional).")]
    [SerializeField] private AudioMixer audioMixer;

    private void Awake()
    {
        // Coming back from the game: make sure nothing stays paused/hidden.
        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        Bind(singleplayerButton, PlaySingleplayer);
        Bind(multiplayerButton, ShowMultiplayer);
        Bind(scoreboardButton, () => ShowPanel(scoreboardPanel));
        Bind(optionsButton, () => ShowPanel(optionsPanel));
        Bind(quitButton, Quit);

        Bind(hostButton, ShowHost);
        Bind(joinButton, ShowJoin);
        Bind(multiplayerReturnButton, ShowMain);

        Bind(optionsBackButton, ShowMain);
        Bind(scoreboardBackButton, ShowMain);

        if (playerNameInput != null)
        {
            playerNameInput.characterLimit = 16;
            playerNameInput.onEndEdit.AddListener(SavePlayerName);
        }
    }

    private static void Bind(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null) button.onClick.AddListener(action);
    }

    private async void Start()
    {
        Game_Settings.ApplySaved(audioMixer);
        ShowMain();

        // Back in the menu after a multiplayer match: drop the old session.
        if (Session_Manager.Instance != null && Session_Manager.Instance.ActiveSession != null)
            await Session_Manager.Instance.LeaveSessionAsync();
    }

    // ------------------------------------------------------------------ navigation

    public void ShowMain() => ShowPanel(mainPanel);
    public void ShowHost() => ShowPanel(hostPanel);
    public void ShowJoin() => ShowPanel(joinPanel);
    public void ShowLobby() => ShowPanel(lobbyPanel);

    public void ShowMultiplayer() => ShowMultiplayer(null);

    /// <param name="message">Optional message shown on the multiplayer panel.</param>
    public void ShowMultiplayer(string message)
    {
        ShowPanel(multiplayerPanel);

        if (playerNameInput != null && Session_Manager.Instance != null)
            playerNameInput.SetTextWithoutNotify(Session_Manager.Instance.PlayerName);

        if (multiplayerMessageText != null)
            multiplayerMessageText.text = message ?? string.Empty;

        if (Session_Manager.Instance == null)
        {
            Debug.LogError("Main_Menu: no Session_Manager in the scene (add it next to the NetworkManager).");
            if (multiplayerMessageText != null) multiplayerMessageText.text = "Multiplayer is not set up.";
        }
    }

    private void ShowPanel(GameObject panel)
    {
        SetActive(mainPanel, panel);
        SetActive(multiplayerPanel, panel);
        SetActive(hostPanel, panel);
        SetActive(joinPanel, panel);
        SetActive(lobbyPanel, panel);
        SetActive(optionsPanel, panel);
        SetActive(scoreboardPanel, panel);
    }

    private static void SetActive(GameObject p, GameObject shown)
    {
        if (p != null) p.SetActive(p == shown);
    }

    // ------------------------------------------------------------------ actions

    private void SavePlayerName(string value)
    {
        if (Session_Manager.Instance == null) return;
        Session_Manager.Instance.PlayerName = value;
        playerNameInput.SetTextWithoutNotify(Session_Manager.Instance.PlayerName);
    }

    public void PlaySingleplayer()
    {
        SceneManager.LoadScene(gameSceneName);
    }

    public void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
