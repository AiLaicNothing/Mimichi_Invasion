using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// MechBox boss. Same targeting and movement as every enemy (threat score + NavMesh),
/// plus 3 attacks picked at random (by weight) among the ones that are ready and in range:
///
///   1. BURST   : winds up, then fires a burst of bullets at its target (re-aims every shot).
///   2. DASH    : needs line of sight. Winds up, locks the target's position and charges at it
///                with dashSpeed for dashDuration seconds OR until it slams into a wall.
///                Everything it runs through (players AND enemies) takes damage and is pushed away.
///                Hitting a wall: Smoke VFX + stunned for stunDuration (takes extra damage).
///   3. SHOTGUN : winds up, then fires pellets spread over a cone (short range).
///
/// Multiplayer: everything runs on the host. Bullets, VFX and animation triggers are copied to
/// clients through RPCs (bullets on clients are visual only). Pushed players are moved by their owner.
/// </summary>
public class MechBox : Enemy
{
    private enum AttackKind : byte { Burst, Dash, Shotgun }
    private enum VfxKind : byte { DashTelegraph, Smoke, Stun }
    private enum AnimKind : byte { Burst, Dash, Shotgun, Stunned }

    [Header("MechBox - General")]
    [SerializeField] private Transform firepoint;
    [SerializeField] private Enemy_Projectile bulletPrefab;
    [Tooltip("Stops walking when this close to its target and it can see it. 0 = always walk up.")]
    [SerializeField] private float preferredDistance = 5f;

    [Header("Attack 1 - Burst")]
    [Tooltip("Relative chance to pick this attack. 0 = disabled.")]
    [SerializeField] private float burstWeight = 1f;
    [SerializeField] private float burstCooldown = 3f;
    [SerializeField] private float burstMinRange = 0f;
    [SerializeField] private float burstMaxRange = 14f;
    [Tooltip("Pause before the first shot (telegraph).")]
    [SerializeField] private float burstWindUp = 0.4f;
    [SerializeField] private int burstCount = 5;
    [SerializeField] private float burstInterval = 0.12f;
    [SerializeField] private float burstDamage = 8f;
    [SerializeField] private float burstProjectileSpeed = 14f;
    [Tooltip("Random deviation in degrees per shot.")]
    [SerializeField] private float burstInaccuracy = 4f;
    [Tooltip("Re-aim at the target before every shot (false = whole burst goes where it aimed first).")]
    [SerializeField] private bool burstTrackTarget = true;

    [Header("Attack 2 - Dash")]
    [SerializeField] private float dashWeight = 1f;
    [SerializeField] private float dashCooldown = 6f;
    [Tooltip("Won't dash at players closer than this.")]
    [SerializeField] private float dashMinRange = 4f;
    [SerializeField] private float dashMaxRange = 16f;
    [Tooltip("Pause before charging (telegraph). The target position is locked at the END of it.")]
    [SerializeField] private float dashWindUp = 0.6f;
    [SerializeField] private float dashSpeed = 18f;
    [Tooltip("Max seconds the charge lasts (ends early if it slams into a wall).")]
    [SerializeField] private float dashDuration = 0.8f;
    [SerializeField] private float dashDamage = 20f;
    [Tooltip("Speed players / enemies are pushed away with.")]
    [SerializeField] private float dashPushSpeed = 14f;
    [Tooltip("Seconds the push lasts (fades out).")]
    [SerializeField] private float dashPushDuration = 0.3f;
    [Tooltip("Radius around the boss that hits things during the charge.")]
    [SerializeField] private float dashHitRadius = 1.3f;
    [Tooltip("Height of the hit sphere / wall check above the pivot.")]
    [SerializeField] private float dashHitHeight = 0.5f;
    [Tooltip("What the charge damages and pushes: Player + Enemy.")]
    [SerializeField] private LayerMask dashHitMask = (1 << 14) | (1 << 15);
    [Tooltip("What counts as a wall to slam into.")]
    [SerializeField] private LayerMask dashWallMask = 1 << 9;
    [Tooltip("Radius of the wall check (about the boss's body radius).")]
    [SerializeField] private float dashWallCheckRadius = 0.8f;
    [Tooltip("How head-on the wall hit must be to slam (0 = any angle, 1 = only perfectly straight).")]
    [SerializeField, Range(0f, 1f)] private float wallSlamMinDot = 0.3f;
    [Tooltip("Pause after a charge that did NOT hit a wall.")]
    [SerializeField] private float dashRecovery = 0.4f;

