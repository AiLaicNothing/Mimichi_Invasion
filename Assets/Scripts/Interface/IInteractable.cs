using UnityEngine;

/// <summary>
/// Anything the player can use with E (weapons on the ground, crates, doors, shops...).
/// </summary>
public interface IInteractable
{
    string GetPrompt(GameObject interactor);

    bool CanInteract(GameObject interactor);

    void Interact(GameObject interactor);
}
