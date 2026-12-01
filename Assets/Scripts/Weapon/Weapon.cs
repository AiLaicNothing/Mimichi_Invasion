using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A weapon that exists in the world. While unequipped it lies on the ground and can be
/// picked up (needs a trigger Collider for detection). While equipped it is parented to the
/// player's weapon socket and fires when Player_Weapons tells it to.
///
/// Each weapon prefab owns its own fire point and ammo; shared stats come from Weapon_Data.
/// </summary>
public abstract class Weapon : MonoBehaviour, IInteractable
{
    [SerializeField] protected Weapon_Data data;
    [Tooltip("Muzzle of this weapon model. Bullets and trails start here.")]
    [SerializeField] protected Transform firePoint;

    [Header("World")]
    [Tooltip("Height above the ground when the weapon is dropped.")]
    [SerializeField] private float dropHeight = 0.3f;
    [SerializeField] private float idleSpinSpeed = 90f;

    public Weapon_Data Data => data;
    public int CurrentAmmo { get; private set; }
    public int ReserveAmmo { get; private set; }
    public bool IsReloading { get; private set; }
    public bool IsEquipped => owner != null;

    /// <summary>
    /// Optional: decides how this weapon is picked up (Weapon_Crate sets it so the host
    /// picks who gets a crate weapon in multiplayer). Null = normal pickup.
    /// </summary>
    public IPickupGate PickupGate { get; set; }

    private Coroutine launchRoutine;

    /// <summary>(currentAmmo, reserveAmmo) — hook UI here.</summary>
    public event Action<int, int> OnAmmoChanged;
    /// <summary>true = reload started, false = finished or cancelled.</summary>
    public event Action<bool> OnReloadStateChanged;
    /// <summary>
    /// (muzzle, end points) — one trigger pull happened. Player_Weapons sends this over the
    /// network so other players see the tracers / grenades (visual only, no damage).
    /// </summary>
    public event Action<Vector3, Vector3[]> OnShotFired;

    private readonly List<Vector3> shotEnds = new List<Vector3>();

    protected GameObject owner;
    private float shootTimer;
    private Coroutine reloadRoutine;
    private AudioSource audioSource;
    private Collider[] colliders;
    private Rigidbody rb;

    protected Transform FirePoint => firePoint != null ? firePoint : transform;
    public Vector3 MuzzlePosition => FirePoint.position;

    protected virtual void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;

        colliders = GetComponentsInChildren<Collider>(true);
        rb = GetComponent<Rigidbody>();

