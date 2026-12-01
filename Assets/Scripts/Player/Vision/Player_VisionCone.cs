using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Player field of view (Escape From Duckov style).
///
///  - Front cone (viewAngle, default 90°)          -> fully clear.
///  - Sides up to peripheralAngle (default 180°)   -> visible but blurry / a bit darker.
///  - The 180° behind the player                   -> hidden (dark, enemies invisible).
///  - Walls block the view (rays on obstacleMask).
///  - A small awareness circle around the player is always visible.
///
/// The visuals are drawn by the "Mimichi/VisionCone" shader through URP's
/// Full Screen Pass Renderer Feature. This component only feeds it data
/// (global shader values + a 1D "distance to wall per angle" texture).
///
/// Put it on the Player. Enemies get a Vision_Hideable so they vanish when not seen.
/// </summary>
[DisallowMultipleComponent]
public class Player_VisionCone : MonoBehaviour
{
    public static Player_VisionCone Instance { get; private set; }

    [Header("Shape")]
    [Tooltip("Total angle of the clear cone in front (degrees).")]
    [SerializeField, Range(1f, 360f)] private float viewAngle = 90f;
    [Tooltip("Total angle that is still visible (degrees). Between viewAngle and this it's blurry. Outside it's hidden. 180 = everything behind you is hidden.")]
    [SerializeField, Range(1f, 360f)] private float peripheralAngle = 180f;
    [Tooltip("Soft edge between zones (degrees).")]
    [SerializeField, Range(0f, 30f)] private float edgeSoftness = 6f;
    [Tooltip("Max view distance (meters).")]
    [SerializeField] private float viewRange = 30f;
    [Tooltip("Radius around the player that is always visible, even behind. 0 = off.")]
    [SerializeField] private float awarenessRadius = 1.5f;

    [Header("Occlusion")]
    [Tooltip("Layers that block vision (walls).")]
    [SerializeField] private LayerMask obstacleMask = 1 << 9;
    [Tooltip("Height of the view rays. Obstacles lower than this don't block vision.")]
    [SerializeField] private float eyeHeight = 1f;
    [Tooltip("Rays cast around the player each frame. More = sharper wall shadows.")]
    [SerializeField, Range(32, 1024)] private int rayCount = 360;
    [Tooltip("How deep into a wall is still 'seen', so the wall face itself is visible.")]
    [SerializeField] private float wallBleed = 0.4f;

    [Header("Facing")]
    [Tooltip("Optional. Uses the aim direction if set, otherwise this transform's forward.")]
    [SerializeField] private Player_Controller controller;
    [Tooltip("Use the body rotation (smooth) instead of the raw aim direction.")]
    [SerializeField] private bool useBodyRotation = true;

    [Header("Transitions")]
    [Tooltip("Seconds the view takes to glide to a new player when spectating switches.")]
    [SerializeField, Min(0f)] private float switchTransitionTime = 0.6f;

    private Player_Health health;
    private Texture2D occlusionTex;
    private ushort[] occlusionData;
    private float[] occlusionDistances;

    private static readonly int OriginId = Shader.PropertyToID("_VisionOrigin");
    private static readonly int ForwardId = Shader.PropertyToID("_VisionForward");
    private static readonly int AnglesId = Shader.PropertyToID("_VisionAngles");
    private static readonly int DistancesId = Shader.PropertyToID("_VisionDistances");
    private static readonly int OcclusionTexId = Shader.PropertyToID("_VisionOcclusionTex");

    private Vector3 origin;
    private Vector3 forward = Vector3.forward;

    // Frozen view while dead (the ragdoll tumbles, the view shouldn't).
    private bool frozen;
    private Vector3 frozenOrigin;
    private Vector3 frozenForward = Vector3.forward;

    // Glide from the previous view (another player's cone) to ours.
    private Vector3 transitionFromOrigin;
    private Vector3 transitionFromForward;
    private float transitionTimer;

    // Last view pushed to the shader by ANY cone: where the next active cone glides from.
    private static bool hasLastView;
    private static Vector3 lastViewOrigin;
    private static Vector3 lastViewForward = Vector3.forward;

    public float ViewAngle => viewAngle;
    public float PeripheralAngle => peripheralAngle;
    public float ViewRange => viewRange;

