using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Endless wave loop:
///   Rest (restTime) -> Wave N starts -> enemies spawn over time -> all dead -> wave complete -> Rest ...
/// Every eliteEveryXWaves an elite joins the wave, every bossEveryXWaves a boss does (boss wins if both match).
///
/// Multiplayer: only the HOST runs the loop and spawns enemies (NetworkObject.Spawn).
/// Clients receive the wave state (number, type, rest, enemies left) and the same events
/// (onWaveStart / onWaveComplete / onRestStart), so UI works unchanged on every machine.
/// Needs a NetworkObject on the same GameObject. Offline it works like before.
/// </summary>
public class Wave_Manager : NetworkBehaviour
{
    public static Wave_Manager Instance;

    [Serializable]
    public class EnemySpawnEntry
    {
        public Enemy prefab;
        [Tooltip("First wave this enemy can appear in.")]
        public int minWave = 1;
        [Tooltip("Relative chance to be picked. 2 = twice as common as 1.")]
        public float weight = 1f;
    }

    [Header("Flow")]
    [SerializeField] private bool startOnPlay = true;
    [Tooltip("Delay before wave 1.")]
    [SerializeField] private float firstWaveDelay = 3f;
    [Tooltip("Rest between waves (seconds).")]
    [SerializeField] private float restTime = 15f;

    [Header("Revive")]
    [Tooltip("Dead players come back when a wave is cleared.")]
    [SerializeField] private bool reviveOnWaveComplete = true;
    [Tooltip("Health revived players get (fraction of max health).")]
    [SerializeField, Range(0.05f, 1f)] private float reviveHealthFraction = 0.5f;

    [Header("Wave Size")]
    [SerializeField] private int baseEnemyCount = 5;
    [Tooltip("Extra enemies added every wave.")]
    [SerializeField] private int enemiesPerWave = 2;
    [Tooltip("Max enemies alive at once. The rest wait until some die.")]
    [SerializeField] private int maxAlive = 20;
    [SerializeField] private float spawnInterval = 0.6f;

    [Header("Enemies")]
    [SerializeField] private EnemySpawnEntry[] enemies;

    [Header("Elite / Boss")]
    [Tooltip("Every X waves add elites. 0 = never.")]
    [SerializeField] private int eliteEveryXWaves = 5;
    [SerializeField] private Enemy[] elitePrefabs;
    [SerializeField] private int elitesPerEliteWave = 1;
    [Tooltip("Every X waves add a boss. 0 = never. Overrides the elite wave if both match.")]
    [SerializeField] private int bossEveryXWaves = 10;
    [SerializeField] private Enemy[] bossPrefabs;

    [Header("Spawn")]
    [SerializeField] private Transform[] spawnPoints;
    [Tooltip("Spawn points closer than this to ANY living player are skipped (if possible).")]
    [SerializeField] private float minDistanceFromPlayer = 8f;
    [Tooltip("Random offset around the spawn point so enemies don't stack.")]
    [SerializeField] private float spawnRadius = 1.5f;

    public enum WaveType { Normal, Elite, Boss }

    public int CurrentWave { get; private set; }
    public int WavesCompleted { get; private set; }
    public int EnemiesKilled { get; private set; }
    public WaveType CurrentWaveType { get; private set; }
    public bool IsResting { get; private set; }
    public float RestTimeRemaining { get; private set; }
    public int EnemiesAlive => IsRemoteClient ? netAlive.Value : alive.Count;
    public int EnemiesRemaining => IsRemoteClient ? netRemaining.Value : alive.Count + spawnQueue.Count;

    public Action<int, WaveType> onWaveStart;
    public Action onWaveComplete;
    public Action<float> onRestStart;

    private readonly HashSet<Enemy> alive = new HashSet<Enemy>();
    private readonly Queue<Enemy> spawnQueue = new Queue<Enemy>();
    private Coroutine loop;

    // Replicated wave state (written by the host, read by clients).
    private readonly NetworkVariable<int> netWave = new NetworkVariable<int>();
    private readonly NetworkVariable<int> netWavesCompleted = new NetworkVariable<int>();
    private readonly NetworkVariable<int> netWaveType = new NetworkVariable<int>();
    private readonly NetworkVariable<bool> netResting = new NetworkVariable<bool>();
    private readonly NetworkVariable<int> netAlive = new NetworkVariable<int>();
    private readonly NetworkVariable<int> netRemaining = new NetworkVariable<int>();

    /// <summary>Online client (not host): only displays the waves.</summary>
    private bool IsRemoteClient => IsSpawned && !IsServer;

    /// <summary>Host when online, this machine when offline.</summary>
    private bool IsWaveAuthority => IsSpawned ? IsServer : !IsNetworkOnline;

