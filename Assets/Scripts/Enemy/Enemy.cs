using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Services.Qos.V2.Models;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Base enemy: health, target selection, chasing, attack timing and ragdoll death.
///
/// MULTIPLAYER (Netcode for GameObjects, client hosted):
///   - The HOST runs all the AI: targeting, pathfinding, physics, attacks, health and death.
///   - Clients only show the enemy: position comes from the NetworkTransform, the Rigidbody is
///     kinematic, and health / death arrive from the host.
///   - A client hitting an enemy sends the damage to the host (DamageServerRpc).
///   - Offline (Singleplayer, no NetworkManager running) everything runs locally, like before.
///
/// TARGETING (threat score, host only):
///   Enemies always KNOW where every living player is (no searching in a wave game).
///   Every retargetInterval each enemy scores every living player and picks the best:
///     - distance        : closer = better (the main factor)
///     - line of sight   : bonus if the enemy can see the player
///     - recent attacker : bonus for whoever hurt this enemy lately (fades over aggroMemory)
///     - crowding        : penalty if many enemies already chase that player
///     - stickiness      : bonus for the current target + minimum commit time (no flip-flopping)
///   All bonuses / penalties are in METERS: lineOfSightBonus = 5 means "as if 5 m closer".
///   Override ScoreTarget() in a subclass to give an enemy type its own preferences.
///
/// Subclasses decide HOW they attack (Attack) and can change WHERE they move
/// (GetDesiredMoveDirection) or WHEN they can attack (CanAttack).
///
/// Flow every frame (host / offline, while alive):
///   - pick target   -> UpdateTargeting()
///   - CanAttack()?  -> stop and call Attack() when the cooldown is ready
///   - otherwise     -> move with GetDesiredMoveDirection()
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public abstract class Enemy : NetworkBehaviour, IDamageable
{
    [Header("Health")]
    [SerializeField] protected float maxHealth = 50f;
    protected float currentHealth;

    [Header("Movement")]
    [SerializeField] protected float moveSpeed = 3.5f;
    [SerializeField] protected float acceleration = 25f;
    [SerializeField] protected float rotationSpeed = 540f;
    [Tooltip("Walls / props to steer around.")]
    [SerializeField] protected LayerMask whatIsObstacle = 1 << 9;
    [SerializeField] protected float obstacleCheckDistance = 1.5f;
    [Tooltip("Ignore knockback (bosses, heavy enemies).")]
    [SerializeField] protected bool knockbackImmune;

    [Header("Pathfinding (NavMesh queries, no NavMeshAgent)")]
    [Tooltip("Seconds between path recalculations.")]
    [SerializeField] protected float repathInterval = 0.3f;
    [Tooltip("Distance at which a path corner counts as reached.")]
    [SerializeField] protected float cornerReachDistance = 0.5f;
    [Tooltip("How far from the NavMesh a position may be and still be snapped onto it.")]
    [SerializeField] protected float navSampleDistance = 2f;
    [Tooltip("Walk straight when the destination is visible and on (almost) the same floor height.")]
    [SerializeField] protected float directMaxHeightDiff = 0.5f;

    [Header("Targeting (threat score)")]
    [Tooltip("Seconds between target re-evaluations.")]
    [SerializeField] protected float retargetInterval = 0.5f;
    [Tooltip("Minimum seconds on a living target before switching to another player.")]
    [SerializeField] protected float minTargetCommitTime = 1.5f;
    [Tooltip("Random pause after spawning before charging (min, max seconds). (0,0) = none.")]
    [SerializeField] protected Vector2 spawnHesitation = new Vector2(0.3f, 0.8f);
    [Tooltip("Score lost per meter of distance. Every other value below is in 'meters closer'.")]
    [SerializeField] protected float distanceWeight = 1f;
    [Tooltip("Bonus when the enemy can see the player (no wall in between).")]
    [SerializeField] protected float lineOfSightBonus = 5f;
    [Tooltip("Bonus for the player who hurt this enemy recently. Fades to 0 over aggroMemory.")]
    [SerializeField] protected float recentAttackerBonus = 8f;
    [Tooltip("Seconds the enemy remembers who hit it.")]
    [SerializeField] protected float aggroMemory = 3f;
    [Tooltip("How many enemies can chase one player before the crowd penalty starts.")]
    [SerializeField] protected int crowdFreeSlots = 3;
    [Tooltip("Penalty for every enemy above crowdFreeSlots already chasing that player.")]
    [SerializeField] protected float crowdPenaltyPerEnemy = 2f;
    [Tooltip("Bonus for the current target, so the enemy doesn't switch for tiny differences.")]
    [SerializeField] protected float stickinessBonus = 4f;

    [Header("Attack")]
    [SerializeField] protected float damage = 10f;
    [Tooltip("Distance at which the enemy stops and attacks.")]
    [SerializeField] protected float attackRange = 1.5f;
    [SerializeField] protected float timeBtwAttack = 1f;
    [Tooltip("Layers that block line of sight to the player.")]
    [SerializeField] protected LayerMask lineOfSightMask = 1 << 9;

    [Header("Reward")]
    [Tooltip("Money given when this enemy dies.")]
    [SerializeField] protected int moneyReward = 10;
    public int MoneyReward => moneyReward;

    [Header("Death")]
    [Tooltip("Layer the body switches to on death.")]
    [SerializeField] private string deadBodyLayer = "DeadBody";
    [Tooltip("Layers the dead body will NOT collide with (player, living enemies, weapons).")]
    [SerializeField] private LayerMask deadBodyIgnore = (1 << 14) | (1 << 15) | (1 << 17);
    [SerializeField] private float launchForce = 8f;
    [SerializeField] private float launchUpForce = 3f;
    [SerializeField] private float launchTorque = 10f;
    [Tooltip("Seconds before the body is removed. 0 = never.")]
    [SerializeField] private float bodyLifetime = 10f;

    public bool IsDead { get; private set; }
    public float HealthPercent => maxHealth > 0 ? Mathf.Clamp01(currentHealth / maxHealth) : 0f;
    /// <summary>The player this enemy is chasing (host / offline only; null on clients).</summary>
    public Player_Health CurrentTarget => targetHealth;
    /// <summary>Client id of the player who landed the killing blow (ulong.MaxValue = unknown / offline).</summary>
    public ulong KillerClientId { get; private set; } = ulong.MaxValue;

    /// <summary>Raised once when this enemy dies, on EVERY machine (Wave_Manager / score / drops).</summary>
    public event Action<Enemy> OnDied;
    /// <summary>Global version, handy for managers that don't track each enemy. Fired on every machine.</summary>
    public static event Action<Enemy> OnAnyEnemyDied;

    protected Rigidbody rb;
    protected Animator anim;
    protected Transform target;
    protected Player_Health targetHealth;

    protected float attackTimer;
    /// <summary>True while an attack is playing (wind-up, shooting...). Enemy won't move.</summary>
    protected bool isAttacking;

    /// <summary>True while a scripted movement (dash, knockback...) controls the Rigidbody.</summary>
    protected bool isDashing;

    /// <summary>True while stunned: the enemy doesn't move or turn (set by subclasses).</summary>
    protected bool isStunned;
    public bool IsStunned => isStunned;

    protected Vector3 moveDirection;
    private Vector3 lastHitDirection;

    // Targeting
    private float retargetTimer;
    private float targetSince;
    private float spawnDelayTimer;
    private Player_Health lastAttacker;
    private float lastAttackedTime = float.NegativeInfinity;

    /// <summary>How many enemies are chasing each player (host / offline). Used for the crowd penalty.</summary>
    private static readonly Dictionary<Player_Health, int> chasersPerPlayer = new Dictionary<Player_Health, int>();

    // Network
    private readonly NetworkVariable<float> netHealth = new NetworkVariable<float>(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // Pathfinding
    private NavMeshPath path;
    private int cornerIndex;
    private float repathTimer;
    private Vector3 pathDestination;
    private bool hasPath;
    /// <summary>Distance from the pivot down to the feet (NavMesh points are at floor level).</summary>
    private float feetOffset;

    protected float DistanceToTarget =>
        target == null ? float.MaxValue : FlatDistance(transform.position, target.position);

    /// <summary>
    /// True on the machine that runs this enemy's brain: the host when online, this machine when offline.
    /// Clients only display the enemy.
    /// </summary>
    protected bool IsAIAuthority => IsSpawned ? IsServer : !IsNetworkOnline;

    private static bool IsNetworkOnline
    {
        get
        {
            NetworkManager net = NetworkManager.Singleton;
            return net != null && net.IsListening;
        }
    }

    // ---------- Unity / Netcode ----------

    protected virtual void Awake()
    {
        rb = GetComponent<Rigidbody>();
        anim = GetComponentInChildren<Animator>();

        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.constraints = RigidbodyConstraints.FreezeRotation;

        currentHealth = maxHealth;

        path = new NavMeshPath();
        repathTimer = UnityEngine.Random.Range(0f, repathInterval);   // spread repaths across frames
        retargetTimer = UnityEngine.Random.Range(0f, retargetInterval); // spread retargets too

        Collider col = GetComponent<Collider>();
        feetOffset = col != null ? transform.position.y - col.bounds.min.y : 0f;

        // Hidden when outside the local player's vision cone / behind walls (works per machine).
        if (!TryGetComponent(out Vision_Hideable _)) gameObject.AddComponent<Vision_Hideable>();
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            netHealth.Value = currentHealth;
        }
        else
        {
            // Client: just a puppet that follows the host's NetworkTransform.
            currentHealth = netHealth.Value;
            netHealth.OnValueChanged += HandleNetHealthChanged;

            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;
        }
    }

    public override void OnNetworkDespawn()
    {
        netHealth.OnValueChanged -= HandleNetHealthChanged;
    }

    public override void OnDestroy()
    {
        ReleaseTarget();
        base.OnDestroy();
    }

    protected virtual void Start()
    {
        if (!IsAIAuthority) return;

        spawnDelayTimer = spawnHesitation.y > 0
            ? UnityEngine.Random.Range(Mathf.Max(0f, spawnHesitation.x), spawnHesitation.y)
            : 0f;

        SetTarget(PickBestTarget());
    }

    protected virtual void Update()
    {
        if (IsDead || !IsAIAuthority) return;

        if (attackTimer > 0) attackTimer -= Time.deltaTime;
        if (repathTimer > 0) repathTimer -= Time.deltaTime;

        if (isDashing) return;

        UpdateTargeting();

        if (target == null)
        {
            moveDirection = Vector3.zero;
            return;
        }

        // Short pause right after spawning, so a whole wave doesn't snap toward you at once.
        if (spawnDelayTimer > 0)
        {
            spawnDelayTimer -= Time.deltaTime;
            moveDirection = Vector3.zero;
            return;
        }

        if (isAttacking)
        {
            moveDirection = Vector3.zero;
            return;
        }

        if (CanAttack())
        {
            moveDirection = Vector3.zero;

            if (attackTimer <= 0)
            {
                attackTimer = timeBtwAttack;
                Attack();
            }
        }
        else
        {
            moveDirection = GetDesiredMoveDirection();
        }
    }

    protected virtual void FixedUpdate()
    {
        if (IsDead || isDashing || !IsAIAuthority) return;

        Move();
        if (!isStunned) FaceTarget();
    }

    // ---------- Overridable behaviour ----------

    /// <summary>Perform the attack. Called (host / offline) when CanAttack() is true and the cooldown is ready.</summary>
    protected abstract void Attack();

    /// <summary>Default: in range and with line of sight.</summary>
    protected virtual bool CanAttack()
    {
        return DistanceToTarget <= attackRange && HasLineOfSight();
    }

    /// <summary>Default: follow the NavMesh path to the target.</summary>
    protected virtual Vector3 GetDesiredMoveDirection()
    {
        return target != null ? GetPathDirection(target.position) : Vector3.zero;
    }

    /// <summary>Extra logic on death (drops, VFX, sounds). Runs on every machine.</summary>
    protected virtual void OnDeath() { }

    /// <summary>
    /// How much this enemy wants to chase <paramref name="player"/>. Highest score wins.
    /// Override to give an enemy type its own taste (e.g. snipers preferring far players).
    /// </summary>
    protected virtual float ScoreTarget(Player_Health player)
    {
        Vector3 pos = player.transform.position;
        bool isCurrent = player == targetHealth;

        float score = -FlatDistance(transform.position, pos) * distanceWeight;

        if (HasLineOfSight(pos)) score += lineOfSightBonus;

        if (player == lastAttacker && aggroMemory > 0f)
        {
            float fade = 1f - (Time.time - lastAttackedTime) / aggroMemory;
            if (fade > 0f) score += recentAttackerBonus * fade;
        }

        int otherChasers = GetChaserCount(player) - (isCurrent ? 1 : 0);
        if (otherChasers >= crowdFreeSlots)
            score -= (otherChasers - crowdFreeSlots + 1) * crowdPenaltyPerEnemy;

        if (isCurrent) score += stickinessBonus;

        return score;
    }

    // ---------- Targeting ----------

    /// <summary>Number of living enemies currently chasing <paramref name="player"/> (host / offline).</summary>
    public static int GetChaserCount(Player_Health player) =>
        player != null && chasersPerPlayer.TryGetValue(player, out int n) ? n : 0;

    private void UpdateTargeting()
    {
        if (retargetTimer > 0) retargetTimer -= Time.deltaTime;

        bool targetValid = target != null && targetHealth != null && !targetHealth.IsDead;

        // A valid target is only re-evaluated on the timer, and never before the commit time.
        if (targetValid && (retargetTimer > 0 || Time.time - targetSince < minTargetCommitTime)) return;
        if (!targetValid && targetHealth == null && retargetTimer > 0) return; // nobody alive: don't search every frame

        retargetTimer = retargetInterval;
        SetTarget(PickBestTarget());
    }

    private Player_Health PickBestTarget()
    {
        Player_Health best = null;
        float bestScore = float.NegativeInfinity;

        IReadOnlyList<Player_Network> players = Player_Network.All;
        if (players.Count > 0)
        {
            foreach (Player_Network p in players)
                Consider(p != null ? p.Health : null);
        }
        else
        {
            // Fallback: a player without Player_Network (test scenes).
            foreach (GameObject go in GameObject.FindGameObjectsWithTag("Player"))
                Consider(go.GetComponent<Player_Health>());
        }

        return best;

        void Consider(Player_Health candidate)
        {
            if (candidate == null || candidate.IsDead) return;
            float s = ScoreTarget(candidate);
            if (s > bestScore) { bestScore = s; best = candidate; }
        }
    }

    private void SetTarget(Player_Health newTarget)
    {
        if (newTarget == targetHealth && newTarget != null)
        {
            target = newTarget.transform;
            return;
        }

        ReleaseTarget();

        targetHealth = newTarget;
        target = newTarget != null ? newTarget.transform : null;
        targetSince = Time.time;

        if (newTarget != null)
        {
            chasersPerPlayer.TryGetValue(newTarget, out int n);
            chasersPerPlayer[newTarget] = n + 1;
        }

        InvalidatePath();
    }

    /// <summary>Stops counting this enemy as a chaser of its current target.</summary>
    private void ReleaseTarget()
    {
        if (!ReferenceEquals(targetHealth, null) && chasersPerPlayer.TryGetValue(targetHealth, out int n))
        {
            if (n <= 1) chasersPerPlayer.Remove(targetHealth);
            else chasersPerPlayer[targetHealth] = n - 1;
        }

        targetHealth = null;
        target = null;
    }

    // ---------- Helpers for subclasses ----------

    protected Vector3 DirectionToTarget()
    {
        if (target == null) return Vector3.zero;
        Vector3 dir = target.position - transform.position;
        dir.y = 0;
        return dir.normalized;
    }

    /// <summary>
    /// Can this enemy SEE its target? Used to decide if it may attack (no shooting through walls)
    /// and as a targeting bonus. Enemies always KNOW where players are.
    /// </summary>
    protected bool HasLineOfSight() => target != null && HasLineOfSight(target.position);

    protected bool HasLineOfSight(Vector3 point)
    {
        Vector3 eye = transform.position + Vector3.up * 0.5f;
        Vector3 targetPoint = point + Vector3.up * 0.5f;
        return !Physics.Linecast(eye, targetPoint, lineOfSightMask, QueryTriggerInteraction.Ignore);
    }

    protected static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0; b.y = 0;
        return Vector3.Distance(a, b);
    }

    // ---------- Pathfinding ----------

    private readonly Vector3[] corners = new Vector3[32];
    private int cornerCount;

    /// <summary>
    /// Direction to walk to reach <paramref name="destination"/> following the NavMesh.
    /// Walks straight if nothing on the NavMesh is in the way. Falls back to a straight
    /// line when off the mesh (mid-air, knocked back) so the enemy never freezes.
    /// </summary>
    protected Vector3 GetPathDirection(Vector3 destination)
    {
        Vector3 straight = FlatDirection(transform.position, destination);

        if (!TryGetNavPoint(transform.position, out Vector3 selfNav) ||
            !TryGetNavPoint(destination, out Vector3 destNav))
        {
            hasPath = false;
            return straight;
        }

        // Shortcut: same floor and a clear straight line on the NavMesh (no walls, holes, ledges).
        bool sameFloor = Mathf.Abs(selfNav.y - destNav.y) <= directMaxHeightDiff;
        if (sameFloor && !NavMesh.Raycast(selfNav, destNav, out _, NavMesh.AllAreas))
        {
            hasPath = false;
            return FlatDirection(transform.position, destNav);
        }

        if (!hasPath || repathTimer <= 0 || (destNav - pathDestination).sqrMagnitude > 4f)
            RecalculatePath(selfNav, destNav);

        if (!hasPath) return straight;

        // Skip the corners we've already reached.
        while (cornerIndex < cornerCount && FlatDistance(transform.position, corners[cornerIndex]) <= cornerReachDistance)
            cornerIndex++;

        if (cornerIndex >= cornerCount) return FlatDirection(transform.position, destNav);

        return FlatDirection(transform.position, corners[cornerIndex]);
    }

    private void RecalculatePath(Vector3 from, Vector3 to)
    {
        repathTimer = repathInterval;
        pathDestination = to;

        hasPath = NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) && path.status != NavMeshPathStatus.PathInvalid;
        if (!hasPath) return;

        cornerCount = path.GetCornersNonAlloc(corners);
        cornerIndex = 1; // corner 0 is our own position
    }

    /// <summary>Forget the current path (after a dash, teleport or knockback).</summary>
    protected void InvalidatePath()
    {
        hasPath = false;
        repathTimer = 0;
    }

    /// <summary>Closest point on the NavMesh (floor level) to <paramref name="point"/>.</summary>
    protected bool TryGetNavPoint(Vector3 point, out Vector3 navPoint)
    {
        if (NavMesh.SamplePosition(point, out NavMeshHit hit, navSampleDistance, NavMesh.AllAreas))
        {
            navPoint = hit.position;
            return true;
        }

        navPoint = point;
        return false;
    }

    protected static Vector3 FlatDirection(Vector3 from, Vector3 to)
    {
        Vector3 dir = to - from;
        dir.y = 0;
        return dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.zero;
    }

    // ---------- Knockback ----------

    /// <summary>
    /// Pushes the enemy (host / offline only). Speed fades to 0 over <paramref name="duration"/>.
    /// Ignored if dead, already in a scripted move, or knockbackImmune.
    /// </summary>
    public void ApplyKnockback(Vector3 direction, float speed, float duration)
    {
        if (!IsAIAuthority || IsDead || isDashing || knockbackImmune || duration <= 0f) return;
        StartCoroutine(KnockbackRoutine(direction, speed, duration));
    }

    private IEnumerator KnockbackRoutine(Vector3 direction, float speed, float duration)
    {
        isDashing = true;
        direction.y = 0;
        direction.Normalize();

        float t = 0f;
        while (t < duration && !IsDead)
        {
            float v = speed * (1f - t / duration);
            rb.linearVelocity = new Vector3(direction.x * v, rb.linearVelocity.y, direction.z * v);
            t += Time.fixedDeltaTime;
            yield return new WaitForFixedUpdate();
        }

        isDashing = false;
        InvalidatePath();
    }

    /// <summary>Change incoming damage on the host (e.g. extra damage while stunned).</summary>
    protected virtual float ModifyIncomingDamage(float damage) => damage;

    // ---------- Dash / Teleport helpers ----------

    /// <summary>
    /// Physical dash: pushes the Rigidbody for <paramref name="duration"/> seconds.
    /// Use with StartCoroutine. Pathfinding resumes from wherever it ends.
    /// </summary>
    protected IEnumerator DashRoutine(Vector3 direction, float speed, float duration)
    {
        isDashing = true;
        direction.y = 0;
        direction.Normalize();

        float t = 0f;
        while (t < duration && !IsDead)
        {
            rb.linearVelocity = new Vector3(direction.x * speed, rb.linearVelocity.y, direction.z * speed);
            t += Time.fixedDeltaTime;
            yield return new WaitForFixedUpdate();
        }

        isDashing = false;
        InvalidatePath();
    }

    /// <summary>
    /// Instantly moves to the closest valid NavMesh point near <paramref name="point"/>.
    /// Returns false (and doesn't move) if there's no walkable ground there.
    /// </summary>
    protected bool TryTeleport(Vector3 point)
    {
        if (!TryGetNavPoint(point, out Vector3 navPoint)) return false;

        Vector3 newPos = navPoint + Vector3.up * feetOffset;
        rb.position = newPos;
        transform.position = newPos;
        rb.linearVelocity = Vector3.zero;

        InvalidatePath();
        return true;
    }

    // ---------- Movement ----------

    private void Move()
    {
        Vector3 targetVelocity = moveDirection * moveSpeed;
        Vector3 currentFlat = new Vector3(rb.linearVelocity.x, 0, rb.linearVelocity.z);
        Vector3 newFlat = Vector3.MoveTowards(currentFlat, targetVelocity, acceleration * Time.fixedDeltaTime);

        rb.linearVelocity = new Vector3(newFlat.x, rb.linearVelocity.y, newFlat.z);
    }

    private void FaceTarget()
    {
        Vector3 look = target != null ? DirectionToTarget() : moveDirection;
        if (look.sqrMagnitude < 0.001f) return;

        Quaternion rot = Quaternion.LookRotation(look, Vector3.up);
        rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, rot, rotationSpeed * Time.fixedDeltaTime));
    }

    /// <summary>
    /// Simple steering: if a wall is ahead, slide along it.
    /// Not needed for NavMesh paths; useful for enemies that move off the mesh (flying).
    /// </summary>
    protected Vector3 AvoidObstacles(Vector3 desired)
    {
        if (desired.sqrMagnitude < 0.001f) return desired;

        Vector3 origin = transform.position + Vector3.up * 0.5f;
        if (Physics.SphereCast(origin, 0.3f, desired, out RaycastHit hit, obstacleCheckDistance, whatIsObstacle, QueryTriggerInteraction.Ignore))
        {
            Vector3 normal = hit.normal; normal.y = 0;
            Vector3 slide = Vector3.ProjectOnPlane(desired, normal).normalized;
            return (slide + normal * 0.3f).normalized;
        }

        return desired;
    }

    // ---------- Damage ----------

    public void TakeDamage(float damage) => TakeDamage(damage, transform.position, Vector3.zero, null);

    public void TakeDamage(float damage, Vector3 hitPoint, Vector3 hitDirection) =>
        TakeDamage(damage, hitPoint, hitDirection, null);

    /// <summary>
    /// Damage with the attacker (player object) so the enemy can get angry at them.
    /// Called on the shooter's machine: the host applies it, a client forwards it to the host.
    /// </summary>
    public virtual void TakeDamage(float damage, Vector3 hitPoint, Vector3 hitDirection, GameObject attacker)
    {
        if (IsDead || damage <= 0) return;

        if (IsAIAuthority)
        {
            Player_Health attackerHealth = attacker != null ? attacker.GetComponentInParent<Player_Health>() : null;
            ApplyDamage(damage, hitDirection, attackerHealth, GetClientId(attacker));
        }
        else if (IsSpawned)
        {
            DamageServerRpc(damage, hitDirection, GetClientId(attacker));
        }
    }

    [Rpc(SendTo.Server)]
    private void DamageServerRpc(float damage, Vector3 hitDirection, ulong attackerClientId)
    {
        if (IsDead || damage <= 0) return;
        ApplyDamage(damage, hitDirection, FindPlayerByClientId(attackerClientId), attackerClientId);
    }

    /// <summary>Host / offline only.</summary>
    private void ApplyDamage(float damage, Vector3 hitDirection, Player_Health attacker, ulong attackerClientId)
    {
        damage = ModifyIncomingDamage(damage);
        currentHealth = Mathf.Max(0f, currentHealth - damage);
        if (hitDirection.sqrMagnitude > 0.001f) lastHitDirection = hitDirection.normalized;

        if (attacker != null)
        {
            lastAttacker = attacker;
            lastAttackedTime = Time.time;
            KillerClientId = attackerClientId;
        }

        if (IsSpawned) netHealth.Value = currentHealth;

        if (currentHealth <= 0) Die();
    }

    private void HandleNetHealthChanged(float previous, float current) => currentHealth = current;

    private static ulong GetClientId(GameObject attacker)
    {
        if (attacker != null && attacker.TryGetComponent(out NetworkObject netObj) && netObj.IsSpawned)
            return netObj.OwnerClientId;
        return ulong.MaxValue;
    }

    private static Player_Health FindPlayerByClientId(ulong clientId)
    {
        if (clientId == ulong.MaxValue) return null;

        foreach (Player_Network p in Player_Network.All)
            if (p != null && p.IsSpawned && p.OwnerClientId == clientId) return p.Health;

        return null;
    }

    // ---------- Death ----------

    /// <summary>Host / offline: the enemy really dies here, then tells the clients.</summary>
    private void Die()
    {
        MarkDead();
        BecomeRagdoll(simulatePhysics: true);

        if (IsSpawned) DiedClientRpc(lastHitDirection, KillerClientId);

        RaiseDeathEvents();

        if (bodyLifetime > 0)
        {
            if (IsSpawned) StartCoroutine(DespawnAfter(bodyLifetime));
            else Destroy(gameObject, bodyLifetime);
        }
    }

    /// <summary>Clients: show the death. The tumbling body itself comes from the host's NetworkTransform.</summary>
    [Rpc(SendTo.NotServer)]
    private void DiedClientRpc(Vector3 hitDirection, ulong killerClientId)
    {
        if (IsDead) return;

        lastHitDirection = hitDirection;
        KillerClientId = killerClientId;
        currentHealth = 0;

        MarkDead();
        BecomeRagdoll(simulatePhysics: false);
        RaiseDeathEvents();
    }

    private void MarkDead()
    {
        IsDead = true;
        isAttacking = false;
        isDashing = false;
        isStunned = false;
        moveDirection = Vector3.zero;
        StopAllCoroutines();
        ReleaseTarget();
    }

    private void RaiseDeathEvents()
    {
        OnDeath();
        OnDied?.Invoke(this);
        OnAnyEnemyDied?.Invoke(this);
    }

    private IEnumerator DespawnAfter(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        if (IsSpawned) NetworkObject.Despawn(true);
        else Destroy(gameObject);
    }

    /// <summary>
    /// No bones: the whole body is one rigidbody that tumbles.
    /// It switches to the DeadBody layer and ignores player / enemies / weapons,
    /// so it only collides with the world and other corpses.
    /// Only the host (or offline) simulates the physics; clients receive the motion.
    /// </summary>
    private void BecomeRagdoll(bool simulatePhysics)
    {
        if (anim != null) anim.enabled = false;

        int layer = LayerMask.NameToLayer(deadBodyLayer);
        if (layer >= 0) SetLayerRecursive(gameObject, layer);
        else Debug.LogWarning($"Layer '{deadBodyLayer}' does not exist. Add it in Tags & Layers.", this);

        tag = "Untagged";

        foreach (Collider col in GetComponentsInChildren<Collider>())
            col.excludeLayers = deadBodyIgnore;
        rb.excludeLayers = deadBodyIgnore;

        if (!simulatePhysics) return;

        rb.constraints = RigidbodyConstraints.None;
        rb.linearVelocity = Vector3.zero;

        // Launched the way the bullet was travelling = away from the shooter.
        Vector3 dir = lastHitDirection.sqrMagnitude > 0.001f ? lastHitDirection : -transform.forward;
        dir.y = 0;
        dir.Normalize();

        rb.AddForce(dir * launchForce + Vector3.up * launchUpForce, ForceMode.Impulse);

        // Tumble backwards (rotate around the axis perpendicular to the launch) + some randomness.
        Vector3 tumbleAxis = Vector3.Cross(Vector3.up, dir);
        rb.AddTorque((tumbleAxis + UnityEngine.Random.insideUnitSphere * 0.5f) * launchTorque, ForceMode.Impulse);
    }

    private static void SetLayerRecursive(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform) SetLayerRecursive(child.gameObject, layer);
    }

    /// <summary>Static state survives domain-reload-less play mode: clear it.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        chasersPerPlayer.Clear();
        OnAnyEnemyDied = null;
    }

    protected virtual void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange);

        // Current target (play mode)
        if (target != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(transform.position + Vector3.up, target.position + Vector3.up);
        }

        // Current path (play mode)
        if (!hasPath) return;
        Gizmos.color = Color.green;
        for (int i = Mathf.Max(1, cornerIndex); i < cornerCount; i++)
            Gizmos.DrawLine(corners[i - 1], corners[i]);
    }
}
