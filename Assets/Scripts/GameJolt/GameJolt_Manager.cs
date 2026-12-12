using System;
using System.Collections.Generic;
using GameJolt.API;
using GameJolt.UI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates itself when the game starts (no need to put it in a scene) and:
///  - spawns the Game Jolt API + UI prefab (Resources/GameJolt/GameJoltAPI),
///  - offers sign in / sign out / trophies window helpers for menus,
///  - unlocks trophies from gameplay events (kills, waves, boss).
/// Trophies earned while not signed in are remembered and sent after the next sign in.
/// The plugin signs in by itself when the game is launched from the Game Jolt client / website,
/// or when "Remember me" was ticked (needs an Encryption Key in GJAPISettings).
/// </summary>
public class GameJolt_Manager : MonoBehaviour
{
    private const string ApiPrefabPath = "GameJolt/GameJoltAPI";
    private const string PendingKey = "gj_pending_trophies";
    private const string TotalKillsKey = "gj_total_kills";

    public static GameJolt_Manager Instance { get; private set; }

    /// <summary>Signed in / signed out (for menus).</summary>
    public static event Action StateChanged;

    private readonly HashSet<int> requested = new HashSet<int>();
    private bool wasSignedIn;
    private Wave_Manager hookedWaves;
    private int wavesSeen;
    private static GameJoltAPI cachedApi;

    // ------------------------------------------------------------------ status

    private static GameJoltAPI Api
    {
        get
        {
            if (Instance == null) return null;
            if (cachedApi == null) cachedApi = FindApi();
            return cachedApi;
        }
    }

    private static GameJoltAPI FindApi() => FindAnyObjectByType<GameJoltAPI>();

    /// <summary>Game ID is filled in GJAPISettings (the Private Key is checked by the plugin itself).</summary>
    public static bool IsConfigured
    {
        get
        {
            GameJoltAPI api = Api;
            return api != null && api.Settings != null && api.Settings.GameId != 0;
        }
    }

    public static bool IsSignedIn
    {
        get
        {
            GameJoltAPI api = Api;
            return api != null && api.HasSignedInUser;
        }
    }

    public static string UserName => IsSignedIn ? Api.CurrentUser.Name : string.Empty;

    // ------------------------------------------------------------------ bootstrap

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        StateChanged = null;
        Instance = null;
        cachedApi = null;

        if (FindApi() == null)
        {
            GameObject prefab = Resources.Load<GameObject>(ApiPrefabPath);
            if (prefab == null)
            {
                Debug.LogWarning($"GameJolt_Manager: missing Resources/{ApiPrefabPath} prefab. Game Jolt is disabled.");
                return;
            }

            GameObject api = Instantiate(prefab); // the plugin marks it DontDestroyOnLoad
            api.name = prefab.name;
        }