    private static bool IsNetworkOnline
    {
        get
        {
            NetworkManager net = NetworkManager.Singleton;
            return net != null && net.IsListening;
        }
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

    private void OnEnable() => Enemy.OnAnyEnemyDied += CountKill;
    private void OnDisable() => Enemy.OnAnyEnemyDied -= CountKill;

    private void CountKill(Enemy enemy) => EnemiesKilled++;

    private void Start()
    {
        // Offline only. Online, the host starts in OnNetworkSpawn.
        if (startOnPlay && !IsSpawned && !IsNetworkOnline) StartWaves();
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            if (startOnPlay && loop == null) StartWaves();
            return;
        }

        // Client: mirror the host's state.
        ApplyClientState();
        netWave.OnValueChanged += HandleIntChanged;
        netWavesCompleted.OnValueChanged += HandleIntChanged;
        netWaveType.OnValueChanged += HandleIntChanged;
        netResting.OnValueChanged += HandleRestingChanged;
    }

    public override void OnNetworkDespawn()
    {
        netWave.OnValueChanged -= HandleIntChanged;
        netWavesCompleted.OnValueChanged -= HandleIntChanged;
        netWaveType.OnValueChanged -= HandleIntChanged;
        netResting.OnValueChanged -= HandleRestingChanged;
    }

    private void Update()
    {
        if (IsSpawned && IsServer)
        {
            // Cheap: NetworkVariables only send when the value actually changes.
            netAlive.Value = alive.Count;
            netRemaining.Value = alive.Count + spawnQueue.Count;
        }
        else if (IsRemoteClient && IsResting && RestTimeRemaining > 0)
        {
            RestTimeRemaining = Mathf.Max(0, RestTimeRemaining - Time.deltaTime);
        }
    }

    /// <summary>Starts the wave loop from wave 1. Host / offline only (ignored on clients).</summary>
    public void StartWaves()
    {
        if (!IsWaveAuthority) return;

        if (loop != null) StopCoroutine(loop);
        CurrentWave = 0;
        WavesCompleted = 0;
        EnemiesKilled = 0;
        PushState();
        loop = StartCoroutine(WaveLoop());
    }

    public void StopWaves()
    {
        if (loop != null) StopCoroutine(loop);
        loop = null;
    }

    private IEnumerator WaveLoop()
    {
        yield return new WaitForSeconds(firstWaveDelay);

        while (true)
        {
            yield return RunWave();

            WavesCompleted++;
            PushState();
            if (reviveOnWaveComplete) ReviveDeadPlayers();
            onWaveComplete?.Invoke();
            if (IsSpawned) WaveCompleteClientRpc();

            yield return Rest();
        }
    }

    /// <summary>Host / offline: revive every dead player (each owner applies it on their machine).</summary>
    private void ReviveDeadPlayers()
    {
        foreach (Player_Network p in Player_Network.All)
        {
            if (p == null || p.Health == null || !p.Health.IsDead) continue;
            p.Health.Revive(reviveHealthFraction);
        }
    }

    private IEnumerator Rest()
    {
        IsResting = true;
        RestTimeRemaining = restTime;
        PushState();
        onRestStart?.Invoke(restTime);
        if (IsSpawned) RestStartClientRpc(restTime);

        while (RestTimeRemaining > 0)
        {
            RestTimeRemaining -= Time.deltaTime;
            yield return null;
        }

        RestTimeRemaining = 0;
        IsResting = false;
        PushState();
    }

    private IEnumerator RunWave()
    {
        CurrentWave++;
        CurrentWaveType = GetWaveType(CurrentWave);
        BuildSpawnQueue();
        PushState();

        onWaveStart?.Invoke(CurrentWave, CurrentWaveType);
        if (IsSpawned) WaveStartClientRpc(CurrentWave, (int)CurrentWaveType);

        while (spawnQueue.Count > 0)
        {
            CleanupAlive();

            if (alive.Count < maxAlive)
            {
                Spawn(spawnQueue.Dequeue());
                yield return new WaitForSeconds(spawnInterval);
            }
            else
            {
                yield return null;
            }
        }

        // Wait for every enemy to die.
        while (true)
        {
            CleanupAlive();
            if (alive.Count == 0) break;
            yield return null;
        }
    }

    private WaveType GetWaveType(int wave)
    {
        if (bossEveryXWaves > 0 && wave % bossEveryXWaves == 0 && bossPrefabs.Length > 0) return WaveType.Boss;
        if (eliteEveryXWaves > 0 && wave % eliteEveryXWaves == 0 && elitePrefabs.Length > 0) return WaveType.Elite;
        return WaveType.Normal;
    }

    private void BuildSpawnQueue()
    {
        spawnQueue.Clear();

        int count = baseEnemyCount + enemiesPerWave * (CurrentWave - 1);
        for (int i = 0; i < count; i++)
        {
            Enemy prefab = PickEnemy();
            if (prefab != null) spawnQueue.Enqueue(prefab);
        }

        // Specials spawn last, once the wave is already going.
        if (CurrentWaveType == WaveType.Elite)
        {
            for (int i = 0; i < elitesPerEliteWave; i++)
                spawnQueue.Enqueue(elitePrefabs[UnityEngine.Random.Range(0, elitePrefabs.Length)]);
        }
        else if (CurrentWaveType == WaveType.Boss)
        {
            spawnQueue.Enqueue(bossPrefabs[UnityEngine.Random.Range(0, bossPrefabs.Length)]);
        }
    }