    [Header("Dash - Wall Slam")]
    [SerializeField] private float stunDuration = 2.5f;
    [Tooltip("Damage multiplier while stunned (punish window).")]
    [SerializeField] private float stunDamageMultiplier = 1.5f;
    [Tooltip("Smoke spawned at the impact point.")]
    [SerializeField] private GameObject smokeVfx;
    [SerializeField] private int smokeCount = 3;
    [SerializeField] private float smokeSpread = 1f;
    [Tooltip("Seconds before the smoke objects are destroyed. 0 = let the VFX destroy itself.")]
    [SerializeField] private float smokeLifetime = 4f;
    [Tooltip("Optional: attached to the boss while stunned (stars, sparks...). Removed when the stun ends.")]
    [SerializeField] private GameObject stunVfx;
    [Tooltip("Optional: attached to the boss during the dash wind-up (warning).")]
    [SerializeField] private GameObject dashTelegraphVfx;

    [Header("Attack 3 - Shotgun")]
    [SerializeField] private float shotgunWeight = 1f;
    [SerializeField] private float shotgunCooldown = 4f;
    [SerializeField] private float shotgunMinRange = 0f;
    [SerializeField] private float shotgunMaxRange = 7f;
    [SerializeField] private float shotgunWindUp = 0.5f;
    [SerializeField] private int shotgunPellets = 9;
    [Tooltip("Total cone width in degrees.")]
    [SerializeField] private float shotgunConeAngle = 50f;
    [Tooltip("Random extra deviation per pellet, degrees.")]
    [SerializeField] private float shotgunJitter = 3f;
    [SerializeField] private float shotgunPelletDamage = 6f;
    [SerializeField] private float shotgunPelletSpeed = 16f;
    [Tooltip("Seconds before a pellet disappears (sets the shotgun's range).")]
    [SerializeField] private float shotgunPelletLifetime = 0.5f;
    [Tooltip("Optional different projectile for the pellets. Empty = bulletPrefab.")]
    [SerializeField] private Enemy_Projectile pelletPrefab;

    [Header("Animator Triggers (optional, empty = none)")]
    [SerializeField] private string burstTrigger = "";
    [SerializeField] private string dashTrigger = "";
    [SerializeField] private string shotgunTrigger = "";
    [SerializeField] private string stunTrigger = "";

    private readonly float[] cooldowns = new float[3];
    private readonly List<AttackKind> candidates = new List<AttackKind>(3);
    private readonly HashSet<Component> hitThisDash = new HashSet<Component>();
    private readonly Collider[] hitBuffer = new Collider[24];
    private GameObject telegraphInstance;
    private GameObject stunInstance;

    // Sensible boss defaults when the component is first added.
    private void Reset()
    {
        maxHealth = 1500f;
        moveSpeed = 3f;
        attackRange = 16f;
        timeBtwAttack = 1.2f;
        moneyReward = 250;
        knockbackImmune = true;
        crowdFreeSlots = 99; // a boss doesn't care how crowded a player is
        spawnHesitation = new Vector2(1f, 1.5f);
    }

    protected override void Update()
    {
        if (!IsDead && IsAIAuthority)
            for (int i = 0; i < cooldowns.Length; i++)
                if (cooldowns[i] > 0) cooldowns[i] -= Time.deltaTime;

        base.Update();
    }

    // ---------- Attack choice ----------

    /// <summary>Attack only when the global gap is over and at least one attack is ready and in range.
    /// Otherwise it keeps walking, so the boss never stands still waiting for a cooldown.</summary>
    protected override bool CanAttack()
    {
        if (attackTimer > 0 || target == null || !HasLineOfSight()) return false;
        return CollectReadyAttacks() > 0;
    }

