using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Join panel: lists available matches (name, password, players "1/4") with Refresh, Join and Return.
/// Click a match, then Join. If it has a password, a popup in the middle of the screen asks for it;
/// wrong password shows an error, correct one joins and opens the Lobby panel.
/// Put this on the Join panel GameObject.
/// </summary>
public class Join_Panel : MonoBehaviour
{
    [SerializeField] private Main_Menu menu;

    [Header("List")]
    [Tooltip("Content object of the ScrollView (with a Vertical Layout Group).")]
    [SerializeField] private Transform listContent;
    [SerializeField] private Session_Row rowPrefab;
    [Tooltip("Optional: shown when there are no matches.")]
    [SerializeField] private GameObject emptyListLabel;

    [Header("Buttons")]
    [SerializeField] private Button refreshButton;
    [SerializeField] private Button joinButton;
    [SerializeField] private Button returnButton;

    [Header("Password Popup")]
    [Tooltip("Centered panel, child of this panel. Hidden until needed.")]
    [SerializeField] private GameObject passwordPopup;
    [SerializeField] private TMP_InputField passwordInput;
    [SerializeField] private Button passwordConfirmButton;
    [SerializeField] private Button passwordCancelButton;
    [SerializeField] private TextMeshProUGUI passwordErrorText;
    [SerializeField] private string wrongPasswordMessage = "Wrong password";

    [Header("Feedback")]
    [SerializeField] private TextMeshProUGUI statusText;

    [Tooltip("Seconds between refreshes (the service rate-limits queries).")]
    [SerializeField] private float refreshCooldown = 1.5f;

    private readonly List<Session_Row> rows = new List<Session_Row>();
    private Session_Row selected;
    private bool busy;
    private float nextRefreshTime;

    private void Awake()
    {
        if (refreshButton != null) refreshButton.onClick.AddListener(Refresh);
        if (joinButton != null) joinButton.onClick.AddListener(OnJoinClicked);
        if (returnButton != null) returnButton.onClick.AddListener(() => menu.ShowMultiplayer());

        if (passwordConfirmButton != null) passwordConfirmButton.onClick.AddListener(ConfirmPassword);
        if (passwordCancelButton != null) passwordCancelButton.onClick.AddListener(ClosePasswordPopup);
        if (passwordInput != null)
        {
            passwordInput.contentType = TMP_InputField.ContentType.Password;
            passwordInput.characterLimit = Session_Manager.MaxPasswordLength;
            passwordInput.onSubmit.AddListener(_ => ConfirmPassword()); // Enter key
        }
    }

    private void OnEnable()
    {
        ClosePasswordPopup();
        SetStatus(string.Empty);
        busy = false;
        nextRefreshTime = 0f;
        Refresh();
    }

    // ------------------------------------------------------------------ list

    public void Refresh() => RefreshList(null);

    /// <param name="message">Shown after the list loads instead of the match count (e.g. a join error).</param>
    private async void RefreshList(string message)
    {
        if (busy || Session_Manager.Instance == null) return;
        if (Time.unscaledTime < nextRefreshTime) return;
        nextRefreshTime = Time.unscaledTime + refreshCooldown;

        SetBusy(true);
        SetStatus("Searching matches...");

        try
        {
            IList<Unity.Services.Multiplayer.ISessionInfo> sessions = await Session_Manager.Instance.QuerySessionsAsync();
            if (this == null || !isActiveAndEnabled) return; // panel closed while waiting

            BuildList(sessions);
            SetStatus(message ?? (sessions.Count == 0 ? string.Empty : $"{sessions.Count} match(es) found"));
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            BuildList(null);
            SetStatus("Could not load matches. Try Refresh.");
        }
        finally
        {
            if (this != null) SetBusy(false);
        }
    }

