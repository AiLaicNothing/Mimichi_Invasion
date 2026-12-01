using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Owns the multiplayer session (Unity Multiplayer Services + Netcode for GameObjects, client hosted via Relay).
/// Create / list / join / leave / start. Survives scene loads.
///
/// Put this on the SAME GameObject as the NetworkManager (+ UnityTransport) in the MainMenu scene.
/// That GameObject must be a root object (no parent).
/// </summary>
[DefaultExecutionOrder(-1000)]
public class Session_Manager : MonoBehaviour
{
    public const string PlayerNameProperty = "playerName";
    public const int MinPlayers = 2;
    public const int MaxPlayersLimit = 4;
    public const int MinPasswordLength = 8;   // Multiplayer Services rule: 8..64 characters
    public const int MaxPasswordLength = 64;

    private const string PlayerNamePrefsKey = "mp_player_name";

    public static Session_Manager Instance { get; private set; }

    [Tooltip("Scene the host loads for everyone when pressing Start. Must be in Build Profiles > Scene List.")]
    [SerializeField] private string gameSceneName = "Game_World";

    /// <summary>The session we are in (null when not in one).</summary>
    public ISession ActiveSession { get; private set; }

    /// <summary>Players joined/left or session data changed. Refresh the lobby UI.</summary>
    public event Action SessionChanged;

    /// <summary>We were kicked out or the host deleted the match. Arg = reason to show.</summary>
    public event Action<string> SessionEnded;

    public bool IsHost => ActiveSession != null && ActiveSession.IsHost;
    public string LocalPlayerId => AuthenticationService.Instance.PlayerId;

    public string PlayerName
    {
        get
        {
            if (!PlayerPrefs.HasKey(PlayerNamePrefsKey))
                PlayerName = "Player" + UnityEngine.Random.Range(1000, 10000); // first run: random, then remembered
            return PlayerPrefs.GetString(PlayerNamePrefsKey);
        }
        set
        {
            PlayerPrefs.SetString(PlayerNamePrefsKey, string.IsNullOrWhiteSpace(value) ? "Player" : value.Trim());
            PlayerPrefs.Save();
        }
    }

    private Task signInTask;
    private bool leaving;

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        // Coming back to the MainMenu scene loads a second copy: keep the first one.
        // Deactivate before NetworkManager's own Awake/OnEnable run on the duplicate.
        if (Instance != null && Instance != this)
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnApplicationQuit()
    {
        // Best effort: free the slot / delete the match when closing the game.
        if (ActiveSession != null) _ = LeaveSessionAsync();
    }

    // ------------------------------------------------------------------ services

    /// <summary>Initializes Unity Services and signs in anonymously (only once).</summary>
    public Task EnsureSignedInAsync()
    {
        if (signInTask == null || signInTask.IsFaulted || signInTask.IsCanceled)
            signInTask = SignInAsync();
        return signInTask;
    }