    protected override Vector3 GetDesiredMoveDirection()
    {
        if (preferredDistance > 0 && DistanceToTarget <= preferredDistance && HasLineOfSight())
            return Vector3.zero;

        return base.GetDesiredMoveDirection();
    }

    protected override void Attack()
    {
        if (CollectReadyAttacks() == 0) return;

        AttackKind chosen = PickWeighted();
        cooldowns[(int)chosen] = chosen switch
        {
            AttackKind.Burst => burstCooldown,
            AttackKind.Dash => dashCooldown,
            _ => shotgunCooldown
        };

        switch (chosen)
        {
            case AttackKind.Burst: StartCoroutine(BurstRoutine()); break;
            case AttackKind.Dash: StartCoroutine(DashRoutineAttack()); break;
            case AttackKind.Shotgun: StartCoroutine(ShotgunRoutine()); break;
        }
    }

    private int CollectReadyAttacks()
    {
        candidates.Clear();
        float d = DistanceToTarget;

        if (burstWeight > 0 && cooldowns[0] <= 0 && d >= burstMinRange && d <= burstMaxRange)
            candidates.Add(AttackKind.Burst);
        if (dashWeight > 0 && cooldowns[1] <= 0 && d >= dashMinRange && d <= dashMaxRange)
            candidates.Add(AttackKind.Dash);
        if (shotgunWeight > 0 && cooldowns[2] <= 0 && d >= shotgunMinRange && d <= shotgunMaxRange)
            candidates.Add(AttackKind.Shotgun);

        return candidates.Count;
    }

    private AttackKind PickWeighted()
    {
        float total = 0f;
        foreach (AttackKind k in candidates) total += WeightOf(k);

        float roll = Random.Range(0f, total);
        foreach (AttackKind k in candidates)
        {
            roll -= WeightOf(k);
            if (roll <= 0f) return k;
        }
        return candidates[candidates.Count - 1];
    }

    private float WeightOf(AttackKind k) => k switch
    {
        AttackKind.Burst => burstWeight,
        AttackKind.Dash => dashWeight,
        _ => shotgunWeight
    };

    // ---------- 1. Burst ----------

    private IEnumerator BurstRoutine()
    {
        isAttacking = true;
        PlayAnim(AnimKind.Burst);

        yield return new WaitForSeconds(burstWindUp);

        Vector3 lockedDir = AimDirection(0f);

        for (int i = 0; i < burstCount && !IsDead; i++)
        {
            Vector3 dir = burstTrackTarget ? AimDirection(burstInaccuracy) : Spread(lockedDir, burstInaccuracy);
            Fire(AttackKind.Burst, FireOrigin(), new[] { dir });

            if (i < burstCount - 1) yield return new WaitForSeconds(burstInterval);
        }

        isAttacking = false;
    }

    // ---------- 3. Shotgun ----------

    private IEnumerator ShotgunRoutine()
    {
        isAttacking = true;
        PlayAnim(AnimKind.Shotgun);

        yield return new WaitForSeconds(shotgunWindUp);

        if (!IsDead)
        {
            Vector3 center = AimDirection(0f);
            int count = Mathf.Max(1, shotgunPellets);
            Vector3[] dirs = new Vector3[count];

            for (int i = 0; i < count; i++)
            {
                // Evenly spread from -half to +half of the cone, plus a little jitter.
                float t = count == 1 ? 0.5f : i / (float)(count - 1);
                float angle = Mathf.Lerp(-shotgunConeAngle * 0.5f, shotgunConeAngle * 0.5f, t)
                              + Random.Range(-shotgunJitter, shotgunJitter);
                dirs[i] = Quaternion.Euler(0, angle, 0) * center;
            }

            Fire(AttackKind.Shotgun, FireOrigin(), dirs);
        }

        isAttacking = false;
    }

    // ---------- 2. Dash ----------

