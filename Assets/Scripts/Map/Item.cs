using Mirror;
using UnityEngine;
using HR.Object.Player;

namespace HR.Map{
public abstract class Item : NetworkBehaviour
{
    [ServerCallback]
    void OnTriggerEnter(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;
        if (!character.CanPickupItems) return; // e.g. riding a UFO mount

        // Solo Mode tutorial-trigger flag (see LevelEventTrigger.PickedUpItem) -
        // already server-side here ([ServerCallback]), no Command needed.
        character.TutorialPickedUpItem = true;
        Apply(character);
        NetworkServer.Destroy(gameObject);
    }

    protected abstract void Apply(CharacterBase character);

    // Called by BushBlock on the server (OnTriggerEnter/Exit/Break) - not
    // team-relative like CharacterBase.SetHiddenInBush: nobody (not even the
    // owner's own team) should be able to tell what's sitting under grass
    // until it's uncovered, so every peer just disables the renderers
    // outright.
    [SyncVar(hook = nameof(OnHiddenInBushChanged))] bool isHiddenInBush;
    [Server]
    public void SetHiddenInBush(bool hidden)
    {
        isHiddenInBush = hidden;
    }
    void OnHiddenInBushChanged(bool _, bool hidden)
    {
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            renderer.enabled = !hidden;
        }
    }
}
}
