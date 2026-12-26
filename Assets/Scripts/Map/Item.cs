using Mirror;
using UnityEngine;
using HR.Object.Player;

namespace HR.Map{
public abstract class Item : NetworkBehaviour
{
    [Tooltip("Degrees per second this item spins in place around its own vertical axis - purely cosmetic.")]
    [SerializeField] float spinSpeed = 90f;
    // SyncVar (not just a local flag each peer decides for itself) so a
    // subclass that needs to suppress this for a while - e.g. KanadeSignItem
    // mid-flight, which shouldn't spin until it actually lands - has every
    // peer agree on when spinning starts, not just whichever one happens to
    // run the server-only code that toggles it.
    [SyncVar] protected bool spinEnabled = true;
    void Update()
    {
        if (!spinEnabled) return;
        transform.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);
    }

    [ServerCallback]
    void OnTriggerEnter(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;
        if (!character.CanPickupItems) return; // e.g. riding a UFO mount
        if (pickupRestricted && character != restrictedOwner) return;

        // Solo Mode tutorial-trigger flag (see LevelEventTrigger.PickedUpItem) -
        // already server-side here ([ServerCallback]), no Command needed.
        character.TutorialPickedUpItem = true;
        Apply(character);
        NetworkServer.Destroy(gameObject);
    }

    // Two independent, reusable on/off switches any Item (not just one
    // particular character's own skill-dropped item) might want - exposed
    // as plain toggles instead of virtual overrides, so a future item can
    // just flip them rather than needing its own subclass logic.

    // Off (default): anyone can pick this up, same as before. On: only the
    // character passed to RestrictPickupTo can - everyone else still sees
    // it sitting there, just can't collect it (e.g. Kanade's Monday Sign,
    // reclaimable only by the character who dropped it).
    [SerializeField] bool pickupRestricted = false;
    CharacterBase restrictedOwner;
    public void RestrictPickupTo(CharacterBase character)
    {
        pickupRestricted = true;
        restrictedOwner = character;
    }

    // Off (default): a bomb blast destroys this like any other item
    // (ExplosionSegment.OnTriggerEnter). On: it survives being caught in
    // one, same as it already survives everyone else just walking over it.
    [SerializeField] bool blastImmune = false;
    public bool BlastImmune => blastImmune;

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
