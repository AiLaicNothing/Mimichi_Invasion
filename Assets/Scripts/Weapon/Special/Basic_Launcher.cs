using UnityEngine;

/// <summary>
/// Grenade launcher: each shot launches a Grenade_Projectile that explodes on impact
/// (or when it reaches Weapon_Data.range), damaging everything in its blast radius.
/// Weapon_Data.damage is the damage at the centre of the explosion.
/// </summary>
public class Basic_Launcher : Weapon
{
    [Header("Launcher")]
    [Tooltip("Prefab with a Grenade_Projectile component. If empty, a plain sphere grenade is created at runtime.")]
    [SerializeField] private Grenade_Projectile projectilePrefab;
    [SerializeField] private float projectileSpeed = 18f;

    [Header("Explosion")]
    [SerializeField] private float explosionRadius = 3.5f;
    [Tooltip("Fraction of damage lost at the edge of the blast. 0.6 = 40% damage at the edge.")]
    [Range(0f, 1f)]
    [SerializeField] private float explosionFalloff = 0.6f;
    [Tooltip("Can the player hurt themselves with their own grenades?")]
    [SerializeField] private bool damageOwner = false;

    protected override void Fire(Vector3 direction, LayerMask hitMask)
    {
        direction = ApplySpread(direction, data.spreadAngle).normalized;
        RecordShot(FirePoint.position + direction * data.range);
        Launch(FirePoint.position, direction, hitMask, false);
    }

    /// <summary>Another player fired: launch a harmless copy so we see it fly and explode.</summary>
    public override void PlayRemoteShot(Vector3 origin, Vector3[] ends, LayerMask hitMask)
    {
        PlayShootSfx();
        if (ends == null) return;

        foreach (Vector3 end in ends)
        {
            Vector3 dir = end - origin;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) continue;
            Launch(origin, dir.normalized, hitMask, true);
        }
    }

    private void Launch(Vector3 origin, Vector3 direction, LayerMask hitMask, bool visualOnly)
    {
        Grenade_Projectile grenade = projectilePrefab != null
            ? Instantiate(projectilePrefab, origin, Quaternion.LookRotation(direction))
            : Grenade_Projectile.CreateDefault(origin, direction);

        grenade.Launch(new Grenade_Projectile.LaunchParams
        {
            direction = direction,
            speed = projectileSpeed,
            maxDistance = data.range,
            damage = data.damage,
            radius = explosionRadius,
            falloff = explosionFalloff,
            hitMask = hitMask,
            owner = owner,
            damageOwner = damageOwner,
            visualOnly = visualOnly,
        });
    }
}