    private void BuildList(IList<Unity.Services.Multiplayer.ISessionInfo> sessions)
    {
        string previouslySelectedId = selected != null ? selected.Info.Id : null;

        foreach (Session_Row row in rows)
            if (row != null) Destroy(row.gameObject);
        rows.Clear();
        selected = null;

        if (sessions != null && listContent != null && rowPrefab != null)
        {
            foreach (var info in sessions)
            {
                Session_Row row = Instantiate(rowPrefab, listContent);
                row.Setup(info, Select);
                rows.Add(row);

                if (info.Id == previouslySelectedId) Select(row); // keep selection after refresh
            }
        }

        if (emptyListLabel != null) emptyListLabel.SetActive(rows.Count == 0);
        RefreshJoinButton();
    }

    private void Select(Session_Row row)
    {
        selected = row;
        foreach (Session_Row r in rows) r.SetSelected(r == row);
        RefreshJoinButton();
    }

    // ------------------------------------------------------------------ join

    private void OnJoinClicked()
    {
        if (busy || selected == null) return;

        if (selected.Info.HasPassword) OpenPasswordPopup();
        else Join(null);
    }

    private void OpenPasswordPopup()
    {
        if (passwordPopup == null)
        {
            Debug.LogError("Join_Panel: password popup is not assigned.");
            return;
        }

        passwordPopup.SetActive(true);
        SetPasswordError(string.Empty);
        if (passwordInput != null)
        {
            passwordInput.text = string.Empty;
            passwordInput.ActivateInputField();
        }
    }

    private void ClosePasswordPopup()
    {
        if (passwordPopup != null) passwordPopup.SetActive(false);
        if (passwordInput != null) passwordInput.text = string.Empty;
        SetPasswordError(string.Empty);
    }

    private void ConfirmPassword()
    {
        if (busy || passwordInput == null) return;

        string password = passwordInput.text;
        // Passwords are 8..64 chars, so anything else can't be right: no need to ask the service.
        if (password.Length < Session_Manager.MinPasswordLength || password.Length > Session_Manager.MaxPasswordLength)
        {
            SetPasswordError(wrongPasswordMessage);
            return;
        }

        Join(password);
    }

    private async void Join(string password)
    {
        if (busy || selected == null || Session_Manager.Instance == null) return;

        string sessionId = selected.Info.Id;
        SetBusy(true);
        SetStatus("Joining...");
        SetPasswordError(string.Empty);

        bool refreshAfter = false;
        try
        {
            await Session_Manager.Instance.JoinSessionAsync(sessionId, password);
            ClosePasswordPopup();
            menu.ShowLobby();
        }
        catch (Exception e)
        {
            if (password != null && Session_Manager.IsWrongPassword(e))
            {
                // Keep the popup open so they can try again.
                SetPasswordError(wrongPasswordMessage);
                SetStatus(string.Empty);
                if (passwordInput != null)
                {
                    passwordInput.text = string.Empty;
                    passwordInput.ActivateInputField();
                }
            }
            else
            {
                Debug.LogException(e);
                ClosePasswordPopup();
                refreshAfter = true; // the list is probably out of date
            }
        }
        finally
        {
            if (this != null) SetBusy(false);
        }

        if (refreshAfter && this != null && isActiveAndEnabled)
        {
            nextRefreshTime = 0f;
            RefreshList("Could not join. The match may be full, started or closed.");
        }
    }

    // ------------------------------------------------------------------ ui helpers

    private void SetBusy(bool value)
    {
        busy = value;
        if (refreshButton != null) refreshButton.interactable = !value;
        if (returnButton != null) returnButton.interactable = !value;
        if (passwordConfirmButton != null) passwordConfirmButton.interactable = !value;
        if (passwordCancelButton != null) passwordCancelButton.interactable = !value;
        RefreshJoinButton();
    }

    private void RefreshJoinButton()
    {
        if (joinButton != null) joinButton.interactable = !busy && selected != null;
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    private void SetPasswordError(string message)
    {
        if (passwordErrorText != null) passwordErrorText.text = message;
    }
}
