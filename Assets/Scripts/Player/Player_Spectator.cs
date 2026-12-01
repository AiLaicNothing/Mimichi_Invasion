using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// After the LOCAL player dies: wait a moment (watch your own ragdoll), then follow a teammate
/// that is still alive. The camera and the fog of war switch to that teammate (you see what
/// they see). Spectator_UI's Previous / Next buttons cycle between living teammates
/// (optionally left click too, see clickToCycle).
///
/// If the spectated teammate dies, it moves on to the next one. If nobody is left alive,
/// the camera stays on your own body (Death_UI shows the game over).
///
/// Lives on the Player prefab; only does anything on the machine that owns the player.
/// </summary>
[RequireComponent(typeof(Player_Health))]
public class Player_Spectator : MonoBehaviour
{
    [Tooltip("Seconds to watch your own body before switching to a teammate.")]
    [SerializeField] private float spectateDelay = 2f;
    [Tooltip("Seconds to wait after the spectated teammate dies before switching to the next one.")]
    [SerializeField] private float retargetDelay = 1.5f;
    [Tooltip("Left click also switches to the next teammate. Leave OFF if you use the UI buttons (a click on a button would switch twice).")]
    [SerializeField] private bool clickToCycle = false;

    /// <summary>The teammate being watched on this screen (null = not spectating).</summary>
    public static Player_Network Spectated { get; private set; }
    public static bool IsSpectating => Spectated != null;

    /// <summary>(teammate, or null when spectating stops). Hook the spectator UI here.</summary>
    public static event Action<Player_Network> OnSpectateChanged;

    private Player_Network network;
    private Player_Health health;
    private Player_InputsReciver inputs;
    private Coroutine pending;
    private bool ownsSpectatorState;

    private bool IsLocalPlayer => network != null && network.IsLocal;

    private void Awake()
    {
        network = GetComponent<Player_Network>();
        health = GetComponent<Player_Health>();
        inputs = GetComponent<Player_InputsReciver>();
    }

    private void OnEnable()
    {
        health.OnDied += HandleOwnDeath;
        health.OnRevived += HandleOwnRevived;
        Player_Network.OnAnyPlayerDied += HandleSomeoneDied;
        Player_Network.OnPlayerRemoved += HandlePlayerRemoved;
    }

    private void OnDisable()
    {
        health.OnDied -= HandleOwnDeath;
        health.OnRevived -= HandleOwnRevived;
        Player_Network.OnAnyPlayerDied -= HandleSomeoneDied;
        Player_Network.OnPlayerRemoved -= HandlePlayerRemoved;

        // Destroyed / scene unloading while spectating: just clear the shared state.
        if (ownsSpectatorState)
        {
            ownsSpectatorState = false;
            Spectated = null;
            OnSpectateChanged?.Invoke(null);
        }
    }

    private void Update()
    {
        if (!clickToCycle) return;
        if (!IsLocalPlayer || !health.IsDead || Spectated == null) return;
        if (Pause_Menu.IsPaused || inputs == null) return;

        if (inputs.hasShootPressed) SpectateNext();
    }

    // ------------------------------------------------------------------ events

    private void HandleOwnDeath()
    {
        if (!IsLocalPlayer) return;
        Schedule(spectateDelay);
    }

    // Back in the game: camera and vision return to our own player.
    private void HandleOwnRevived()
    {
        if (!IsLocalPlayer) return;
        StopSpectating(); // also points the camera / vision back at us
    }

    private void HandleSomeoneDied(Player_Network who)
    {
        if (!IsLocalPlayer || !health.IsDead) return;
        if (who == Spectated) Schedule(retargetDelay);
    }

    private void HandlePlayerRemoved(Player_Network who)
    {
        if (!IsLocalPlayer || !health.IsDead) return;
        if (who == Spectated) SpectateNext();
    }

    private void Schedule(float delay)
    {
        if (pending != null) StopCoroutine(pending);
        pending = StartCoroutine(SpectateAfter(delay));
    }

    private IEnumerator SpectateAfter(float delay)
    {
        yield return new WaitForSeconds(delay);
        pending = null;
        if (health.IsDead) SpectateNext();
    }

    // ------------------------------------------------------------------ switching

    /// <summary>Follow the next living teammate (wraps around). Falls back to your own body.</summary>
    public void SpectateNext() => Step(+1);

    /// <summary>Follow the previous living teammate (wraps around).</summary>
    public void SpectatePrevious() => Step(-1);

    private void Step(int direction)
    {
        if (!IsLocalPlayer || !health.IsDead) return;

        List<Player_Network> alive = new List<Player_Network>();
        foreach (Player_Network p in Player_Network.All)
            if (p != null && p != network && p.Health != null && !p.Health.IsDead) alive.Add(p);

        if (alive.Count == 0)
        {
            SetSpectated(null);
            return;
        }

        int current = Spectated != null ? alive.IndexOf(Spectated) : -1;
        int next = current < 0
            ? (direction >= 0 ? 0 : alive.Count - 1)
            : ((current + direction) % alive.Count + alive.Count) % alive.Count;
        SetSpectated(alive[next]);
    }

    /// <summary>Back to your own player (call this on revive).</summary>
    public void StopSpectating()
    {
        if (pending != null) StopCoroutine(pending);
        pending = null;
        SetSpectated(null);
    }

    private void SetSpectated(Player_Network target)
    {
        if (target == Spectated && target != null) return;

        Spectated = target;
        ownsSpectatorState = target != null;

        if (target != null) ViewTarget.Set(target.transform, target.Vision);
        else ViewTarget.Set(transform, network != null ? network.Vision : GetComponent<Player_VisionCone>());

        OnSpectateChanged?.Invoke(target);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Spectated = null;
        OnSpectateChanged = null;
    }
}
