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

    private NetworkManager net;

    private void Start()
    {
        if (playerPrefab == null)
        {
            Debug.LogError("Player_Spawner: no player prefab assigned.", this);
            return;
        }

        net = NetworkManager.Singleton;

        if (net == null || !net.IsListening)
        {
            SpawnOffline();
            return;
        }

        net.OnClientStopped += HandleNetworkStopped;

        if (net.IsServer && net.SceneManager != null)
            net.SceneManager.OnLoadEventCompleted += HandleLoadEventCompleted;
    }

    private void OnDestroy()
    {
        if (net == null) return;
        net.OnClientStopped -= HandleNetworkStopped;
        if (net.SceneManager != null) net.SceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;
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

        // Stable order (host first) so everyone gets the same spawn slot every match.
        var ids = new List<ulong>(completed);
        ids.Sort();

        for (int i = 0; i < ids.Count; i++) SpawnFor(ids[i], i, ids.Count);
    }

    private void SpawnFor(ulong clientId, int index, int total)
    {
        if (net.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
            client.PlayerObject != null && client.PlayerObject.IsSpawned)
            return; // already has a body

        GetSpawnPose(index, total, out Vector3 pos, out Quaternion rot);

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
