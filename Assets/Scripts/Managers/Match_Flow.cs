using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Match_Flow : MonoBehaviour
{
    public static bool IsLeaving { get; private set; }

    public static bool IsOnline
    {
        get
        {
            NetworkManager net = NetworkManager.Singleton;
            return net != null && net.IsListening;
        }
    }

    //Host or singleplayer: can restart the match for everyone
    public static bool CanRestart => !IsOnline || NetworkManager.Singleton.IsServer;

    //Leaves the session (host: closes it for everyone) and loads the menu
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

    //Reloads the current game scene. Multiplayer: host only, everyone follows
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
