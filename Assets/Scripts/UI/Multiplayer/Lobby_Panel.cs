using System;
using System.Collections.Generic;
using TMPro;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

public class Lobby_Panel : MonoBehaviour
{
    [SerializeField] private Main_Menu menu;

    [Header("Texts")]
    [SerializeField] private TextMeshProUGUI matchNameText;
    [Tooltip("e.g. \"Players: 2/4  (2 free)\"")]
    [SerializeField] private TextMeshProUGUI spacesText;
    [SerializeField] private string spacesFormat = "Players: {0}/{1}  ({2} free)";
    [Tooltip("Optional: \"Host: name\"")]
    [SerializeField] private TextMeshProUGUI hostText;
    [Tooltip("Optional: info line (waiting for host / starting / errors).")]
    [SerializeField] private TextMeshProUGUI statusText;

    [Header("Player List")]
    [Tooltip("Object with a Vertical Layout Group.")]
    [SerializeField] private Transform playerListContent;
    [Tooltip("Prefab with a TextMeshProUGUI (one per player).")]
    [SerializeField] private TextMeshProUGUI playerRowPrefab;
    [SerializeField] private string hostTag = "  [HOST]";
    [SerializeField] private string youTag = "  (you)";

    [Header("Buttons")]
    [Tooltip("Only the host sees it.")]
    [SerializeField] private Button startButton;
    [SerializeField] private Button returnButton;

    [Header("Rules")]
    [Tooltip("Players needed before the host can press Start. Use 1 to test alone.")]
    [Range(1, Session_Manager.MaxPlayersLimit)]
    [SerializeField] private int minPlayersToStart = 1;

    private readonly List<TextMeshProUGUI> playerRows = new List<TextMeshProUGUI>();
    private bool busy;

    private void Awake()
    {
        if (startButton != null) startButton.onClick.AddListener(StartMatch);
        if (returnButton != null) returnButton.onClick.AddListener(ReturnToMultiplayer);
    }

    private void OnEnable()
    {
        busy = false;
        SetStatus(string.Empty);

        if (Session_Manager.Instance != null)
        {
            Session_Manager.Instance.SessionChanged += Refresh;
            Session_Manager.Instance.SessionEnded += OnSessionEnded;
        }

        Refresh();
    }

    private void OnDisable()
    {
        if (Session_Manager.Instance != null)
        {
            Session_Manager.Instance.SessionChanged -= Refresh;
            Session_Manager.Instance.SessionEnded -= OnSessionEnded;
        }
    }

    // ------------------------------------------------------------------ view

    private void Refresh()
    {
        if (this == null) return;

        ISession session = Session_Manager.Instance != null ? Session_Manager.Instance.ActiveSession : null;
        ClearPlayerRows();

        if (session == null)
        {
            if (matchNameText != null) matchNameText.text = string.Empty;
            if (spacesText != null) spacesText.text = string.Empty;
            if (hostText != null) hostText.text = string.Empty;
            if (startButton != null) startButton.gameObject.SetActive(false);
            SetStatus(Loc.Get("lobby.not_in_match", "Not in a match."));
            return;
        }

        if (matchNameText != null) matchNameText.text = session.Name;

        int count = session.PlayerCount;
        if (spacesText != null)
            spacesText.text = Loc.Format("lobby.spaces", spacesFormat, count, session.MaxPlayers, session.AvailableSlots);

        string localId = Session_Manager.Instance.LocalPlayerId;
        string hostName = "?";

        foreach (IReadOnlyPlayer player in session.Players)
        {
            string playerName = Session_Manager.GetPlayerName(player);
            bool isHost = player.Id == session.Host;
            if (isHost) hostName = playerName;

            if (playerListContent != null && playerRowPrefab != null)
            {
                TextMeshProUGUI row = Instantiate(playerRowPrefab, playerListContent);
                row.text = playerName + (isHost ? hostTag : string.Empty) + (player.Id == localId ? youTag : string.Empty);
                playerRows.Add(row);
            }
        }

        if (hostText != null) hostText.text = Loc.Format("lobby.host", "Host: {0}", hostName);

        bool amHost = session.IsHost;
        if (startButton != null)
        {
            startButton.gameObject.SetActive(amHost);
            startButton.interactable = !busy && count >= minPlayersToStart;
        }
        if (returnButton != null) returnButton.interactable = !busy;

        if (!busy)
        {
            if (!amHost) SetStatus(Loc.Get("lobby.waiting_host", "Waiting for the host to start..."));
            else if (count < minPlayersToStart) SetStatus(Loc.Format("lobby.need_players", "Need at least {0} players to start.", minPlayersToStart));
            else SetStatus(string.Empty);
        }
    }

    private void ClearPlayerRows()
    {
        foreach (TextMeshProUGUI row in playerRows)
            if (row != null) Destroy(row.gameObject);
        playerRows.Clear();
    }

    // ------------------------------------------------------------------ actions

    private async void StartMatch()
    {
        if (busy || Session_Manager.Instance == null || !Session_Manager.Instance.IsHost) return;

        busy = true;
        SetStatus(Loc.Get("lobby.starting", "Starting..."));
        Refresh();

        try
        {
            await Session_Manager.Instance.StartGameAsync();
            // The scene change takes everyone out of the menu.
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            busy = false;
            SetStatus(Loc.Get("lobby.start_error", "Could not start the match."));
            Refresh();
        }
    }

    private async void ReturnToMultiplayer()
    {
        if (busy) return;
        busy = true;
        if (returnButton != null) returnButton.interactable = false;
        if (startButton != null) startButton.interactable = false;
        SetStatus(Loc.Get("lobby.leaving", "Leaving..."));

        // Unsubscribe first so our own leave doesn't trigger "host closed the match".
        OnDisable();

        if (Session_Manager.Instance != null)
            await Session_Manager.Instance.LeaveSessionAsync(); // host: erases the match

        busy = false;
        if (menu != null) menu.ShowMultiplayer();
    }

    private void OnSessionEnded(string reason)
    {
        if (menu != null) menu.ShowMultiplayer(reason);
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }
}
