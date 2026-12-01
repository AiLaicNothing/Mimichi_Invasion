using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Match_Flow : MonoBehaviour
{
    /// <summary>True while we are leaving on purpose (so "connection lost" handlers stay quiet).</summary>
    public static bool IsLeaving { get; private set; }

    public static bool IsOnline
    {
        get
        {
            NetworkManager net = NetworkManager.Singleton;
            return net != null && net.IsListening;
        }
    }

    /// <summary>Host or singleplayer: can restart the match for everyone.</summary>
    public static bool CanRestart => !IsOnline || NetworkManager.Singleton.IsServer;

    /// <summary>Leaves the session (host: closes it for everyone) and loads the menu.</summary>
    public static async void QuitToMenu(string menuSceneName)
    {
        if (IsLeaving) return;
        IsLeaving = true;

        try
        {
            if (Session_Manager.Instance != null && Session_Manager.Instance.ActiveSession != null)
                await Session_Manager.Instance.LeaveSessionAsync(); // also shuts the network down
            else if (IsOnline)
                NetworkManager.Singleton.Shutdown();
        }
        finally
        {
            SceneManager.LoadScene(menuSceneName);
            IsLeaving = false;
        }
    }

    /// <summary>Reloads the current game scene. Multiplayer: host only, everyone follows.</summary>
    public static void Restart()
    {
        string scene = SceneManager.GetActiveScene().name;

        if (!IsOnline)
        {
            SceneManager.LoadScene(scene);
            return;
        }

        NetworkManager net = NetworkManager.Singleton;
        if (!net.IsServer) return;
        net.SceneManager.LoadScene(scene, LoadSceneMode.Single);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => IsLeaving = false;
}
