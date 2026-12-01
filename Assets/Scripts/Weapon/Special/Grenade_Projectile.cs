using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Grenade fired by Basic_Launcher. Flies straight (with a small visual arc), sweeps a sphere
/// each frame so it never tunnels, and explodes on the first thing it touches or when it has
/// travelled its max distance. The explosion damages every IDamageable in the radius once,
/// with linear falloff from the centre.
/// </summary>
public class Grenade_Projectile : MonoBehaviour
{
    public struct LaunchParams
    {
        public Vector3 direction;
        public float speed;
        public float maxDistance;
        public float damage;
        public float radius;
        public float falloff;
        public LayerMask hitMask;
        public GameObject owner;
        public bool damageOwner;
        /// <summary>Copy of another player's grenade: flies and explodes, but deals no damage.</summary>
        public bool visualOnly;
    }

    [SerializeField] private float collisionRadius = 0.2f;
    [Tooltip("Peak height of the visual arc. Only the model moves up; collision stays at muzzle height.")]
    [SerializeField] private float arcHeight = 0.75f;
    [Tooltip("Optional child holding the model, raised along the arc. Leave empty to skip the arc.")]
    [SerializeField] private Transform visual;
    [Tooltip("Spawned at the explosion point. Optional.")]
    [SerializeField] private GameObject explosionVfx;
    [SerializeField] private AudioClip explosionSfx;

    private LaunchParams p;
    private float travelled;
    private bool launched;
    private bool exploded;

    public void Launch(LaunchParams launchParams)
    {
        p = launchParams;
        p.direction = p.direction.normalized;
        launched = true;
    }

    private void Update()
    {
        if (!launched || exploded) return;

        float step = p.speed * Time.deltaTime;
        if (travelled + step >= p.maxDistance) step = p.maxDistance - travelled;

        if (Physics.SphereCast(transform.position, collisionRadius, p.direction, out RaycastHit hit, step, p.hitMask, QueryTriggerInteraction.Ignore)
            && !IsOwner(hit.collider))
        {
            transform.position += p.direction * hit.distance;
            Explode(transform.position);
            return;
        }

        transform.position += p.direction * step;
        travelled += step;

        if (visual != null && p.maxDistance > 0f)
        {
            float t = travelled / p.maxDistance;
            visual.localPosition = Vector3.up * (arcHeight * 4f * t * (1f - t));
        }

        if (travelled >= p.maxDistance) Explode(transform.position);
    }

    private void Explode(Vector3 center)
    {
        if (exploded) return;
        exploded = true;

        Collider[] hits = p.visualOnly
            ? System.Array.Empty<Collider>()
            : Physics.OverlapSphere(center, p.radius, p.hitMask, QueryTriggerInteraction.Ignore);
        var damaged = new HashSet<IDamageable>();

        foreach (Collider col in hits)
        {
            if (!p.damageOwner && IsOwner(col)) continue;

            IDamageable damageable = col.GetComponentInParent<IDamageable>();
            if (damageable == null || !damaged.Add(damageable)) continue;

            Vector3 closest = col.ClosestPoint(center);
            float distance = Vector3.Distance(center, closest);
            float finalDamage = p.damage * (1f - p.falloff * Mathf.Clamp01(distance / p.radius));

            Vector3 pushDir = col.bounds.center - center;
            pushDir.y = 0f;
            pushDir = pushDir.sqrMagnitude > 0.0001f ? pushDir.normalized : p.direction;

            Damage_Utils.Apply(damageable, finalDamage, closest, pushDir, p.owner);
        }

        if (explosionVfx != null) Instantiate(explosionVfx, center, Quaternion.identity);
        if (explosionSfx != null) AudioSource.PlayClipAtPoint(explosionSfx, center);

        DebugDrawExplosion(center);
        Destroy(gameObject);
    }

    private bool IsOwner(Collider col) =>
        p.owner != null && col.transform.IsChildOf(p.owner.transform);

    private void DebugDrawExplosion(Vector3 center)
    {
        const int segments = 24;
        for (int i = 0; i < segments; i++)
        {
            float a0 = i * Mathf.PI * 2f / segments;
            float a1 = (i + 1) * Mathf.PI * 2f / segments;
            Vector3 v0 = center + new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * p.radius;
            Vector3 v1 = center + new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * p.radius;
            Debug.DrawLine(v0, v1, Color.red, 0.5f);
        }
    }

    /// <summary>Fallback grenade (small dark sphere) when the launcher has no prefab assigned.</summary>
    public static Grenade_Projectile CreateDefault(Vector3 position, Vector3 direction)
    {
        var root = new GameObject("Grenade");
        root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));

        GameObject model = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(model.GetComponent<Collider>());
        model.transform.SetParent(root.transform, false);
        model.transform.localScale = Vector3.one * 0.3f;
        Renderer r = model.GetComponent<Renderer>();
        if (r != null) r.material.color = new Color(0.2f, 0.25f, 0.15f);

        var grenade = root.AddComponent<Grenade_Projectile>();
        grenade.visual = model.transform;
        return grenade;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, collisionRadius);
    }
}