    private IEnumerator DashRoutineAttack()
    {
        isAttacking = true;
        PlayAnim(AnimKind.Dash);
        ShowVfx(VfxKind.DashTelegraph, transform.position, transform.forward);

        // Wind-up: keeps turning toward the target (base FixedUpdate), then locks its position.
        Vector3 lockedPos = target != null ? target.position : transform.position + transform.forward;
        float w = 0f;
        while (w < dashWindUp && !IsDead)
        {
            if (target != null && HasLineOfSight()) lockedPos = target.position; // last seen position
            w += Time.deltaTime;
            yield return null;
        }

        HideTelegraph();
        if (IsDead) yield break;

        HideTelegraphEverywhere();

        Vector3 dir = FlatDirection(transform.position, lockedPos);
        if (dir.sqrMagnitude < 0.001f) dir = transform.forward;

        // Charge: plow through players / enemies (they are handled by DashHits, not physics).
        isDashing = true;
        LayerMask savedExclude = rb.excludeLayers;
        rb.excludeLayers = savedExclude | dashHitMask;
        hitThisDash.Clear();

        bool slammed = false;
        Vector3 impactPoint = Vector3.zero;
        Vector3 impactNormal = -dir;
        float elapsed = 0f;
        Vector3 lastPos = rb.position;

        rb.MoveRotation(Quaternion.LookRotation(dir, Vector3.up));

        while (elapsed < dashDuration && !IsDead)
        {
            if (CheckWall(dir, out RaycastHit wallHit))
            {
                slammed = true;
                impactPoint = wallHit.point;
                impactNormal = wallHit.normal;
                break;
            }

            rb.linearVelocity = new Vector3(dir.x * dashSpeed, rb.linearVelocity.y, dir.z * dashSpeed);
            DashHits(dir);

            yield return new WaitForFixedUpdate();
            elapsed += Time.fixedDeltaTime;

            // Fallback: physically stuck against something the sphere cast missed (corner, thin prop).
            float moved = FlatDistance(rb.position, lastPos);
            if (elapsed > Time.fixedDeltaTime * 2f && moved < dashSpeed * Time.fixedDeltaTime * 0.2f && TouchingWall())
            {
                slammed = true;
                impactPoint = transform.position + dir * dashWallCheckRadius + Vector3.up * dashHitHeight;
                break;
            }
            lastPos = rb.position;
        }

        rb.linearVelocity = new Vector3(0f, rb.linearVelocity.y, 0f);
        if (!IsDead) rb.excludeLayers = savedExclude;
        isDashing = false;
        InvalidatePath();

        if (IsDead) yield break;

        if (slammed)
        {
            // Wall slam: smoke + stunned (punish window).
            Vector3 n = impactNormal; n.y = 0;
            ShowVfx(VfxKind.Smoke, impactPoint, n.sqrMagnitude > 0.001f ? n.normalized : -dir);
            ShowVfx(VfxKind.Stun, transform.position, transform.forward);
            PlayAnim(AnimKind.Stunned);

            isStunned = true;
            yield return new WaitForSeconds(stunDuration);
            isStunned = false;
            HideStunEverywhere();
        }
        else
        {
            yield return new WaitForSeconds(dashRecovery);
        }

        isAttacking = false;
    }

    private bool CheckWall(Vector3 dir, out RaycastHit hit)
    {
        Vector3 origin = transform.position + Vector3.up * dashHitHeight;
        float distance = dashSpeed * Time.fixedDeltaTime + 0.05f;

        if (Physics.SphereCast(origin, dashWallCheckRadius, dir, out hit, distance, dashWallMask, QueryTriggerInteraction.Ignore))
        {
            Vector3 n = hit.normal; n.y = 0;
            if (n.sqrMagnitude < 0.001f) return false;
            return Vector3.Dot(-dir, n.normalized) >= wallSlamMinDot;
        }
        return false;
    }

    private bool TouchingWall()
    {
        Vector3 center = transform.position + Vector3.up * dashHitHeight;
        return Physics.CheckSphere(center, dashWallCheckRadius + 0.1f, dashWallMask, QueryTriggerInteraction.Ignore);
    }

