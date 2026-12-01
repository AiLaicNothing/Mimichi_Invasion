using System;
using System.Collections.Generic;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.AI;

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

    [Header("Revive")]
    [Tooltip("How far to look for walkable ground around the body when standing back up.")]
    [SerializeField] private float reviveGroundSearch = 4f;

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
    private float pivotHeight = 1f; // transform.position.y - feet, measured standing

    private bool IsLocalAuthority => network == null || network.IsLocalAuthority;

    private void Awake()
    {
        health = GetComponent<Player_Health>();
        network = GetComponent<Player_Network>();
        rb = GetComponent<Rigidbody>();
        anim = GetComponentInChildren<Animator>();

        // Measured while standing, so revive puts the feet back on the ground.
        Collider body = GetComponent<Collider>();
        if (body != null)
        {
            float h = transform.position.y - body.bounds.min.y;
            if (h > 0.05f) pivotHeight = h;
        }
    }

    private void OnEnable()
    {
        health.OnDied += HandleDied;
        health.OnRevived += HandleRevived;
    }

    private void OnDisable()
    {
        health.OnDied -= HandleDied;
        health.OnRevived -= HandleRevived;
    }

    private void HandleRevived() => RestoreBody();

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
        if (!IsLocalAuthority) return; // remote copies get the new pose from the NetworkTransform

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.constraints = originalConstraints;

        // Stand up where the body lies, feet on walkable ground, facing the same way.
        Vector3 forward = transform.forward;
        forward.y = 0f;
        Quaternion rot = forward.sqrMagnitude > 0.001f ? Quaternion.LookRotation(forward) : Quaternion.identity;
        Vector3 pos = GetStandPosition(transform.position);

        rb.position = pos;
        rb.rotation = rot;
        transform.SetPositionAndRotation(pos, rot);

        // Snap for everyone instead of sliding from the corpse.
        if (network != null && network.IsSpawned && TryGetComponent(out NetworkTransform nt))
            nt.Teleport(pos, rot, transform.localScale);
    }

    private Vector3 GetStandPosition(Vector3 from)
    {
        if (NavMesh.SamplePosition(from, out NavMeshHit hit, reviveGroundSearch, NavMesh.AllAreas))
            return hit.position + Vector3.up * pivotHeight;

        if (Physics.Raycast(from + Vector3.up * 2f, Vector3.down, out RaycastHit ground, 10f, ~deadBodyIgnore, QueryTriggerInteraction.Ignore))
            return ground.point + Vector3.up * pivotHeight;

        return from + Vector3.up * pivotHeight;
    }

    private static void SetLayerRecursive(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform) SetLayerRecursive(child.gameObject, layer);
    }
}
