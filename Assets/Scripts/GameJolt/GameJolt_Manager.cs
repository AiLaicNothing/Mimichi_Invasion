using System;
using System.Collections.Generic;
using GameJolt.API;
using GameJolt.UI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class GameJolt_Manager
{

    // Trophy IDs from gamejolt.com > your game > Game API > Trophies. 0 = not used.
    private const int FirstKillTrophy = 0;
    private const int Wave5Trophy = 0;
    private const int Wave10Trophy = 0;
    private const int BossTrophy = 0;

    private static readonly HashSet<int> unlocked = new HashSet<int>();

    private static GameJoltAPI Api => UnityEngine.Object.FindAnyObjectByType<GameJoltAPI>();

    public static bool IsSignedIn => Api != null && Api.HasSignedInUser;

    public static string UserName => IsSignedIn ? Api.CurrentUser.Name : "";


    public static void SignIn(Action<bool> done)
    {
        if (Api == null)
        {
            Debug.LogWarning("Game Jolt: put the GameJoltAPI prefab in Login_Scene.");
            done?.Invoke(false);
            return;
        }

        GameJoltUI.Instance.ShowSignIn(ok => done?.Invoke(ok));
    }

    public static void SignOut()
    {
        if (IsSignedIn) Api.CurrentUser.SignOut();
    }

    public static void ShowTrophies()
    {
        if (IsSignedIn) GameJoltUI.Instance.ShowTrophies();
    }

    public static void Unlock(int trophyId)
    {
        if (trophyId <= 0 || !IsSignedIn) return;
        if (!unlocked.Add(trophyId)) return; // already sent

        Trophies.TryUnlock(trophyId);
    }

    // ---------- Gameplay ----------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        unlocked.Clear();
        Enemy.OnAnyEnemyDied += OnEnemyDied;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Wave_Manager.Instance != null)
            Wave_Manager.Instance.onWaveComplete += OnWaveComplete;
    }

    private static void OnWaveComplete()
    {
        int waves = Wave_Manager.Instance.WavesCompleted;
        if (waves >= 5) Unlock(Wave5Trophy);
        if (waves >= 10) Unlock(Wave10Trophy);
    }

    private static void OnEnemyDied(Enemy enemy)
    {
        if (enemy is MechBox) Unlock(BossTrophy);

        // Online, only count kills made by this player.
        NetworkManager net = NetworkManager.Singleton;
        bool online = net != null && net.IsListening;
        if (!online || enemy.KillerClientId == net.LocalClientId)
            Unlock(FirstKillTrophy);
    }
}
