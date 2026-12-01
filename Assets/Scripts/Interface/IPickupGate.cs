using UnityEngine;

/// <summary>
/// Lets something else decide how a weapon on the ground is picked up.
/// Weapon_Crate uses it in multiplayer: every machine has a copy of the rolled weapon,
/// so the host must decide who gets it (first to press E) before anyone equips it.
/// </summary>
public interface IPickupGate
{
    /// <summary>False while a pickup of this weapon is already being decided.</summary>
    bool CanPickup(Weapon weapon, GameObject interactor);

    /// <summary>Return true if the gate handled it (the weapon must NOT equip itself now).</summary>
    bool TryHandlePickup(Weapon weapon, GameObject interactor);
}