    /// <summary>Damages + pushes every player / enemy touching the boss, once per dash.</summary>
    private void DashHits(Vector3 dir)
    {
        Vector3 center = transform.position + Vector3.up * dashHitHeight;
        int count = Physics.OverlapSphereNonAlloc(center, dashHitRadius, hitBuffer, dashHitMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider col = hitBuffer[i];
            if (col == null || col.transform.IsChildOf(transform)) continue;

            Player_Health player = col.GetComponentInParent<Player_Health>();
            if (player != null)
            {
                if (player.IsDead || !hitThisDash.Add(player)) continue;

                Vector3 push = PushDirection(player.transform.position, dir);
                player.TakeDamage(dashDamage, col.ClosestPoint(center), push);
                player.ApplyKnockback(push * dashPushSpeed, dashPushDuration);
                continue;
            }

            Enemy enemy = col.GetComponentInParent<Enemy>();
            if (enemy != null && enemy != this && !enemy.IsDead && hitThisDash.Add(enemy))
            {
                Vector3 push = PushDirection(enemy.transform.position, dir);
                enemy.TakeDamage(dashDamage, col.ClosestPoint(center), push);
                enemy.ApplyKnockback(push, dashPushSpeed, dashPushDuration);
            }
        }
    }

    /// <summary>Away from the boss, biased forward so victims are thrown out of its path, not into it.</summary>
    private Vector3 PushDirection(Vector3 victimPos, Vector3 dashDir)
    {
        Vector3 away = FlatDirection(transform.position, victimPos);
        if (away.sqrMagnitude < 0.001f) away = dashDir;
        Vector3 push = away + dashDir * 0.5f;
        push.y = 0;
        return push.normalized;
    }

    protected override float ModifyIncomingDamage(float damage) =>
        isStunned ? damage * stunDamageMultiplier : damage;

    protected override void OnDeath()
    {
        HideTelegraph();
        HideStun();
    }

    // ---------- Shooting helpers ----------

    private Vector3 FireOrigin() =>
        firepoint != null ? firepoint.position : transform.position + Vector3.up * 0.8f;

    private Vector3 AimDirection(float inaccuracy)
    {
        Vector3 dir = target != null ? target.position - FireOrigin() : transform.forward;
        dir.y = 0;
        if (dir.sqrMagnitude < 0.001f) dir = transform.forward;
        return Spread(dir.normalized, inaccuracy);
    }

    private static Vector3 Spread(Vector3 dir, float degrees) =>
        degrees > 0 ? Quaternion.Euler(0, Random.Range(-degrees, degrees), 0) * dir : dir;

    /// <summary>Host: real bullets here + visual copies on clients.</summary>
    private void Fire(AttackKind kind, Vector3 origin, Vector3[] dirs)
    {
        SpawnBullets(kind, origin, dirs, real: true);
        if (IsSpawned) FireVisualRpc((byte)kind, origin, dirs);
    }

    [Rpc(SendTo.NotServer)]
    private void FireVisualRpc(byte kind, Vector3 origin, Vector3[] dirs)
    {
        if (IsDead) return;
        SpawnBullets((AttackKind)kind, origin, dirs, real: false);
    }

    private void SpawnBullets(AttackKind kind, Vector3 origin, Vector3[] dirs, bool real)
    {
        bool shotgun = kind == AttackKind.Shotgun;
        Enemy_Projectile prefab = shotgun && pelletPrefab != null ? pelletPrefab : bulletPrefab;
        if (prefab == null)
        {
            Debug.LogWarning("MechBox has no bulletPrefab assigned.", this);
            return;
        }

        float speed = shotgun ? shotgunPelletSpeed : burstProjectileSpeed;
        float dmg = shotgun ? shotgunPelletDamage : burstDamage;
        float life = shotgun ? shotgunPelletLifetime : -1f;

        foreach (Vector3 dir in dirs)
        {
            Enemy_Projectile bullet = Instantiate(prefab, origin, Quaternion.LookRotation(dir));
            bullet.Launch(dir, speed, real ? dmg : 0f, gameObject, real, life);
        }
    }

    // ---------- VFX (every machine) ----------

    private void ShowVfx(VfxKind kind, Vector3 position, Vector3 forward)
    {
        SpawnVfxLocal(kind, position, forward);
        if (IsSpawned) VfxRpc((byte)kind, position, forward);
    }

