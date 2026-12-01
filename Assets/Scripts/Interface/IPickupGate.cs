using UnityEngine;

/// <summary>
/// Lets something else decide how a weapon on the ground is picked up.
/// Weapon_Crate uses it in multiplayer: every machine has a copy of the rolled weapon,
/// so the host must decide who gets it (first to press E) before anyone equips it.
/// </summary>
public interface IPickupGate
{
    //False while a pickup of this weapon is already being decided
    bool CanPickup(Weapon weapon, GameObject interactor);

    //Return true if the gate handled it (the weapon must NOT equip itself now)
    bool TryHandlePickup(Weapon weapon, GameObject interactor);
}
