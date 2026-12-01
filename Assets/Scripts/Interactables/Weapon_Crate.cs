using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Pay with E to get a random weapon. The weapon appears on top of the crate
/// and ANYONE can pick it up with E. The crate is locked while it opens and while its weapon is
/// still on top. If nobody takes it within <see cref="ejectDelay"/> seconds, the weapon is thrown
/// next to the crate (still up for grabs) and the crate unlocks.
/// Needs a Collider so Player_Interaction can find it.
///
/// Multiplayer (needs a NetworkObject on the crate):
///  - The HOST decides everything: one purchase at a time (a second buyer at the same moment is
///    refunded), which weapon is rolled, where it is thrown, and who picks it up (first E wins).
///  - Every machine shows the same weapon; when someone picks it up the others' copies vanish.
/// Offline it works the same, locally.
/// </summary>
public class Weapon_Crate : NetworkBehaviour, IInteractable, IPickupGate
{
    [Serializable]
    public class WeaponEntry
    {
        public Weapon prefab;
        [Tooltip("Relative chance. 2 = twice as common as 1. 0 = never rolled.")]
        public float weight = 1f;
    }

    private enum CrateState : byte { Idle, Opening, WeaponOnTop }

    [SerializeField] private int cost = 500;
    [SerializeField] private WeaponEntry[] weapons;
    [Tooltip("Where the weapon appears. Defaults to 1 unit above the crate.")]
    [SerializeField] private Transform spawnPoint;
    [Tooltip("Don't roll the same weapon type the buyer is holding (if there's another option).")]
    [SerializeField] private bool avoidCurrentWeapon = true;
    [Tooltip("Delay between paying and the weapon appearing (time for an opening animation/sound).")]
    [SerializeField] private float openDelay = 0.5f;

    [Header("Eject (weapon not picked up)")]
    [Tooltip("Seconds the weapon stays on top before being thrown next to the crate. 0 = never.")]
    [SerializeField, Min(0f)] private float ejectDelay = 15f;
    [Tooltip("How far from the crate it lands (min / max).")]
    [SerializeField] private Vector2 ejectDistance = new Vector2(1.5f, 2.5f);
    [SerializeField] private float ejectArcHeight = 1.2f;
    [SerializeField] private float ejectDuration = 0.5f;
    [Tooltip("Where the weapon can land.")]
    [SerializeField] private LayerMask groundMask = 1 << 8;
    [Tooltip("Walls the throw must not go through.")]
    [SerializeField] private LayerMask wallMask = 1 << 9;

