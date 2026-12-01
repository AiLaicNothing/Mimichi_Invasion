using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Host panel: max players (2..4), match name, optional password, Create and Return.
/// Create makes the session (you become Host through Relay) and opens the Lobby panel.
/// Put this on the Host panel GameObject.
/// </summary>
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
            matchNameInput.text = Session_Manager.Instance.PlayerName + "'s match";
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
        if (maxPlayersText != null) maxPlayersText.text = string.Format(maxPlayersFormat, MaxPlayers);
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
            SetStatus("Write a name for the match.");
            return;
        }

        bool usePassword = passwordToggle != null && passwordToggle.isOn;
        string password = usePassword && passwordInput != null ? passwordInput.text : null;
        if (usePassword && (password == null ||
                            password.Length < Session_Manager.MinPasswordLength ||
                            password.Length > Session_Manager.MaxPasswordLength))
        {
            SetStatus($"Password must be {Session_Manager.MinPasswordLength}-{Session_Manager.MaxPasswordLength} characters.");
            return;
        }

        SetBusy(true);
        SetStatus("Creating match...");

        try
        {
            await Session_Manager.Instance.CreateSessionAsync(matchName, MaxPlayers, password);
            menu.ShowLobby();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetStatus("Could not create the match. Check your connection and try again.");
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
