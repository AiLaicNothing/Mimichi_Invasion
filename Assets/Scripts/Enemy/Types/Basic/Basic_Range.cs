using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Get close until it get line of sight
/// It runs away if too close
/// </summary>
public class Basic_Range : Enemy
{
    [Header("Ranged")]
    [SerializeField] private Transform firepoint;
    [SerializeField] private Enemy_Projectile bulletPrefab;
    [SerializeField] private float projectileSpeed = 12f;
    [Tooltip("Pause before firing so the player sees the shot coming.")]
    [SerializeField] private float aimTime = 0.3f;
    [Tooltip("Random deviation in degrees.")]
    [SerializeField] private float inaccuracy = 3f;

    [Header("Spacing")]
    [Tooltip("If the player is closer than this, walk backwards. 0 = never retreat.")]
    [SerializeField] private float retreatDistance = 4f;

    private void Reset()
    {
        attackRange = 10f;
        timeBtwAttack = 1.5f;
    }

    protected override bool CanAttack()
    {
        // Too close: prefer to back off instead of standing still.
        if (retreatDistance > 0 && DistanceToTarget < retreatDistance) return false;
        return base.CanAttack();
    }

    protected override Vector3 GetDesiredMoveDirection()
    {
        if (retreatDistance > 0 && DistanceToTarget < retreatDistance)
            return GetPathDirection(transform.position - DirectionToTarget() * 3f);

        return base.GetDesiredMoveDirection();
    }

    protected override void Attack()
    {
        StartCoroutine(ShootRoutine());
    }

    private IEnumerator ShootRoutine()
    {
        isAttacking = true;
        yield return new WaitForSeconds(aimTime);

        if (!IsDead && target != null) Shoot();

        isAttacking = false;
    }

    private void Shoot()
    {
        if (bulletPrefab == null)
        {
            Debug.LogWarning("Basic_Range has no bulletPrefab assigned.", this);
            return;
        }

        Vector3 origin = firepoint != null ? firepoint.position : transform.position + Vector3.up * 0.5f;

        Vector3 dir = target.position - origin;
        dir.y = 0;
        dir = Quaternion.Euler(0, Random.Range(-inaccuracy, inaccuracy), 0) * dir.normalized;

        Enemy_Projectile bullet = Instantiate(bulletPrefab, origin, Quaternion.LookRotation(dir));
        bullet.Launch(dir, projectileSpeed, damage, gameObject);

        if (IsSpawned) ShootVisualRpc(origin, dir);
    }

    //Shoot a fake bullet, only visually for the clients, the bullets of host are the real ones
    [Rpc(SendTo.NotServer)]
    private void ShootVisualRpc(Vector3 origin, Vector3 dir)
    {
        if (bulletPrefab == null || IsDead) return;

        Enemy_Projectile bullet = Instantiate(bulletPrefab, origin, Quaternion.LookRotation(dir));
        bullet.Launch(dir, projectileSpeed, 0f, gameObject, dealsDamage: false);
    }
}
