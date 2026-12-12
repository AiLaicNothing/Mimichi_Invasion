using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Host_Panel : MonoBehaviour
{
    [SerializeField] private Main_Menu menu;

    [Header("Max Players")]
    [Tooltip("Whole Numbers is set automatically, range 2..4.")]
    [SerializeField] private Slider maxPlayersSlider;
    [SerializeField] private TextMeshProUGUI maxPlayersText;
    [SerializeField] private string maxPlayersFormat = "Max players: {0}";

    [Header("Match")]
    [SerializeField] private TMP_InputField matchNameInput;

    [Header("Password")]
    [SerializeField] private Toggle passwordToggle;
    [SerializeField] private TMP_InputField passwordInput;

    [Header("Buttons")]
    [SerializeField] private Button createButton;
    [SerializeField] private Button returnButton;

    [Header("Feedback")]
    [SerializeField] private TextMeshProUGUI statusText;

    private bool busy;

    private void Awake()
    {
        if (maxPlayersSlider != null)
        {
            maxPlayersSlider.wholeNumbers = true;
            maxPlayersSlider.minValue = Session_Manager.MinPlayers;
            maxPlayersSlider.maxValue = Session_Manager.MaxPlayersLimit;
            maxPlayersSlider.value = Session_Manager.MaxPlayersLimit;
            maxPlayersSlider.onValueChanged.AddListener(_ => RefreshMaxPlayersText());
        }

        if (matchNameInput != null) matchNameInput.characterLimit = 24;

        if (passwordInput != null)
        {
            passwordInput.characterLimit = Session_Manager.MaxPasswordLength;
            passwordInput.contentType = TMP_InputField.ContentType.Password;
        }

        if (passwordToggle != null) passwordToggle.onValueChanged.AddListener(OnPasswordToggled);
        if (createButton != null) createButton.onClick.AddListener(Create);
        if (returnButton != null) returnButton.onClick.AddListener(() => menu.ShowMultiplayer());
    }

    private void OnEnable()
    {
        // Fresh form every time the panel opens.
        if (matchNameInput != null && Session_Manager.Instance != null)
            matchNameInput.text = Loc.Format("host.default_name", "{0}'s match", Session_Manager.Instance.PlayerName);
        if (passwordToggle != null) passwordToggle.isOn = false;
        if (passwordInput != null) passwordInput.text = string.Empty;

        OnPasswordToggled(passwordToggle != null && passwordToggle.isOn);
        RefreshMaxPlayersText();
        SetStatus(string.Empty);
        SetBusy(false);
    }

    private void OnPasswordToggled(bool on)
    {
        // Text field only usable when the password option is active.
        if (passwordInput != null)
        {
            passwordInput.interactable = on;
            if (!on) passwordInput.text = string.Empty;
        }
    }

    private void RefreshMaxPlayersText()
    {
        if (maxPlayersText != null) maxPlayersText.text = Loc.Format("host.max_players", maxPlayersFormat, MaxPlayers);
    }

    private int MaxPlayers => maxPlayersSlider != null
        ? Mathf.RoundToInt(maxPlayersSlider.value)
        : Session_Manager.MaxPlayersLimit;

    private async void Create()
    {
        if (busy || Session_Manager.Instance == null) return;

        string matchName = matchNameInput != null ? matchNameInput.text.Trim() : string.Empty;
        if (string.IsNullOrEmpty(matchName))
        {
            SetStatus(Loc.Get("host.need_name", "Write a name for the match."));
            return;
        }

        bool usePassword = passwordToggle != null && passwordToggle.isOn;
        string password = usePassword && passwordInput != null ? passwordInput.text : null;
        if (usePassword && (password == null ||
                            password.Length < Session_Manager.MinPasswordLength ||
                            password.Length > Session_Manager.MaxPasswordLength))
        {
            SetStatus(Loc.Format("host.password_length", "Password must be {0}-{1} characters.", Session_Manager.MinPasswordLength, Session_Manager.MaxPasswordLength));
            return;
        }

        SetBusy(true);
        SetStatus(Loc.Get("host.creating", "Creating match..."));

        try
        {
            await Session_Manager.Instance.CreateSessionAsync(matchName, MaxPlayers, password);
            menu.ShowLobby();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetStatus(Loc.Get("host.create_error", "Could not create the match. Check your connection and try again."));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        if (createButton != null) createButton.interactable = !value;
        if (returnButton != null) returnButton.interactable = !value;
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }
}
