using UnityEngine;

/// <summary>
/// One place where player weapons deal damage.
/// Hitting another player goes through Player_Health.TakeDamageFromPlayer (friendly fire,
/// sent over the network to that player's owner). Enemies get the attacker too (aggro + sent to the
/// host when online). Everything else gets a normal TakeDamage.
/// </summary>
public static class Damage_Utils
{
    public static void Apply(IDamageable target, float damage, Vector3 hitPoint, Vector3 hitDirection, GameObject attacker)
    {
        if (target == null) return;

        // Another player = friendly fire. Hitting yourself (own grenade with damageOwner) is normal damage.
        if (target is Player_Health player && player.gameObject != attacker)
            player.TakeDamageFromPlayer(damage, hitPoint, hitDirection, attacker);

        else if (target is Enemy enemy)
            enemy.TakeDamage(damage, hitPoint, hitDirection, attacker);

        else
            target.TakeDamage(damage, hitPoint, hitDirection);
    }
}