    [Header("Feedback (optional)")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip buySfx;
    [SerializeField] private AudioClip deniedSfx;

    /// <summary>Fired when the crate is bought (animations, VFX). Fired on every machine.</summary>
    public event Action OnOpened;
    /// <summary>Fired when an unclaimed weapon is thrown off the crate. Fired on every machine.</summary>
    public event Action OnEjected;

    // Replicated (host writes).
    private readonly NetworkVariable<CrateState> netState = new NetworkVariable<CrateState>(CrateState.Idle);

    // Weapons rolled by this crate that are still lying in the world (same ids on every machine).
    private readonly Dictionary<int, Weapon> looseWeapons = new Dictionary<int, Weapon>();
    private readonly Dictionary<Weapon, int> looseIds = new Dictionary<Weapon, int>();
    private readonly HashSet<int> pickupRequested = new HashSet<int>(); // we pressed E, waiting for the host

    // Host / offline bookkeeping.
    private readonly HashSet<int> available = new HashSet<int>();
    private int nextId;
    private int topId = -1;               // weapon currently sitting on the crate
    private Coroutine hostRoutine;

    private bool purchasePending;         // we paid and are waiting for the host's answer
    private CrateState offlineState = CrateState.Idle;

    private bool Online => IsSpawned;
    private CrateState State => Online ? netState.Value : offlineState;

    // ------------------------------------------------------------------ IInteractable (the crate)

    public string GetPrompt(GameObject interactor) => $"Random weapon ({cost})";

    public bool CanInteract(GameObject interactor) => State == CrateState.Idle && !purchasePending;

    public void Interact(GameObject interactor)
    {
        if (!CanInteract(interactor)) return;

        Economy_Manager economy = Economy_Manager.Instance;
        if (economy == null)
        {
            Debug.LogWarning("Weapon_Crate: no Economy_Manager in the scene.", this);
            return;
        }

        if (!economy.TrySpend(cost))
        {
            Play(deniedSfx);
            return;
        }

        int currentIndex = GetCurrentWeaponIndex(interactor);

        if (!Online)
        {
            HostBeginOpen(currentIndex, NetworkManager.ServerClientId);
            return;
        }

        // Money is per player (local wallet): we paid, now ask the host for the crate.
        purchasePending = true;
        RequestOpenRpc(currentIndex);
    }

    // ------------------------------------------------------------------ IPickupGate (its weapons)

    public bool CanPickup(Weapon weapon, GameObject interactor) =>
        !looseIds.TryGetValue(weapon, out int id) || !pickupRequested.Contains(id);

    public bool TryHandlePickup(Weapon weapon, GameObject interactor)
    {
        if (!looseIds.TryGetValue(weapon, out int id)) return false; // not ours anymore: normal pickup

        if (!Online)
        {
            HostPickup(id, NetworkManager.ServerClientId);
            return true;
        }

        if (pickupRequested.Add(id)) RequestPickupRpc(id);
        return true;
    }

    // ------------------------------------------------------------------ network lifecycle

    public override void OnNetworkDespawn()
    {
        if (hostRoutine != null) StopCoroutine(hostRoutine);
        hostRoutine = null;
    }

    // ------------------------------------------------------------------ requests (client -> host)

    [Rpc(SendTo.Server)]
    private void RequestOpenRpc(int currentWeaponIndex, RpcParams rpcParams = default)
    {
        ulong buyer = rpcParams.Receive.SenderClientId;

        // Someone else got there first: give the money back.
        if (netState.Value != CrateState.Idle)
        {
            PurchaseResultRpc(false, cost, RpcTarget.Single(buyer, RpcTargetUse.Temp));
            return;
        }

        HostBeginOpen(currentWeaponIndex, buyer);
    }

    [Rpc(SendTo.Server)]
    private void RequestPickupRpc(int id, RpcParams rpcParams = default)
    {
        ulong picker = rpcParams.Receive.SenderClientId;

        // Already taken by someone faster.
        if (!available.Contains(id))
        {
            PickupDeniedRpc(id, RpcTarget.Single(picker, RpcTargetUse.Temp));
            return;
        }

        HostPickup(id, picker);
    }

    // ------------------------------------------------------------------ host / offline logic

    private void HostBeginOpen(int currentWeaponIndex, ulong buyer)
    {
        SetState(CrateState.Opening);

        if (Online)
        {
            PurchaseResultRpc(true, 0, RpcTarget.Single(buyer, RpcTargetUse.Temp));
            OpenedRpc();
        }
        else
        {
            PlayOpened();
        }

        if (hostRoutine != null) StopCoroutine(hostRoutine);
        hostRoutine = StartCoroutine(HostOpen(currentWeaponIndex, buyer));
    }

    private IEnumerator HostOpen(int currentWeaponIndex, ulong buyer)
    {
        yield return new WaitForSeconds(openDelay);

        int index = PickWeaponIndex(currentWeaponIndex);
        if (index < 0)
        {
            Debug.LogWarning("Weapon_Crate has no weapons configured (or every weight is 0). Refunding.", this);
            if (Online) PurchaseResultRpc(false, cost, RpcTarget.Single(buyer, RpcTargetUse.Temp));
            else if (Economy_Manager.Instance != null) Economy_Manager.Instance.AddMoney(cost);
            SetState(CrateState.Idle);
            hostRoutine = null;
            yield break;
        }

        int id = nextId++;
        available.Add(id);
        topId = id;
        SetState(CrateState.WeaponOnTop);

        if (Online) SpawnWeaponRpc(id, index);
        else SpawnLocal(id, index);

        if (ejectDelay <= 0f)
        {
            hostRoutine = null;
            yield break;
        }

        float t = 0f;
        while (topId == id && t < ejectDelay)
        {
            t += Time.deltaTime;
            yield return null;
        }

        hostRoutine = null;
        if (topId != id) yield break; // picked up in time

        // Nobody took it: throw it next to the crate and free the crate.
        Vector3 landing = FindLandingPoint();
        topId = -1;
        SetState(CrateState.Idle);

        if (Online) EjectRpc(id, landing);
        else EjectLocal(id, landing);
    }

    private void HostPickup(int id, ulong picker)
    {
        if (!available.Remove(id)) return;

        if (topId == id)
        {
            topId = -1;
            SetState(CrateState.Idle); // crate is free again
        }

        if (Online) PickedUpRpc(id, picker);
        else GiveLocal(id, true);
    }

    private void SetState(CrateState state)
    {
        if (Online) netState.Value = state;
        else offlineState = state;
    }

    /// <summary>Random spot around the crate, on the ground and not behind a wall.</summary>
    private Vector3 FindLandingPoint()
    {
        Vector3 center = transform.position;
        Vector3 eye = center + Vector3.up * 0.5f;
        float startAngle = UnityEngine.Random.Range(0f, 360f);

        for (int i = 0; i < 8; i++)
        {
            float angle = (startAngle + i * 45f) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            float dist = UnityEngine.Random.Range(ejectDistance.x, ejectDistance.y);
            Vector3 target = center + dir * dist;

            // Don't throw it through a wall.
            if (Physics.Raycast(eye, dir, dist + 0.3f, wallMask, QueryTriggerInteraction.Ignore)) continue;

            if (Physics.Raycast(target + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 10f, groundMask, QueryTriggerInteraction.Ignore))
                return hit.point;
        }

        // Fallback: in front of the crate, at its base.
        Vector3 front = center + transform.forward * ejectDistance.x;
        if (Physics.Raycast(front + Vector3.up * 3f, Vector3.down, out RaycastHit h, 10f, groundMask, QueryTriggerInteraction.Ignore))
            return h.point;
        return new Vector3(front.x, center.y, front.z);
    }

    // ------------------------------------------------------------------ host -> clients

    [Rpc(SendTo.SpecifiedInParams)]
    private void PurchaseResultRpc(bool accepted, int refund, RpcParams rpcParams = default)
    {
        purchasePending = false;
        if (accepted) return;

        if (refund > 0 && Economy_Manager.Instance != null) Economy_Manager.Instance.AddMoney(refund);
        Play(deniedSfx);
    }

    [Rpc(SendTo.Everyone)]
    private void OpenedRpc() => PlayOpened();

    [Rpc(SendTo.Everyone)]
    private void SpawnWeaponRpc(int id, int index) => SpawnLocal(id, index);

    [Rpc(SendTo.Everyone)]
    private void EjectRpc(int id, Vector3 landing) => EjectLocal(id, landing);

    [Rpc(SendTo.Everyone)]
    private void PickedUpRpc(int id, ulong picker) =>
        GiveLocal(id, picker == NetworkManager.LocalClientId);

    [Rpc(SendTo.SpecifiedInParams)]
    private void PickupDeniedRpc(int id, RpcParams rpcParams = default) => pickupRequested.Remove(id);

    // ------------------------------------------------------------------ every machine

    private void PlayOpened()
    {
        Play(buySfx);
        OnOpened?.Invoke();
    }

    private void SpawnLocal(int id, int index)
    {
        if (index < 0 || weapons == null || index >= weapons.Length || weapons[index].prefab == null) return;

        Vector3 pos = spawnPoint != null ? spawnPoint.position : transform.position + Vector3.up;
        Weapon w = Instantiate(weapons[index].prefab, pos, Quaternion.identity);
        w.PickupGate = this;

        looseWeapons[id] = w;
        looseIds[w] = id;
    }

    private void EjectLocal(int id, Vector3 landing)
    {
        if (looseWeapons.TryGetValue(id, out Weapon w) && w != null && !w.IsEquipped)
            w.LaunchTo(landing, ejectDuration, ejectArcHeight);

        OnEjected?.Invoke();
    }

    /// <summary>Weapon <paramref name="id"/> was picked up: equip it if it's us, otherwise remove our copy.</summary>
    private void GiveLocal(int id, bool toLocalPlayer)
    {
        pickupRequested.Remove(id);
        if (!looseWeapons.TryGetValue(id, out Weapon w)) return;

        looseWeapons.Remove(id);
        if (w == null) return;
        looseIds.Remove(w);
        w.PickupGate = null; // from now on it's a normal weapon

        Player_Weapons picker = toLocalPlayer && Player_Network.Local != null ? Player_Network.Local.Weapons : null;
        if (picker != null) picker.Equip(w);
        else Destroy(w.gameObject);
    }

    // ------------------------------------------------------------------ rolling

    /// <summary>Index (in weapons) of an entry with the same weapon the player holds, or -1.</summary>
    private int GetCurrentWeaponIndex(GameObject interactor)
    {
        if (!avoidCurrentWeapon || interactor == null || weapons == null) return -1;

        Player_Weapons pw = interactor.GetComponent<Player_Weapons>();
        if (pw == null || pw.CurrentWeapon == null) return -1;

        Weapon_Data current = pw.CurrentWeapon.Data;
        for (int i = 0; i < weapons.Length; i++)
            if (weapons[i] != null && weapons[i].prefab != null && weapons[i].prefab.Data == current) return i;

        return -1;
    }

    private int PickWeaponIndex(int currentWeaponIndex)
    {
        Weapon_Data exclude = weapons != null && currentWeaponIndex >= 0 && currentWeaponIndex < weapons.Length &&
                              weapons[currentWeaponIndex].prefab != null
            ? weapons[currentWeaponIndex].prefab.Data
            : null;

        int result = Roll(exclude);
        return result >= 0 ? result : Roll(null); // only option was the current weapon: allow it
    }

    /// <summary>Weighted random, skipping weapons that use <paramref name="exclude"/> data.</summary>
    private int Roll(Weapon_Data exclude)
    {
        if (weapons == null) return -1;

        float total = 0f;
        foreach (WeaponEntry e in weapons)
            if (IsValid(e, exclude)) total += e.weight;

        if (total <= 0f) return -1;

        float roll = UnityEngine.Random.Range(0f, total);
        for (int i = 0; i < weapons.Length; i++)
        {
            if (!IsValid(weapons[i], exclude)) continue;
            roll -= weapons[i].weight;
            if (roll <= 0f) return i;
        }

        return -1;
    }

    private static bool IsValid(WeaponEntry e, Weapon_Data exclude) =>
        e != null && e.prefab != null && e.weight > 0 && (exclude == null || e.prefab.Data != exclude);

    private void Play(AudioClip clip)
    {
        if (audioSource != null && clip != null) audioSource.PlayOneShot(clip);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, ejectDistance.x);
        Gizmos.DrawWireSphere(transform.position, ejectDistance.y);
    }
}