    private static async Task SignInAsync()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized)
        {
            var options = new InitializationOptions();
#if UNITY_EDITOR
            // Multiplayer Play Mode: every virtual player runs from its own folder.
            // Give each one its own auth profile so they get different player IDs.
            options.SetProfile(ProfileFromPath(Application.dataPath));
#endif
            await UnityServices.InitializeAsync(options);
        }

        if (!AuthenticationService.Instance.IsSignedIn)
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    private static string ProfileFromPath(string path)
    {
        // Stable hash (string.GetHashCode is not guaranteed stable). Profile: letters/digits, max 30 chars.
        uint hash = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(path)) hash = (hash ^ b) * 16777619;
        return "p" + hash.ToString("x8");
    }

    // ------------------------------------------------------------------ host

    /// <param name="password">Null/empty = no password. Otherwise 8..64 chars.</param>
    public async Task CreateSessionAsync(string matchName, int maxPlayers, string password)
    {
        await EnsureSignedInAsync();
        await LeaveSessionAsync(); // never be in two sessions

        var options = new SessionOptions
        {
            Name = matchName,
            MaxPlayers = Mathf.Clamp(maxPlayers, MinPlayers, MaxPlayersLimit),
            IsPrivate = false, // public so it shows in the Join list
            Password = string.IsNullOrEmpty(password) ? null : password,
            PlayerProperties = BuildPlayerProperties()
        }.WithRelayNetwork(); // starts NetworkManager as Host through Relay

        SetSession(await MultiplayerService.Instance.CreateSessionAsync(options));
    }

    /// <summary>Host only: locks the match (no more joins) and loads the game scene for everyone.</summary>
    public async Task StartGameAsync()
    {
        if (!IsHost) return;

        IHostSession host = ActiveSession.AsHost();
        host.IsLocked = true;
        await host.SavePropertiesAsync();

        NetworkManager net = NetworkManager.Singleton;
        if (net == null || !net.IsListening)
        {
            Debug.LogError("Session_Manager: NetworkManager is not running, can't start the match.");
            return;
        }

        // Clients follow automatically (NetworkManager > Enable Scene Management must be ON).
        net.SceneManager.LoadScene(gameSceneName, LoadSceneMode.Single);
    }

    // ------------------------------------------------------------------ client

    /// <summary>Public, unlocked matches with free slots.</summary>
    public async Task<IList<ISessionInfo>> QuerySessionsAsync()
    {
        await EnsureSignedInAsync();
        QuerySessionsResults results = await MultiplayerService.Instance.QuerySessionsAsync(new QuerySessionsOptions());
        return results.Sessions;
    }

    /// <exception cref="Exception">Join failed. Use <see cref="IsWrongPassword"/> to tell why.</exception>
    public async Task JoinSessionAsync(string sessionId, string password)
    {
        await EnsureSignedInAsync();
        await LeaveSessionAsync();

        var options = new JoinSessionOptions
        {
            Password = string.IsNullOrEmpty(password) ? null : password,
            PlayerProperties = BuildPlayerProperties()
        };

        // Network settings come from the host's session: NetworkManager starts as Client.
        SetSession(await MultiplayerService.Instance.JoinSessionByIdAsync(sessionId, options));
    }

    /// <summary>True if a join failed because of the password.</summary>
    public static bool IsWrongPassword(Exception e)
    {
        for (Exception ex = e; ex != null; ex = ex.InnerException)
        {
            string msg = ex.Message ?? string.Empty;
            if (msg.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ leave

    /// <summary>Host: deletes the match (everyone is sent back). Client: leaves it.</summary>
    public async Task LeaveSessionAsync()
    {
        if (ActiveSession == null || leaving) return;
        leaving = true;

        ISession session = ActiveSession;
        ClearSession();

        try
        {
            if (session.IsHost) await session.AsHost().DeleteAsync();
            else await session.LeaveAsync();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"Session_Manager: leaving the session failed ({e.Message}).");
        }
        finally
        {
            ShutdownNetwork();
            leaving = false;
        }
    }

    // ------------------------------------------------------------------ players

    /// <summary>Display name of a session player (falls back to a short ID).</summary>
    public static string GetPlayerName(IReadOnlyPlayer player)
    {
        if (player.Properties != null &&
            player.Properties.TryGetValue(PlayerNameProperty, out PlayerProperty prop) &&
            !string.IsNullOrEmpty(prop.Value))
            return prop.Value;

        string id = player.Id ?? "?";
        return "Player " + id.Substring(0, Mathf.Min(4, id.Length));
    }

    private Dictionary<string, PlayerProperty> BuildPlayerProperties()
    {
        return new Dictionary<string, PlayerProperty>
        {
            { PlayerNameProperty, new PlayerProperty(PlayerName, VisibilityPropertyOptions.Member) }
        };
    }

    // ------------------------------------------------------------------ internals

    private void SetSession(ISession session)
    {
        ActiveSession = session;
        session.Changed += OnSessionChanged;
        session.PlayerJoined += OnPlayerChanged;
        session.PlayerHasLeft += OnPlayerChanged;
        session.RemovedFromSession += OnRemoved;
        session.Deleted += OnDeleted;
        SessionChanged?.Invoke();
    }

    private void ClearSession()
    {
        if (ActiveSession == null) return;
        ActiveSession.Changed -= OnSessionChanged;
        ActiveSession.PlayerJoined -= OnPlayerChanged;
        ActiveSession.PlayerHasLeft -= OnPlayerChanged;
        ActiveSession.RemovedFromSession -= OnRemoved;
        ActiveSession.Deleted -= OnDeleted;
        ActiveSession = null;
    }

    private void OnSessionChanged() => SessionChanged?.Invoke();
    private void OnPlayerChanged(string _) => SessionChanged?.Invoke();
    private void OnRemoved() => EndSession("You left or were removed from the match.");
    private void OnDeleted() => EndSession("The host closed the match.");

    private void EndSession(string reason)
    {
        if (ActiveSession == null) return;
        ClearSession();
        ShutdownNetwork();
        SessionEnded?.Invoke(reason);
    }

    private static void ShutdownNetwork()
    {
        NetworkManager net = NetworkManager.Singleton;
        if (net != null && net.IsListening) net.Shutdown();
    }
}