        CurrentAmmo = data.magSize;
        ReserveAmmo = data.totalMag * data.magSize;
    }

    protected virtual void Update()
    {
        if (shootTimer > 0) shootTimer -= Time.deltaTime;

        if (!IsEquipped && idleSpinSpeed != 0)
            transform.Rotate(0, idleSpinSpeed * Time.deltaTime, 0, Space.World);
    }

    // ---------- Shooting ----------

    /// <summary>
    /// Called every frame the player wants to fire. Handles fire rate, ammo and auto-reload.
    /// </summary>
    /// <param name="direction">Flat aim direction.</param>
    /// <param name="hitMask">Layers bullets can hit.</param>
    public bool TryShoot(Vector3 direction, LayerMask hitMask)
    {
        if (IsReloading || shootTimer > 0) return false;

        if (CurrentAmmo <= 0)
        {
            if (data.emptySfx != null) audioSource.PlayOneShot(data.emptySfx);
            shootTimer = data.timeBtwShoot;
            StartReload();
            return false;
        }

        shootTimer = data.timeBtwShoot;
        CurrentAmmo--;
        OnAmmoChanged?.Invoke(CurrentAmmo, ReserveAmmo);

        if (data.shootSfx != null) audioSource.PlayOneShot(data.shootSfx);

        Vector3 muzzle = FirePoint.position;
        shotEnds.Clear();
        Fire(direction, hitMask);
        if (OnShotFired != null && shotEnds.Count > 0) OnShotFired(muzzle, shotEnds.ToArray());

        if (CurrentAmmo <= 0) StartReload();
        return true;
    }

    /// <summary>
    /// One trigger pull. Default: a single bullet with random spread.
    /// Override for shotguns, burst fire, projectiles, etc.
    /// </summary>
    protected virtual void Fire(Vector3 direction, LayerMask hitMask)
    {
        FireBullet(ApplySpread(direction, data.spreadAngle), hitMask);
    }

    protected Vector3 ApplySpread(Vector3 direction, float angle)
    {
        if (angle <= 0) return direction;
        return Quaternion.Euler(0, UnityEngine.Random.Range(-angle, angle), 0) * direction;
    }

    /// <summary>Hitscan bullet + trail. Damages any IDamageable that isn't the owner.</summary>
    protected void FireBullet(Vector3 direction, LayerMask hitMask) =>
        FireBullet(direction, hitMask, data.range, data.damage);

    /// <param name="range">Max distance of this bullet.</param>
    /// <param name="damage">Damage at point blank.</param>
    /// <param name="falloff">0..1, fraction of damage lost at max range (linear).</param>
    protected void FireBullet(Vector3 direction, LayerMask hitMask, float range, float damage, float falloff = 0f)
    {
        Vector3 origin = FirePoint.position;
        Vector3 hitPoint = origin + direction * range;

        if (Physics.Raycast(origin, direction, out RaycastHit hit, range, hitMask, QueryTriggerInteraction.Ignore))
        {
            hitPoint = hit.point;

            IDamageable damageable = hit.collider.GetComponentInParent<IDamageable>();
            bool isOwner = owner != null && hit.collider.transform.IsChildOf(owner.transform);

            if (damageable != null && !isOwner)
            {
                float finalDamage = damage * (1f - falloff * (hit.distance / range));
                Damage_Utils.Apply(damageable, finalDamage, hit.point, direction, owner);
            }
        }

        Debug.DrawLine(origin, hitPoint, Color.yellow, 0.1f);
        SpawnTrail(origin, hitPoint);
    }

    protected void SpawnTrail(Vector3 origin, Vector3 hitPoint)
    {
        RecordShot(hitPoint);
        SpawnTrailVisual(origin, hitPoint);
    }

    /// <summary>Remembers where a bullet / projectile of the current shot went (for network replication).</summary>
    protected void RecordShot(Vector3 endPoint) => shotEnds.Add(endPoint);

    // ---------- Remote shots (another player fired: visuals only) ----------

    /// <summary>
    /// Replays a shot fired by this weapon's owner on another machine: sound + tracers.
    /// Never deals damage (the shooter's machine already did).
    /// </summary>
    public virtual void PlayRemoteShot(Vector3 origin, Vector3[] ends, LayerMask hitMask)
    {
        PlayShootSfx();
        if (ends == null) return;

        foreach (Vector3 end in ends) SpawnTrailVisual(origin, end);
    }

    protected void PlayShootSfx()
    {
        if (data.shootSfx != null && audioSource != null) audioSource.PlayOneShot(data.shootSfx);
    }

    private void SpawnTrailVisual(Vector3 origin, Vector3 hitPoint)
    {
        if (data.bulletTrailPrefab == null) return;

        TrailRenderer trail = Instantiate(data.bulletTrailPrefab, origin, Quaternion.identity);
        StartCoroutine(MoveTrail(trail, hitPoint));
    }

    private IEnumerator MoveTrail(TrailRenderer trail, Vector3 hitPoint)
    {
        float t = 0f;
        Vector3 start = trail.transform.position;

        while (t < 1f)
        {
            t += Time.deltaTime / Mathf.Max(0.01f, data.trailTravelTime);
            trail.transform.position = Vector3.Lerp(start, hitPoint, Mathf.Clamp01(t));
            yield return null;
        }

        Destroy(trail.gameObject, data.trailDuration);
    }

    // ---------- Reload ----------

    public void StartReload()
    {
        if (IsReloading || CurrentAmmo >= data.magSize) return;
        if (!data.infiniteAmmo && ReserveAmmo <= 0) return;

        reloadRoutine = StartCoroutine(Reload());
    }

    private IEnumerator Reload()
    {
        IsReloading = true;
        OnReloadStateChanged?.Invoke(true);
        if (data.reloadSfx != null) audioSource.PlayOneShot(data.reloadSfx);

        yield return new WaitForSeconds(data.reloadTime);

        int needed = data.magSize - CurrentAmmo;

        if (data.infiniteAmmo)
        {
            CurrentAmmo = data.magSize;
        }
        else
        {
            int loaded = Mathf.Min(needed, ReserveAmmo);
            CurrentAmmo += loaded;
            ReserveAmmo -= loaded;
        }

        IsReloading = false;
        reloadRoutine = null;
        OnAmmoChanged?.Invoke(CurrentAmmo, ReserveAmmo);
        OnReloadStateChanged?.Invoke(false);
    }

    private void CancelReload()
    {
        if (reloadRoutine != null) StopCoroutine(reloadRoutine);
        reloadRoutine = null;

        if (IsReloading)
        {
            IsReloading = false;
            OnReloadStateChanged?.Invoke(false);
        }
    }

    public void AddAmmo(int amount)
    {
        ReserveAmmo += amount;
        OnAmmoChanged?.Invoke(CurrentAmmo, ReserveAmmo);
    }

    // ---------- Interaction (pick up with E) ----------

    public string GetPrompt(GameObject interactor)
    {
        string weaponName = data != null && !string.IsNullOrEmpty(data._name) ? data._name : name;
        return $"Pick up {weaponName}";
    }

    public bool CanInteract(GameObject interactor) =>
        !IsEquipped && (PickupGate == null || PickupGate.CanPickup(this, interactor));

    public void Interact(GameObject interactor)
    {
        if (PickupGate != null && PickupGate.TryHandlePickup(this, interactor)) return;

        Player_Weapons weapons = interactor.GetComponent<Player_Weapons>();
        if (weapons != null) weapons.Equip(this);
    }

    // ---------- Equip / Drop ----------

    public virtual void Equip(Transform socket, GameObject newOwner)
    {
        StopLaunch();
        owner = newOwner;

        SetPhysicsActive(false);

        transform.SetParent(socket, false);
        transform.localPosition = Vector3.zero;
        transform.localRotation = Quaternion.identity;

        OnAmmoChanged?.Invoke(CurrentAmmo, ReserveAmmo);
    }

    /// <summary>
    /// Throws the weapon (lying in the world) in an arc to <paramref name="groundPosition"/>.
    /// Scripted, not physics, so it lands on the same spot on every machine.
    /// </summary>
    public void LaunchTo(Vector3 groundPosition, float duration, float arcHeight)
    {
        if (IsEquipped) return;
        StopLaunch();
        launchRoutine = StartCoroutine(LaunchRoutine(groundPosition + Vector3.up * dropHeight, duration, arcHeight));
    }

    private IEnumerator LaunchRoutine(Vector3 end, float duration, float arcHeight)
    {
        Vector3 start = transform.position;
        float t = 0f;

        while (t < duration && !IsEquipped)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / Mathf.Max(0.01f, duration));
            Vector3 p = Vector3.Lerp(start, end, k);
            p.y += Mathf.Sin(k * Mathf.PI) * arcHeight; // up and down
            transform.position = p;
            yield return null;
        }

        if (!IsEquipped) transform.position = end;
        launchRoutine = null;
    }

    private void StopLaunch()
    {
        if (launchRoutine != null) StopCoroutine(launchRoutine);
        launchRoutine = null;
    }

    public virtual void Drop(Vector3 groundPosition)
    {
        StopLaunch();
        CancelReload();
        owner = null;

        transform.SetParent(null, true);
        transform.SetPositionAndRotation(groundPosition + Vector3.up * dropHeight, Quaternion.identity);

        SetPhysicsActive(true);
    }

    private void SetPhysicsActive(bool active)
    {
        foreach (Collider col in colliders) col.enabled = active;

        if (rb != null)
        {
            rb.isKinematic = true; // weapons don't roll around; they float in place to be picked up
            rb.useGravity = false;
        }
    }
}