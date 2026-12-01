using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Sniper: one high-damage, near-perfect-accuracy shot that pierces through enemies.
/// The bullet keeps going after each enemy it hits (losing some damage each time) and
/// stops at the first solid, non-damageable surface (walls, ground) or after maxPierce hits.
/// Weapon_Data.damage is the damage dealt to the FIRST target.
/// </summary>
public class Basic_Sniper : Weapon
{
    [Header("Sniper")]
    [Tooltip("How many targets one shot can hit in a row. 1 = no piercing.")]
    [Min(1)]
    [SerializeField] private int maxPierce = 3;
    [Tooltip("Fraction of damage kept after each target. 0.75 = the 2nd target takes 75%, the 3rd 56%...")]
    [Range(0f, 1f)]
    [SerializeField] private float damageKeptPerPierce = 0.75f;

    private static readonly RaycastHit[] hitBuffer = new RaycastHit[32];

    protected override void Fire(Vector3 direction, LayerMask hitMask)
    {
        direction = ApplySpread(direction, data.spreadAngle).normalized;

        Vector3 origin = FirePoint.position;
        float range = data.range;
        Vector3 endPoint = origin + direction * range;

        int count = Physics.RaycastNonAlloc(origin, direction, hitBuffer, range, hitMask, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hitBuffer, 0, count, RaycastHitDistanceComparer.Instance);

        var alreadyHit = new HashSet<IDamageable>();
        float damage = data.damage;
        int pierced = 0;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hitBuffer[i];

            if (owner != null && hit.collider.transform.IsChildOf(owner.transform)) continue;

            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();

            // Solid surface: the bullet stops here.
            if (damageable == null)
            {
                endPoint = hit.point;
                break;
            }

            // Several colliders on the same enemy only count once.
            if (!alreadyHit.Add(damageable)) continue;

            Damage_Utils.Apply(damageable, damage, hit.point, direction, owner);
            damage *= damageKeptPerPierce;
            pierced++;

            if (pierced >= maxPierce)
            {
                endPoint = hit.point;
                break;
            }
        }

        Debug.DrawLine(origin, endPoint, Color.cyan, 0.2f);
        SpawnTrail(origin, endPoint);
    }

    private class RaycastHitDistanceComparer : IComparer<RaycastHit>
    {
        public static readonly RaycastHitDistanceComparer Instance = new RaycastHitDistanceComparer();
        public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
    }
}