    /// <summary>Weighted random among the enemies unlocked for this wave.</summary>
    private Enemy PickEnemy()
    {
        float total = 0f;
        foreach (EnemySpawnEntry e in enemies)
            if (e.prefab != null && CurrentWave >= e.minWave) total += e.weight;

        if (total <= 0f) return null;

        float roll = UnityEngine.Random.Range(0f, total);
        foreach (EnemySpawnEntry e in enemies)
        {
            if (e.prefab == null || CurrentWave < e.minWave) continue;
            roll -= e.weight;
            if (roll <= 0f) return e.prefab;
        }

        return null;
    }

    private void Spawn(Enemy prefab)
    {
        Vector3 pos = GetSpawnPosition();
        Enemy enemy = Instantiate(prefab, pos, Quaternion.identity);

        // Online: replicate to every client. destroyWithScene so a restart cleans them up.
        if (IsSpawned)
        {
            if (enemy.NetworkObject != null) enemy.NetworkObject.Spawn(true);
            else Debug.LogError($"{prefab.name} has no NetworkObject: clients won't see it.", prefab);
        }

        alive.Add(enemy);
        enemy.OnDied += HandleEnemyDied;
    }

    private void HandleEnemyDied(Enemy enemy)
    {
        enemy.OnDied -= HandleEnemyDied;
        alive.Remove(enemy);
    }

    /// <summary>Removes enemies destroyed without dying (fell off the map, despawned...).</summary>
    private void CleanupAlive()
    {
        alive.RemoveWhere(e => e == null);
    }

    private Vector3 GetSpawnPosition()
    {
        if (spawnPoints == null || spawnPoints.Length == 0)
        {
            Debug.LogWarning("Wave_Manager has no spawn points.", this);
            return transform.position;
        }

        // Prefer points far from EVERY living player; fall back to any point.
        List<Transform> valid = new List<Transform>();
        foreach (Transform sp in spawnPoints)
        {
            if (sp == null) continue;
            if (IsFarFromPlayers(sp.position)) valid.Add(sp);
        }

        Transform chosen = valid.Count > 0
            ? valid[UnityEngine.Random.Range(0, valid.Count)]
            : spawnPoints[UnityEngine.Random.Range(0, spawnPoints.Length)];

        Vector2 offset = UnityEngine.Random.insideUnitCircle * spawnRadius;
        Vector3 pos = chosen.position + new Vector3(offset.x, 0, offset.y);

        // Snap onto the NavMesh so the enemy can path from frame one.
        if (NavMesh.SamplePosition(pos, out NavMeshHit hit, spawnRadius + 2f, NavMesh.AllAreas))
            pos = hit.position + Vector3.up * 1f;

        return pos;
    }

    private bool IsFarFromPlayers(Vector3 point)
    {
        foreach (Player_Network p in Player_Network.All)
        {
            if (p == null || p.Health == null || p.Health.IsDead) continue;
            if (Vector3.Distance(point, p.transform.position) < minDistanceFromPlayer) return false;
        }
        return true;
    }

    // ---------- Network sync ----------

    /// <summary>Host: copy the current state into the NetworkVariables.</summary>
    private void PushState()
    {
        if (!IsSpawned || !IsServer) return;

        netWave.Value = CurrentWave;
        netWavesCompleted.Value = WavesCompleted;
        netWaveType.Value = (int)CurrentWaveType;
        netResting.Value = IsResting;
        netAlive.Value = alive.Count;
        netRemaining.Value = alive.Count + spawnQueue.Count;
    }

    private void ApplyClientState()
    {
        CurrentWave = netWave.Value;
        WavesCompleted = netWavesCompleted.Value;
        CurrentWaveType = (WaveType)netWaveType.Value;
        IsResting = netResting.Value;
    }

    private void HandleIntChanged(int previous, int current) => ApplyClientState();

    private void HandleRestingChanged(bool previous, bool current)
    {
        ApplyClientState();
        if (!current) RestTimeRemaining = 0;
    }

    [Rpc(SendTo.NotServer)]
    private void WaveStartClientRpc(int wave, int type)
    {
        CurrentWave = wave;
        CurrentWaveType = (WaveType)type;
        IsResting = false;
        onWaveStart?.Invoke(wave, (WaveType)type);
    }

    [Rpc(SendTo.NotServer)]
    private void WaveCompleteClientRpc()
    {
        onWaveComplete?.Invoke();
    }

    [Rpc(SendTo.NotServer)]
    private void RestStartClientRpc(float seconds)
    {
        IsResting = true;
        RestTimeRemaining = seconds;
        onRestStart?.Invoke(seconds);
    }

    private void OnDrawGizmos()
    {
        if (spawnPoints == null) return;

        Gizmos.color = Color.magenta;
        foreach (Transform sp in spawnPoints)
        {
            if (sp == null) continue;
            Gizmos.DrawWireSphere(sp.position, spawnRadius);
        }
    }
}