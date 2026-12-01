using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Network identity of a player: display name, "who is the local player" and a registry of every player.
///
/// Authority model (co-op, client hosted):
///  - The OWNER drives its own player: movement (owner NetworkTransform), shooting, health, death.
///  - Everyone else sees a puppet: input off, Rigidbody kinematic, vision cone off,
///    and the body is hidden when it is outside the local player's field of view.
///
/// Also works offline (Singleplayer button: no NetworkManager running): the player
/// simply behaves as the local player.
/// </summary>
[DisallowMultipleComponent]
public class Player_Network : NetworkBehaviour
{
    // ------------------------------------------------------------------ registry

    private static readonly List<Player_Network> all = new List<Player_Network>();

    /// <summary>Every player in the match (local + remote), in join order.</summary>
    public static IReadOnlyList<Player_Network> All => all;

    /// <summary>The player controlled from this machine (null until it spawns).</summary>
    public static Player_Network Local { get; private set; }

    public static event Action<Player_Network> OnPlayerAdded;
    public static event Action<Player_Network> OnPlayerRemoved;
    public static event Action<Player_Network> OnLocalPlayerReady;
    /// <summary>Any player died (local or remote). Fired on every machine.</summary>
    public static event Action<Player_Network> OnAnyPlayerDied;

    /// <summary>Runs <paramref name="callback"/> now if the local player exists, otherwise once it spawns.</summary>
    public static void WhenLocalReady(Action<Player_Network> callback)
    {
        if (callback == null) return;
        if (Local != null) { callback(Local); return; }

        void Handler(Player_Network p)
        {
            OnLocalPlayerReady -= Handler;
            callback(p);
        }
        OnLocalPlayerReady += Handler;
    }

    /// <summary>True when every registered player is dead (team wipe).</summary>
    public static bool AllPlayersDead
    {
        get
        {
            if (all.Count == 0) return false;
            foreach (Player_Network p in all)
                if (p != null && p.Health != null && !p.Health.IsDead) return false;
            return true;
        }
    }

    // ------------------------------------------------------------------ instance

    [Tooltip("Hide other players when they are outside the local player's field of view (like enemies).")]
    [SerializeField] private bool hideOutsideView = true;

    private readonly NetworkVariable<FixedString64Bytes> displayName = new NetworkVariable<FixedString64Bytes>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    public string DisplayName
    {
        get
        {
            string n = displayName.Value.ToString();
            if (!string.IsNullOrEmpty(n)) return n;
            return IsSpawned ? $"Player {OwnerClientId + 1}" : "Player";
        }
    }

    public event Action<string> OnNameChanged;

    /// <summary>
    /// True on the machine that controls this player (the owner, or offline).
    /// Use this instead of IsOwner so singleplayer keeps working.
    /// </summary>
    public bool IsLocalAuthority => !IsSpawned || IsOwner;
    public bool IsLocal => Local == this;

    public Player_Health Health { get; private set; }
    public Player_Controller Controller { get; private set; }
    public Player_Weapons Weapons { get; private set; }
    public Player_VisionCone Vision { get; private set; }

    private Rigidbody rb;
    private PlayerInput playerInput;
    private bool registered;

    private void Awake()
    {
        Health = GetComponent<Player_Health>();
        Controller = GetComponent<Player_Controller>();
        Weapons = GetComponent<Player_Weapons>();
        Vision = GetComponent<Player_VisionCone>();
        rb = GetComponent<Rigidbody>();
        playerInput = GetComponent<PlayerInput>();

        // Nobody reads input or draws a vision cone until we know who owns this body.
        if (playerInput != null) playerInput.enabled = false;
        if (Vision != null) Vision.enabled = false;

        if (Health != null) Health.OnDied += HandleDied;
    }

    private void Start()
    {
        // Offline (Singleplayer): never spawned on the network -> this is simply the local player.
        if (!IsSpawned && !IsNetworkRunning()) SetupAsLocal();
    }

    public override void OnNetworkSpawn()
    {
        displayName.OnValueChanged += HandleNameChanged;

        if (IsOwner)
        {
            string myName = Session_Manager.Instance != null ? Session_Manager.Instance.PlayerName : "Player";
            displayName.Value = new FixedString64Bytes(Truncate(myName, 28));
            SetupAsLocal();
        }
        else
        {
            SetupAsRemote();
        }
    }

    public override void OnNetworkDespawn()
    {
        displayName.OnValueChanged -= HandleNameChanged;
        Unregister();
    }

    public override void OnDestroy()
    {
        if (Health != null) Health.OnDied -= HandleDied;
        Unregister();
        base.OnDestroy();
    }

    // ------------------------------------------------------------------ setup

    private void SetupAsLocal()
    {
        Local = this;
        Register();

        if (playerInput != null) playerInput.enabled = true;
        if (Vision != null) Vision.enabled = true;
        if (rb != null) rb.isKinematic = false;

        ViewTarget.Set(transform, Vision);
        OnLocalPlayerReady?.Invoke(this);
    }

    private void SetupAsRemote()
    {
        Register();

        if (playerInput != null) playerInput.enabled = false;
        if (Vision != null) Vision.enabled = false;

        // The owner simulates physics; we only follow the NetworkTransform.
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;
        }

        if (hideOutsideView && !TryGetComponent(out Vision_Hideable _))
            gameObject.AddComponent<Vision_Hideable>();
    }

    private void Register()
    {
        if (registered) return;
        registered = true;
        all.Add(this);
        OnPlayerAdded?.Invoke(this);
    }

    private void Unregister()
    {
        if (!registered) return;
        registered = false;
        all.Remove(this);
        if (Local == this) Local = null;
        OnPlayerRemoved?.Invoke(this);
    }

    // ------------------------------------------------------------------ callbacks

    private void HandleNameChanged(FixedString64Bytes previous, FixedString64Bytes current) =>
        OnNameChanged?.Invoke(DisplayName);

    private void HandleDied() => OnAnyPlayerDied?.Invoke(this);

    private static bool IsNetworkRunning()
    {
        NetworkManager net = NetworkManager.Singleton;
        return net != null && net.IsListening;
    }

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) ? "Player" : (s.Length <= max ? s : s.Substring(0, max));

    /// <summary>Static state survives domain-reload-less play mode: clear it.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
        Local = null;
        OnPlayerAdded = null;
        OnPlayerRemoved = null;
        OnLocalPlayerReady = null;
        OnAnyPlayerDied = null;
    }
}
