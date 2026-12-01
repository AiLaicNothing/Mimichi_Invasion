using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What happens to a player's body when they die.
///
///  - Every machine: the body switches to the DeadBody layer (bullets, enemies and players
///    ignore it) and the Animator stops.
///  - Owner only: the body becomes a one-piece ragdoll (no bones: the whole Rigidbody tumbles,
///    launched the way the killing hit was travelling). The owner NetworkTransform syncs the
///    tumble to everyone else.
///  - Owner only: loses <see cref="moneyLostOnDeath"/> (or everything they have, if less).
///
/// Spectating is handled by Player_Spectator. Revive is not wired yet; RestoreBody() is ready for it.
/// </summary>
[RequireComponent(typeof(Player_Health))]
public class Player_Death : MonoBehaviour
{
    [Header("Penalty")]
    [Tooltip("Money lost on death. If the player has less, they lose what they have.")]
    [SerializeField, Min(0)] private int moneyLostOnDeath = 100;

    [Header("Ragdoll")]
    [Tooltip("Layer the body switches to on death.")]
    [SerializeField] private string deadBodyLayer = "DeadBody";
    [Tooltip("Layers the dead body will NOT collide with (player, living enemies, weapons).")]
    [SerializeField] private LayerMask deadBodyIgnore = (1 << 14) | (1 << 15) | (1 << 17);
    [SerializeField] private float launchForce = 6f;
    [SerializeField] private float launchUpForce = 3f;
    [SerializeField] private float launchTorque = 8f;

    /// <summary>Money actually lost on the last death (local player only).</summary>
    public int LastMoneyLost { get; private set; }

    /// <summary>(money lost) — fired on the owner's machine after the penalty is applied.</summary>
    public event Action<int> OnMoneyLost;

    private Player_Health health;
    private Player_Network network;
    private Rigidbody rb;
    private Animator anim;

    // Saved for RestoreBody (revive).
    private readonly List<(GameObject obj, int layer)> originalLayers = new List<(GameObject, int)>();
    private RigidbodyConstraints originalConstraints;
    private LayerMask originalRbExclude;
    private bool ragdolled;

    private bool IsLocalAuthority => network == null || network.IsLocalAuthority;

    private void Awake()
    {
        health = GetComponent<Player_Health>();
        network = GetComponent<Player_Network>();
        rb = GetComponent<Rigidbody>();
        anim = GetComponentInChildren<Animator>();
    }

    private void OnEnable() => health.OnDied += HandleDied;
    private void OnDisable() => health.OnDied -= HandleDied;

    private void HandleDied()
    {
        BecomeRagdoll();

        if (!IsLocalAuthority) return;

        LastMoneyLost = Economy_Manager.Instance != null ? Economy_Manager.Instance.LoseMoney(moneyLostOnDeath) : 0;
        OnMoneyLost?.Invoke(LastMoneyLost);
    }

    private void BecomeRagdoll()
    {
        if (ragdolled) return;
        ragdolled = true;

        originalLayers.Clear();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            originalLayers.Add((t.gameObject, t.gameObject.layer));

        originalConstraints = rb != null ? rb.constraints : RigidbodyConstraints.None;
        originalRbExclude = rb != null ? rb.excludeLayers : (LayerMask)0;

        if (anim != null) anim.enabled = false;

        int layer = LayerMask.NameToLayer(deadBodyLayer);
        if (layer >= 0) SetLayerRecursive(gameObject, layer);
        else Debug.LogWarning($"Layer '{deadBodyLayer}' does not exist. Add it in Tags & Layers.", this);

        foreach (Collider col in GetComponentsInChildren<Collider>())
            col.excludeLayers = deadBodyIgnore;

        if (rb == null) return;
        rb.excludeLayers = deadBodyIgnore;

        if (!IsLocalAuthority) return;

        rb.isKinematic = false;
        rb.constraints = RigidbodyConstraints.None;
        rb.linearVelocity = Vector3.zero;

        // Launched the way the bullet was travelling = away from the shooter.
        Vector3 dir = health.LastHitDirection.sqrMagnitude > 0.001f ? health.LastHitDirection : -transform.forward;
        dir.y = 0;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : -transform.forward;

        rb.AddForce(dir * launchForce + Vector3.up * launchUpForce, ForceMode.Impulse);

        // Tumble backwards (rotate around the axis perpendicular to the launch) + some randomness.
        Vector3 tumbleAxis = Vector3.Cross(Vector3.up, dir);
        rb.AddTorque((tumbleAxis + UnityEngine.Random.insideUnitSphere * 0.5f) * launchTorque, ForceMode.Impulse);
    }

    /// <summary>
    /// Undo the ragdoll (for revive): stand up, back on the Player layer.
    /// Call on every machine; health must be restored separately.
    /// </summary>
    public void RestoreBody()
    {
        if (!ragdolled) return;
        ragdolled = false;

        foreach ((GameObject obj, int layer) in originalLayers)
            if (obj != null) obj.layer = layer;
        foreach (Collider col in GetComponentsInChildren<Collider>())
            col.excludeLayers = 0;

        if (anim != null) anim.enabled = true;
        if (rb == null) return;

        rb.excludeLayers = originalRbExclude;
        if (IsLocalAuthority)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.constraints = originalConstraints;
            transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        }
    }

    private static void SetLayerRecursive(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform) SetLayerRecursive(child.gameObject, layer);
    }
}
