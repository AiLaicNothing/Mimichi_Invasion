using System;
using System.Globalization;
using Unity.Netcode;
using Unity.Services.Qos.V2.Models;
using UnityEngine;

public class Player_Health : NetworkBehaviour, IDamageable
{
    [SerializeField] private float maxHealth = 100f;

    [Header("Friendly Fire")]
    [Tooltip("Can players hurt each other?")]
    [SerializeField] private bool friendlyFire = true;
    [Tooltip("Damage multiplier for hits coming from another player. 1 = full damage.")]
    [SerializeField, Min(0f)] private float friendlyFireMultiplier = 1f;

    private readonly NetworkVariable<float> netHealth = new NetworkVariable<float>(
        100f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    private float currentHealth;
    private float invulnerableUntil;

    public bool IsDead => currentHealth <= 0;
    public bool IsInvulnerable => Time.time < invulnerableUntil;
    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public bool FriendlyFire => friendlyFire;

    public Vector3 LastHitDirection { get; private set; }
    public ulong LastAttackerId { get; private set; } = ulong.MaxValue;

    public event Action<float, float> OnHealthChanged;
    public event Action OnDied;
    public event Action OnRevived;

    [Header("Revive")]
    [Tooltip("Seconds of invulnerability after being revived.")]
    [SerializeField, Min(0f)] private float reviveInvulnerability = 2f;

    private bool IsLocalAuthority => !IsSpawned || IsOwner;

    private void Awake()
    {
        currentHealth = maxHealth;
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner) netHealth.Value = currentHealth;
        else SetHealth(netHealth.Value);

        netHealth.OnValueChanged += HandleNetHealthChanged;
    }

    public override void OnNetworkDespawn()
    {
        netHealth.OnValueChanged -= HandleNetHealthChanged;
    }

    public void SetInvulnerable(float duration)
    {
        invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + duration);
    }

    // ------------------------------------------------------------------ damage from enemies / world

    public void TakeDamage(float damage) => TakeDamage(damage, transform.position, Vector3.zero);

    public void TakeDamage(float damage, Vector3 hitPoint, Vector3 hitDirection)
    {
        if (damage <= 0) return;

        if (IsLocalAuthority)
        {
            ApplyDamage(damage, hitDirection, ulong.MaxValue);
        }
        else if (IsServer)
        {
            DamageOwnerRpc(damage, hitDirection, ulong.MaxValue);
        }
    }

    // ------------------------------------------------------------------ knockback (boss dash, explosions...)

    // Pushes this player. Call from anywhere: the owner applies it, the host forwards it to the owner.
    // Ignored while dead or invulnerable

    public void ApplyKnockback(Vector3 velocity, float duration)
    {
        if (duration <= 0f || velocity.sqrMagnitude < 0.0001f) return;

        if (IsLocalAuthority) ApplyKnockbackLocal(velocity, duration);
        else if (IsServer) KnockbackOwnerRpc(velocity, duration);
    }

    [Rpc(SendTo.Owner)]
    private void KnockbackOwnerRpc(Vector3 velocity, float duration) => ApplyKnockbackLocal(velocity, duration);

    private void ApplyKnockbackLocal(Vector3 velocity, float duration)
    {
        if (IsDead || IsInvulnerable) return;
        if (TryGetComponent(out Player_Controller controller)) controller.ApplyKnockback(velocity, duration);
    }

    // Friendly Fire

    public void TakeDamageFromPlayer(float damage, Vector3 hitPoint, Vector3 hitDirection, GameObject attacker)
    {
        if (!friendlyFire || damage <= 0) return;
        damage *= friendlyFireMultiplier;

        ulong attackerId = ulong.MaxValue;
        if (attacker != null && attacker.TryGetComponent(out NetworkObject attackerNet) && attackerNet.IsSpawned)
            attackerId = attackerNet.OwnerClientId;

        if (IsLocalAuthority) ApplyDamage(damage, hitDirection, attackerId);
        else DamageOwnerRpc(damage, hitDirection, attackerId);
    }

    [Rpc(SendTo.Owner)]
    private void DamageOwnerRpc(float damage, Vector3 hitDirection, ulong attackerId)
    {
        ApplyDamage(damage, hitDirection, attackerId);
    }


    private void ApplyDamage(float damage, Vector3 hitDirection, ulong attackerId)
    {
        if (IsDead || IsInvulnerable) return;

        if (hitDirection.sqrMagnitude > 0.001f) LastHitDirection = hitDirection.normalized;
        LastAttackerId = attackerId;

        SetHealthAuthority(Mathf.Max(0, currentHealth - damage));
    }

    public void Heal(float amount)
    {
        if (IsDead || amount <= 0) return;

        if (IsLocalAuthority) SetHealthAuthority(Mathf.Min(maxHealth, currentHealth + amount));
        else HealOwnerRpc(amount);
    }

    [Rpc(SendTo.Owner)]
    private void HealOwnerRpc(float amount) => Heal(amount);

    public void Revive(float healthFraction)
    {
        if (!IsDead) return;
        float hp = Mathf.Max(1f, maxHealth * Mathf.Clamp01(healthFraction));

        if (IsLocalAuthority) ReviveLocal(hp);
        else if (IsServer) ReviveOwnerRpc(hp);
    }

    [Rpc(SendTo.Owner)]
    private void ReviveOwnerRpc(float hp) => ReviveLocal(hp);

    private void ReviveLocal(float hp)
    {
        if (!IsDead) return;
        LastHitDirection = Vector3.zero;
        LastAttackerId = ulong.MaxValue;
        SetInvulnerable(reviveInvulnerability);
        SetHealthAuthority(hp);
    }

    private void SetHealthAuthority(float value)
    {
        if (IsSpawned) netHealth.Value = value; // replicated to everyone else
        SetHealth(value);
    }

    private void HandleNetHealthChanged(float previous, float current)
    {
        if (IsOwner) return; // owner already applied it locally
        SetHealth(current);
    }

    private void SetHealth(float value)
    {
        bool wasDead = IsDead;
        currentHealth = value;
        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        if (!wasDead && IsDead) OnDead();
        else if (wasDead && !IsDead) OnRevived?.Invoke();
    }

    private void OnDead()
    {
        Debug.Log($"{name} died");
        OnDied?.Invoke();
    }
}