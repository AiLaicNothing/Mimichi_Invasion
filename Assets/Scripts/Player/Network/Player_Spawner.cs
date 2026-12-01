using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Spawns one Player per connected client when the game scene is loaded.
///
///  - Multiplayer (host): waits until EVERY client finished loading the scene
///    (NetworkSceneManager.OnLoadEventCompleted), then spawns each player as their
///    PlayerObject, owned by that client, at a spawn point.
///  - Clients: do nothing (players arrive through the network). If the connection is lost
///    or the host closes the match, they are sent back to the menu.
///  - Singleplayer (no network running): just instantiates one local player.
///
/// The NetworkManager's "Player Prefab" field must stay EMPTY (otherwise players would
/// spawn in the lobby). The prefab only has to be in the Network Prefabs list.
/// </summary>
public class Player_Spawner : MonoBehaviour
{
    [Tooltip("Player prefab (needs a NetworkObject and must be in the Network Prefabs list).")]
    [SerializeField] private GameObject playerPrefab;
    [Tooltip("One per player. If there are fewer points than players, players are placed in a circle around them.")]
    [SerializeField] private Transform[] spawnPoints;
    [Tooltip("Distance between players when they share a spawn point.")]
    [SerializeField] private float spreadRadius = 1.5f;

    [Header("Connection lost")]
    [SerializeField] private string menuSceneName = "MainMenu";

    private static Player_Spawner active;

    private NetworkManager net;
    private bool subscribed;

    private void Awake()
    {
        if (active != null && active != this)
        {
            Debug.LogError($"Player_Spawner: there is more than one in the scene ('{active.name}' and '{name}'). " +
                           "Only the first one spawns players; remove the extra component.", this);
            enabled = false;
            return;
        }
        active = this;

        if (playerPrefab == null)
        {
            Debug.LogError("Player_Spawner: no player prefab assigned.", this);
            return;
        }

        net = NetworkManager.Singleton;
        if (net == null || !net.IsListening) return; // singleplayer: spawn in Start

        net.OnClientStopped += HandleNetworkStopped;
        if (net.IsServer && net.SceneManager != null)
        {
            net.SceneManager.OnLoadComplete += HandleClientLoaded;
            net.SceneManager.OnLoadEventCompleted += HandleLoadEventCompleted;
        }
        subscribed = true;
    }

    private void Start()
    {
        if (active != this || playerPrefab == null) return;

        if (net == null || !net.IsListening)
        {
            SpawnOffline();
            return;
        }

        // Safety net (e.g. scene entered some other way): give the host a body if it has none.
        if (net.IsServer) SpawnFor(NetworkManager.ServerClientId);
    }

    private void OnDestroy()
    {
        if (active == this) active = null;
        if (!subscribed || net == null) return;

        net.OnClientStopped -= HandleNetworkStopped;
        if (net.SceneManager != null)
        {
            net.SceneManager.OnLoadComplete -= HandleClientLoaded;
            net.SceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;
        }
    }

    // ------------------------------------------------------------------ spawning

    private void SpawnOffline()
    {
        GetSpawnPose(0, 1, out Vector3 pos, out Quaternion rot);
        Instantiate(playerPrefab, pos, rot);
    }

    private void HandleLoadEventCompleted(string sceneName, LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
    {
        if (sceneName != gameObject.scene.name) return;

        if (timedOut != null && timedOut.Count > 0)
            Debug.LogWarning($"Player_Spawner: {timedOut.Count} client(s) timed out loading the scene and got no player.");

        // Normally everyone already got a body in HandleClientLoaded; this only fills gaps.
        foreach (ulong id in completed) SpawnFor(id);
    }

    /// <summary>One client (or the host itself) finished loading this scene.</summary>
    private void HandleClientLoaded(ulong clientId, string sceneName, LoadSceneMode mode)
    {
        if (sceneName != gameObject.scene.name) return;
        SpawnFor(clientId);
    }

    private void SpawnFor(ulong clientId)
    {
        if (net == null || !net.IsServer) return;
        if (!net.ConnectedClients.TryGetValue(clientId, out NetworkClient client)) return;
        if (client.PlayerObject != null && client.PlayerObject.IsSpawned) return; // already has a body

        // Stable slot (host first) so everyone gets the same spawn point every match.
        var ids = new List<ulong>(net.ConnectedClientsIds);
        ids.Sort();
        int index = Mathf.Max(0, ids.IndexOf(clientId));

        GetSpawnPose(index, ids.Count, out Vector3 pos, out Quaternion rot);

        GameObject go = Instantiate(playerPrefab, pos, rot);
        NetworkObject netObj = go.GetComponent<NetworkObject>();
        if (netObj == null)
        {
            Debug.LogError("Player_Spawner: the player prefab has no NetworkObject. Run Tools > Mimichi > Setup Multiplayer Players.", this);
            Destroy(go);
            return;
        }

        // destroyWithScene: a Retry (scene reload) gives everyone a fresh player.
        netObj.SpawnAsPlayerObject(clientId, true);
    }

    private void GetSpawnPose(int index, int total, out Vector3 position, out Quaternion rotation)
    {
        bool hasPoints = spawnPoints != null && spawnPoints.Length > 0;
        Transform point = hasPoints ? spawnPoints[index % spawnPoints.Length] : transform;
        if (point == null) point = transform;

        position = point.position;
        rotation = point.rotation;

        // Not enough points: share them, spread in a circle.
        int sharing = hasPoints ? Mathf.CeilToInt(total / (float)spawnPoints.Length) : total;
        if (sharing > 1)
        {
            int slot = hasPoints ? index / spawnPoints.Length : index;
            float angle = slot * Mathf.PI * 2f / sharing;
            position += new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * spreadRadius;
        }
    }

    // ------------------------------------------------------------------ connection lost

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => active = null;

    private void HandleNetworkStopped(bool wasHost)
    {
        if (Match_Flow.IsLeaving) return; // we chose to leave, Match_Flow loads the menu
        Debug.Log("Player_Spawner: network stopped, back to the menu.");
        SceneManager.LoadScene(menuSceneName);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.cyan;
        if (spawnPoints == null || spawnPoints.Length == 0)
        {
            Gizmos.DrawWireSphere(transform.position, 0.5f);
            return;
        }

        foreach (Transform t in spawnPoints)
            if (t != null) Gizmos.DrawWireSphere(t.position, 0.5f);
    }
}
