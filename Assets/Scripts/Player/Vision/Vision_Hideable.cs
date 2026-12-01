using UnityEngine;

/// <summary>
/// Hides this object's renderers when the player can't see it
/// (behind the player, outside the vision cone, or behind a wall).
///
/// Enemy.Awake adds this automatically. You can also put it by hand on
/// anything else that should be hidden outside the player's view (loot, traps...).
///
/// Uses Renderer.forceRenderingOff, so it never fights with other scripts
/// that enable/disable renderers.
/// </summary>
[DisallowMultipleComponent]
public class Vision_Hideable : MonoBehaviour
{
    [Tooltip("Keep showing for this long after leaving the view (avoids flicker at the edges).")]
    [SerializeField] private float hideDelay = 0.15f;

    private Renderer[] renderers;
    private bool shown = true;
    private float lastSeenTime = float.NegativeInfinity;

    private void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>(true);
    }

    private void LateUpdate()
    {
        Player_VisionCone vision = Player_VisionCone.Instance;
        bool seen = vision == null || vision.CanSee(transform.position);

        if (seen) lastSeenTime = Time.time;
        bool show = seen || Time.time - lastSeenTime < hideDelay;

        if (show != shown) SetShown(show);
    }

    private void OnDisable()
    {
        if (!shown) SetShown(true);
    }

    private void SetShown(bool show)
    {
        shown = show;

        // Refresh in case children were added (weapons, VFX) since Awake.
        if (!show) renderers = GetComponentsInChildren<Renderer>(true);

        foreach (Renderer r in renderers)
            if (r != null) r.forceRenderingOff = !show;
    }
}