    // ---------- Unity ----------

    private void Awake()
    {
        health = GetComponent<Player_Health>();
        if (controller == null) controller = GetComponent<Player_Controller>();
    }

    private void OnEnable()
    {
        Instance = this;

        // Start where the previous view was and glide to our player (spectate switch).
        Vector3 targetOrigin = GetTargetOrigin();
        Vector3 targetForward = GetTargetForward();
        if (hasLastView && switchTransitionTime > 0f && (lastViewOrigin - targetOrigin).sqrMagnitude > 0.01f)
        {
            transitionFromOrigin = lastViewOrigin;
            transitionFromForward = lastViewForward;
            transitionTimer = 0f;
            origin = lastViewOrigin;
            forward = lastViewForward;
        }
        else
        {
            transitionTimer = switchTransitionTime;
            origin = targetOrigin;
            forward = targetForward;
        }

        CreateTexture();
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        if (Instance == this) Instance = null;
        Shader.SetGlobalVector(OriginId, Vector4.zero); // w = 0 -> effect off
    }

    private void OnDestroy()
    {
        if (occlusionTex != null) Destroy(occlusionTex);
    }

    private void OnValidate()
    {
        peripheralAngle = Mathf.Max(peripheralAngle, viewAngle);
        // rayCount changes are picked up by CastRays().
    }

    private void LateUpdate()
    {
        UpdateFrozen();

        Vector3 targetOrigin = GetTargetOrigin();
        Vector3 targetForward = GetTargetForward();

        if (transitionTimer < switchTransitionTime)
        {
            transitionTimer += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(transitionTimer / switchTransitionTime));
            origin = Vector3.Lerp(transitionFromOrigin, targetOrigin, t);
            forward = Vector3.Slerp(transitionFromForward, targetForward, t);
            if (forward.sqrMagnitude < 0.0001f) forward = targetForward;
            forward.Normalize();
        }
        else
        {
            origin = targetOrigin;
            forward = targetForward;
        }

        hasLastView = true;
        lastViewOrigin = origin;
        lastViewForward = forward;