        var go = new GameObject("GameJolt_Manager");
        DontDestroyOnLoad(go);
        go.AddComponent<GameJolt_Manager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void OnEnable()
    {
        Enemy.OnAnyEnemyDied += HandleEnemyDied;
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    private void OnDisable()
    {
        Enemy.OnAnyEnemyDied -= HandleEnemyDied;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        UnhookWaves();
    }

    private void Update()
    {
        // Covers every way of signing in (window, auto-login, remember me).
        bool signedIn = IsSignedIn;
        if (signedIn == wasSignedIn) return;

        wasSignedIn = signedIn;
        if (signedIn) SendPending();
        else requested.Clear();
        StateChanged?.Invoke();
    }

    // ------------------------------------------------------------------ menu helpers

    /// <summary>Opens the Game Jolt sign in window. Callback: true if signed in.</summary>
    public static void ShowSignIn(Action<bool> done = null)
    {
        if (IsSignedIn) { done?.Invoke(true); return; }
        if (!IsConfigured)
        {
            Debug.LogWarning("GameJolt_Manager: fill Game ID and Private Key in Assets/Plugins/GameJolt/GJAPISettings.");
            done?.Invoke(false);
            return;
        }

        GameJoltUI.Instance.ShowSignIn(signedIn => done?.Invoke(signedIn));
    }

    /// <summary>Opens the trophies window (asks to sign in first if needed).</summary>
    public static void ShowTrophies()
    {
        if (!IsSignedIn)
        {
            ShowSignIn(ok => { if (ok) GameJoltUI.Instance.ShowTrophies(); });
            return;
        }

        GameJoltUI.Instance.ShowTrophies();
    }

    public static void SignOut()
    {
        if (IsSignedIn) Api.CurrentUser.SignOut();
    }

    // ------------------------------------------------------------------ trophies

    /// <summary>Unlocks an achievement. Safe to call many times / when offline.</summary>
    public static void Unlock(Achievement achievement)
    {
        int id = GameJolt_Trophies.GetId(achievement);
        if (id <= 0 || Instance == null) return;

        if (!IsSignedIn)
        {
            AddPending(id);
            return;
        }

        Instance.Send(id);
    }

    private void Send(int id)
    {
        if (!requested.Add(id)) return; // already sent this session

        Trophies.TryUnlock(id, result =>
        {
            if (result == TryUnlockResult.Failure)
            {
                requested.Remove(id);
                AddPending(id); // retry after the next sign in
            }
            else
            {
                RemovePending(id);
            }
        });
    }

    private void SendPending()
    {
        foreach (int id in LoadPending()) Send(id);
    }

    private static List<int> LoadPending()
    {
        var list = new List<int>();
        foreach (string s in PlayerPrefs.GetString(PendingKey, string.Empty).Split(','))
            if (int.TryParse(s, out int id) && id > 0 && !list.Contains(id)) list.Add(id);
        return list;
    }

    private static void SavePending(List<int> ids)
    {
        PlayerPrefs.SetString(PendingKey, string.Join(",", ids));
        PlayerPrefs.Save();
    }

    private static void AddPending(int id)
    {
        List<int> ids = LoadPending();
        if (ids.Contains(id)) return;
        ids.Add(id);
        SavePending(ids);
    }

    private static void RemovePending(int id)
    {
        List<int> ids = LoadPending();
        if (ids.Remove(id)) SavePending(ids);
    }

    // ------------------------------------------------------------------ gameplay hooks

    private void HandleEnemyDied(Enemy enemy)
    {
        if (enemy == null) return;

        // The whole team gets the boss trophy.
        if (enemy is MechBox) Unlock(Achievement.BossSlayer);

        if (!IsLocalKill(enemy)) return;

        int total = PlayerPrefs.GetInt(TotalKillsKey, 0) + 1;
        PlayerPrefs.SetInt(TotalKillsKey, total);

        // Unlock() only sends once per session, so calling it on every kill is fine.
        Unlock(Achievement.FirstBlood);
        if (total >= GameJolt_Trophies.ExterminatorKills) Unlock(Achievement.Exterminator);
    }

    /// <summary>Singleplayer: every kill is yours. Online: only kills credited to this client.</summary>
    private static bool IsLocalKill(Enemy enemy)
    {
        NetworkManager net = NetworkManager.Singleton;
        if (net == null || !net.IsListening) return true;
        return enemy.KillerClientId == net.LocalClientId;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        UnhookWaves();
        wavesSeen = 0;

        if (Wave_Manager.Instance == null) return;
        hookedWaves = Wave_Manager.Instance;
        hookedWaves.onWaveComplete += HandleWaveComplete;
    }

    private void UnhookWaves()
    {
        if (hookedWaves != null) hookedWaves.onWaveComplete -= HandleWaveComplete;
        hookedWaves = null;
    }

    private void HandleWaveComplete()
    {
        wavesSeen++;
        int completed = hookedWaves != null ? Mathf.Max(hookedWaves.WavesCompleted, wavesSeen) : wavesSeen;

        if (Match_Flow.IsOnline) Unlock(Achievement.TeamPlayer);
        if (completed >= GameJolt_Trophies.SurvivorWaves) Unlock(Achievement.Survivor);
        if (completed >= GameJolt_Trophies.VeteranWaves) Unlock(Achievement.Veteran);
    }
}