    [Rpc(SendTo.NotServer)]
    private void VfxRpc(byte kind, Vector3 position, Vector3 forward) => SpawnVfxLocal((VfxKind)kind, position, forward);

    private void SpawnVfxLocal(VfxKind kind, Vector3 position, Vector3 forward)
    {
        Quaternion rot = forward.sqrMagnitude > 0.001f ? Quaternion.LookRotation(forward, Vector3.up) : Quaternion.identity;

        switch (kind)
        {
            case VfxKind.DashTelegraph:
                HideTelegraph();
                if (dashTelegraphVfx != null)
                    telegraphInstance = Instantiate(dashTelegraphVfx, transform.position, transform.rotation, transform);
                break;

            case VfxKind.Smoke:
                if (smokeVfx == null) break;
                for (int i = 0; i < Mathf.Max(1, smokeCount); i++)
                {
                    Vector2 r = Random.insideUnitCircle * (i == 0 ? 0f : smokeSpread);
                    GameObject smoke = Instantiate(smokeVfx, position + new Vector3(r.x, 0, r.y), rot);
                    if (smokeLifetime > 0) Destroy(smoke, smokeLifetime);
                }
                break;

            case VfxKind.Stun:
                HideStun();
                if (stunVfx != null)
                {
                    stunInstance = Instantiate(stunVfx, transform.position, transform.rotation, transform);
                    Destroy(stunInstance, stunDuration + 0.5f); // safety net if the "hide" message is lost
                }
                break;
        }
    }

    private void HideTelegraphEverywhere()
    {
        if (IsSpawned) HideVfxRpc((byte)VfxKind.DashTelegraph);
    }

    private void HideStunEverywhere()
    {
        HideStun();
        if (IsSpawned) HideVfxRpc((byte)VfxKind.Stun);
    }

    [Rpc(SendTo.NotServer)]
    private void HideVfxRpc(byte kind)
    {
        if ((VfxKind)kind == VfxKind.DashTelegraph) HideTelegraph();
        else if ((VfxKind)kind == VfxKind.Stun) HideStun();
    }

    private void HideTelegraph()
    {
        if (telegraphInstance != null) Destroy(telegraphInstance);
        telegraphInstance = null;
    }

    private void HideStun()
    {
        if (stunInstance != null) Destroy(stunInstance);
        stunInstance = null;
    }

    // ---------- Animation (every machine) ----------

    private void PlayAnim(AnimKind kind)
    {
        PlayAnimLocal(kind);
        if (IsSpawned) AnimRpc((byte)kind);
    }

    [Rpc(SendTo.NotServer)]
    private void AnimRpc(byte kind) => PlayAnimLocal((AnimKind)kind);

    private void PlayAnimLocal(AnimKind kind)
    {
        if (anim == null || !anim.enabled) return;

        string trigger = kind switch
        {
            AnimKind.Burst => burstTrigger,
            AnimKind.Dash => dashTrigger,
            AnimKind.Shotgun => shotgunTrigger,
            _ => stunTrigger
        };

        if (!string.IsNullOrEmpty(trigger)) anim.SetTrigger(trigger);
    }

    // ---------- Gizmos ----------

    protected override void OnDrawGizmosSelected()
    {
        base.OnDrawGizmosSelected();

        Gizmos.color = new Color(1f, 0.6f, 0f);
        Gizmos.DrawWireSphere(transform.position, shotgunMaxRange);

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, dashMaxRange);

        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(transform.position + Vector3.up * dashHitHeight, dashHitRadius);

        // Shotgun cone
        Gizmos.color = new Color(1f, 0.6f, 0f, 0.6f);
        Vector3 f = transform.forward; f.y = 0; f.Normalize();
        Vector3 left = Quaternion.Euler(0, -shotgunConeAngle * 0.5f, 0) * f;
        Vector3 right = Quaternion.Euler(0, shotgunConeAngle * 0.5f, 0) * f;
        Vector3 o = transform.position + Vector3.up * 0.5f;
        Gizmos.DrawLine(o, o + left * shotgunMaxRange);
        Gizmos.DrawLine(o, o + right * shotgunMaxRange);
    }
}
