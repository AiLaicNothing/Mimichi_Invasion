using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Fades walls that stand between the isometric camera and the player.
///
/// Every wall renderer is measured against the line player -> camera:
///  - Only walls on the CAMERA side of the player fade (walls behind the player stay solid).
///  - The closer a wall is to that line (on screen: the closer it is to covering the player),
///    the more transparent it gets: fadedAlpha inside revealRadius, back to opaque over revealSoftness.
///
/// A wall is any MeshRenderer on wallLayers, or whose parent is on wallLayers.
/// While faded it uses a copy of fadeMaterial ("Mimichi/WallFade") with the original
/// color/texture, then goes back to its original material.
///
/// Put this on the Main Camera (the one with the CinemachineBrain).
/// </summary>
[DefaultExecutionOrder(100)]
public class Camera_WallFader : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Who must stay visible. Empty = whoever the camera is watching (local player, or the spectated teammate).")]
    [SerializeField] private Transform target;
    [Tooltip("Empty = Camera on this object, or Camera.main.")]
    [SerializeField] private Camera cam;
    [Tooltip("Material using the Mimichi/WallFade shader.")]
    [SerializeField] private Material fadeMaterial;

    [Header("Walls")]
    [SerializeField] private LayerMask wallLayers = 1 << 9;

    [Header("Fade")]
    [Tooltip("Point on the player that must stay visible (height above the pivot).")]
    [SerializeField] private float targetHeight = 1f;
    [Tooltip("Walls closer than this to the player's line of sight are fully faded.")]
    [SerializeField] private float revealRadius = 1.5f;
    [Tooltip("Distance over which walls go back from faded to opaque.")]
    [SerializeField] private float revealSoftness = 2.5f;
    [SerializeField, Range(0f, 1f)] private float fadedAlpha = 0.2f;
    [Tooltip("A wall must be at least this much closer to the camera than the player to fade.")]
    [SerializeField] private float minDepthInFront = 0.2f;
    [Tooltip("Alpha change per second.")]
    [SerializeField] private float fadeSpeed = 5f;

    private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

    private class Wall
    {
        public MeshRenderer renderer;
        public Material[] originalMaterials;
        public Material[] fadeMaterials;
        public float alpha = 1f;
        public bool swapped;
    }

    private readonly List<Wall> walls = new List<Wall>();
    private readonly Dictionary<Material, Material> fadeCache = new Dictionary<Material, Material>();
    private MaterialPropertyBlock mpb;

    // ---------- Unity ----------

    private void Awake()
    {
        mpb = new MaterialPropertyBlock();
        if (cam == null) cam = GetComponent<Camera>();
        targetAssigned = target != null;

        if (fadeMaterial == null)
        {
            Shader s = Shader.Find("Mimichi/WallFade");
            if (s != null) fadeMaterial = new Material(s);
            else Debug.LogError("Camera_WallFader: assign a material using the Mimichi/WallFade shader.", this);
        }
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        Rescan();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        foreach (Wall w in walls) Restore(w);
    }

    private void OnDestroy()
    {
        foreach (Material m in fadeCache.Values) if (m != null) Destroy(m);
        fadeCache.Clear();
    }

    private void OnSceneLoaded(Scene s, LoadSceneMode mode) => Rescan();

    private void LateUpdate()
    {
        if (fadeMaterial == null) return;
        if (cam == null) cam = Camera.main;
        FindTarget();
        if (cam == null || target == null) return;

        Vector3 origin = target.position + Vector3.up * targetHeight;
        Vector3 toCamera = cam.orthographic
            ? -cam.transform.forward
            : (cam.transform.position - origin).normalized;

        for (int i = walls.Count - 1; i >= 0; i--)
        {
            Wall w = walls[i];
            if (w.renderer == null) { walls.RemoveAt(i); continue; }

            float targetAlpha = w.renderer.isVisible || w.swapped
                ? ComputeTargetAlpha(w.renderer, origin, toCamera)
                : 1f;

            w.alpha = Mathf.MoveTowards(w.alpha, targetAlpha, fadeSpeed * Time.deltaTime);
            Apply(w);
        }
    }

    // ---------- Public ----------

    /// <summary>Find all walls again (call after spawning walls at runtime).</summary>
    public void Rescan()
    {
        foreach (Wall w in walls) Restore(w);
        walls.Clear();

        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (IsWall(r.transform)) walls.Add(new Wall { renderer = r, originalMaterials = r.sharedMaterials });
    }

    // ---------- Internals ----------

    private bool targetAssigned;

    private void FindTarget()
    {
        // A target set in the inspector wins; otherwise follow the camera's current view target.
        if (targetAssigned) return;
        target = ViewTarget.Current;
    }

    private bool IsWall(Transform t)
    {
        for (; t != null; t = t.parent)
            if ((wallLayers.value & (1 << t.gameObject.layer)) != 0) return true;
        return false;
    }

    /// <summary>
    /// Finds the point of the wall's box closest to the ray player -> camera
    /// (a few rounds of "closest point on box" / "closest point on ray").
    /// Uses the box in the wall's local space, so rotated walls fit tightly.
    /// </summary>
    private float ComputeTargetAlpha(MeshRenderer r, Vector3 origin, Vector3 dir)
    {
        Transform t = r.transform;
        Bounds local = r.localBounds;

        Vector3 onRay = origin + dir * Mathf.Max(0f, Vector3.Dot(r.bounds.center - origin, dir));
        Vector3 q = onRay;
        for (int k = 0; k < 4; k++)
        {
            q = t.TransformPoint(local.ClosestPoint(t.InverseTransformPoint(onRay)));
            onRay = origin + dir * Mathf.Max(0f, Vector3.Dot(q - origin, dir));
        }

        float depthInFront = Vector3.Dot(q - origin, dir);
        if (depthInFront < minDepthInFront) return 1f; // beside or behind the player

        float distToLine = Vector3.Distance(q, onRay);
        float k01 = Mathf.InverseLerp(revealRadius, revealRadius + revealSoftness, distToLine);
        return Mathf.Lerp(fadedAlpha, 1f, k01 * k01 * (3f - 2f * k01)); // smoothstep
    }

    private void Apply(Wall w)
    {
        bool needFade = w.alpha < 0.999f;

        if (needFade && !w.swapped)
        {
            if (w.fadeMaterials == null)
            {
                w.fadeMaterials = new Material[w.originalMaterials.Length];
                for (int i = 0; i < w.originalMaterials.Length; i++)
                    w.fadeMaterials[i] = GetFadeMaterial(w.originalMaterials[i]);
            }
            w.renderer.sharedMaterials = w.fadeMaterials;
            w.swapped = true;
        }
        else if (!needFade && w.swapped)
        {
            Restore(w);
            return;
        }

        if (w.swapped)
        {
            w.renderer.GetPropertyBlock(mpb);
            mpb.SetFloat(AlphaId, w.alpha);
            w.renderer.SetPropertyBlock(mpb);
        }
    }

    private void Restore(Wall w)
    {
        if (w.renderer == null || !w.swapped) return;
        w.renderer.sharedMaterials = w.originalMaterials;
        w.renderer.SetPropertyBlock(null);
        w.swapped = false;
        w.alpha = 1f;
    }

    /// <summary>One fade material per original material, copying its color and texture.</summary>
    private Material GetFadeMaterial(Material original)
    {
        if (original == null) return fadeMaterial;
        if (fadeCache.TryGetValue(original, out Material cached)) return cached;

        Material m = new Material(fadeMaterial) { name = original.name + " (Fade)" };

        if (original.HasProperty("_BaseColor")) m.SetColor(BaseColorId, original.GetColor("_BaseColor"));
        else if (original.HasProperty("_Color")) m.SetColor(BaseColorId, original.GetColor("_Color"));

        string texProp = original.HasProperty("_BaseMap") ? "_BaseMap"
                       : original.HasProperty("_MainTex") ? "_MainTex" : null;
        if (texProp != null && original.GetTexture(texProp) != null)
        {
            m.SetTexture(BaseMapId, original.GetTexture(texProp));
            m.SetTextureScale(BaseMapId, original.GetTextureScale(texProp));
            m.SetTextureOffset(BaseMapId, original.GetTextureOffset(texProp));
        }

        fadeCache[original] = m;
        return m;
    }

    private void OnDrawGizmosSelected()
    {
        if (target == null || cam == null) return;
        Vector3 origin = target.position + Vector3.up * targetHeight;
        Vector3 dir = cam.orthographic ? -cam.transform.forward : (cam.transform.position - origin).normalized;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(origin, origin + dir * 20f);
        Gizmos.DrawWireSphere(origin, revealRadius);
        Gizmos.DrawWireSphere(origin, revealRadius + revealSoftness);
    }
}