        CastRays();
        PushGlobals();
    }

    /// <summary>Dead: lock the view where the player fell. Revived: follow the body again.</summary>
    private void UpdateFrozen()
    {
        bool dead = health != null && health.IsDead;
        if (dead && !frozen)
        {
            frozen = true;
            frozenOrigin = origin;      // last living view
            frozenForward = forward;
        }
        else if (!dead && frozen)
        {
            frozen = false;
            // Revived (maybe somewhere else): glide from the frozen view.
            transitionFromOrigin = origin;
            transitionFromForward = forward;
            transitionTimer = 0f;
        }
    }

    private Vector3 GetTargetOrigin() => frozen ? frozenOrigin : transform.position;
    private Vector3 GetTargetForward() => frozen ? frozenForward : GetFacing();

    // ---------- Public queries (same math as the shader) ----------

    /// <summary>True if the point is in the clear cone OR the blurry periphery, and not behind a wall.</summary>
    public bool CanSee(Vector3 worldPoint) => GetVisibility(worldPoint) > 0.01f;

    /// <summary>1 = clear cone, 0.5 = periphery, 0 = hidden.</summary>
    public float GetVisibility(Vector3 worldPoint)
    {
        if (!isActiveAndEnabled || IsEffectOff) return 1f;

        Vector3 eye = origin + Vector3.up * eyeHeight;
        Vector3 flat = worldPoint - origin;
        flat.y = 0;
        float dist = flat.magnitude;

        if (dist > viewRange) return 0f;

        float result;
        if (dist <= awarenessRadius) result = 1f;
        else
        {
            float angle = Vector3.Angle(forward, flat);
            if (angle <= viewAngle * 0.5f) result = 1f;
            else if (angle <= peripheralAngle * 0.5f) result = 0.5f;
            else return 0f;
        }

        // Walls in the way?
        if (dist > 0.05f && Physics.Raycast(eye, flat / dist, out RaycastHit hit, dist, obstacleMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance + wallBleed < dist) return 0f;
        }

        return result;
    }

    // ---------- Internals ----------

    /// <summary>The effect stays on while dead (frozen view). Kept as a hook for future cases.</summary>
    private bool IsEffectOff => false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        hasLastView = false;
        Instance = null;
    }

    private Vector3 GetFacing()
    {
        Vector3 f = (!useBodyRotation && controller != null) ? controller.AimDirection : transform.forward;
        f.y = 0;
        return f.sqrMagnitude > 0.0001f ? f.normalized : forward;
    }

    private void CreateTexture()
    {
        if (occlusionTex != null) Destroy(occlusionTex);

        // RHalf: filterable on every platform (incl. mobile), plenty of precision for meters.
        occlusionTex = new Texture2D(rayCount, 1, TextureFormat.RHalf, false, true)
        {
            name = "VisionOcclusion",
            wrapMode = TextureWrapMode.Repeat, // angle wraps around
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        occlusionData = new ushort[rayCount];
        occlusionDistances = new float[rayCount];
    }

    /// <summary>
    /// One flat ray per texel, all around the player. Texel i covers angle (i + 0.5) / N * 360°,
    /// measured from +X toward +Z (matches atan2(z, x) in the shader).
    /// </summary>
    private void CastRays()
    {
        if (occlusionTex == null || occlusionTex.width != rayCount) CreateTexture();

        Vector3 eye = origin + Vector3.up * eyeHeight;
        float step = Mathf.PI * 2f / rayCount;

        for (int i = 0; i < rayCount; i++)
        {
            float a = (i + 0.5f) * step;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

            float d = viewRange;
            if (Physics.Raycast(eye, dir, out RaycastHit hit, viewRange, obstacleMask, QueryTriggerInteraction.Ignore))
                d = hit.distance;

            occlusionDistances[i] = d;
            occlusionData[i] = Mathf.FloatToHalf(d);
        }

        occlusionTex.SetPixelData(occlusionData, 0);
        occlusionTex.Apply(false, false);
    }

    private void PushGlobals()
    {
        Shader.SetGlobalTexture(OcclusionTexId, occlusionTex);
        Shader.SetGlobalVector(ForwardId, new Vector4(forward.x, forward.z, 0, 0));
        Shader.SetGlobalVector(AnglesId, new Vector4(viewAngle * 0.5f, peripheralAngle * 0.5f, Mathf.Max(edgeSoftness, 0.01f), 0));
        Shader.SetGlobalVector(DistancesId, new Vector4(viewRange, awarenessRadius, wallBleed, 0));
        // origin.w (on/off) is set per camera in OnBeginCamera.
    }

    /// <summary>Only game cameras get the effect (not the Scene view, not preview cameras).</summary>
    private void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
    {
        bool on = cam.cameraType == CameraType.Game && !IsEffectOff;
        Shader.SetGlobalVector(OriginId, new Vector4(origin.x, origin.y, origin.z, on ? 1f : 0f));
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 o = transform.position + Vector3.up * 0.05f;
        Vector3 f = Application.isPlaying ? forward : transform.forward;
        f.y = 0; f.Normalize();

        Gizmos.color = Color.green;
        DrawArc(o, f, viewAngle, viewRange);
        Gizmos.color = Color.yellow;
        DrawArc(o, f, peripheralAngle, viewRange * 0.9f);

        if (Application.isPlaying && occlusionDistances != null)
        {
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.5f);
            float step = 360f / rayCount;
            for (int i = 0; i < occlusionDistances.Length; i += 4)
            {
                float a = (i + 0.5f) * step * Mathf.Deg2Rad;
                Gizmos.DrawLine(o, o + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * occlusionDistances[i]);
            }
        }
    }

    private static void DrawArc(Vector3 o, Vector3 f, float angle, float radius)
    {
        Vector3 left = Quaternion.Euler(0, -angle * 0.5f, 0) * f;
        Vector3 right = Quaternion.Euler(0, angle * 0.5f, 0) * f;
        Gizmos.DrawLine(o, o + left * radius);
        Gizmos.DrawLine(o, o + right * radius);

        const int seg = 24;
        Vector3 prev = o + left * radius;
        for (int i = 1; i <= seg; i++)
        {
            Vector3 p = o + Quaternion.Euler(0, -angle * 0.5f + angle * i / seg, 0) * f * radius;
            Gizmos.DrawLine(prev, p);
            prev = p;
        }
    }
}
