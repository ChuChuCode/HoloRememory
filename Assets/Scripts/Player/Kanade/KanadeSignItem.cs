using System.Collections;
using Mirror;
using UnityEngine;
using HR.Map;

namespace HR.Object.Player{
// Otonose Kanade's dropped "Monday Sign" (see KanadeSkill.OnShieldBroken) -
// a genuine Item subclass (so it gets Item's own spin-in-place, pickup
// gating, bush-hiding, etc. for free). Pickup is restricted to the one
// character who dropped it via Item.RestrictPickupTo (everyone else can
// still see it sitting there, just can't collect it) - blastImmune is
// baked true directly on the prefab (Item's own serialized switch) rather
// than set here, since it's always on for this item, not something that
// depends on which character dropped it.
public class KanadeSignItem : Item
{
    public void SetOwner(CharacterBase character)
    {
        RestrictPickupTo(character);
    }

    protected override void Apply(CharacterBase character)
    {
        character.GetComponent<KanadeSkill>()?.OnSignRecovered();
    }

    Collider col;
    void Awake()
    {
        col = GetComponent<Collider>();
    }

    // Thrown from wherever Kanade's hands were (see KanadeSkill.DropSign)
    // to its actual landing cell - a visible arc instead of just appearing
    // there, same sine-arc idiom as CharacterBase.HopRoutine. Server-only;
    // this item's own NetworkTransform (server authority) replicates the
    // resulting position writes out to every client on its own.
    //
    // Trigger disabled for the whole flight: it's spawned basically
    // overlapping owner's own collider (right where the held sign prop
    // was), so without this, Item's own OnTriggerEnter would fire - and
    // destroy it - the instant it's spawned, before the throw ever had a
    // chance to actually play (it would just seem to vanish into thin air).
    // Spin (Item.spinEnabled, a SyncVar) is held off the same way, so it
    // doesn't start tumbling in place mid-flight - only once it's actually
    // landed, in lockstep with the trigger coming back on.
    [Server]
    public void ThrowTo(Vector3 destination, float duration, float arcHeight)
    {
        StartCoroutine(ThrowRoutine(destination, duration, arcHeight));
    }
    IEnumerator ThrowRoutine(Vector3 destination, float duration, float arcHeight)
    {
        if (col != null) col.enabled = false;
        spinEnabled = false;
        Vector3 start = transform.position;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            Vector3 flat = Vector3.Lerp(start, destination, t);
            float arc = arcHeight * Mathf.Sin(t * Mathf.PI);
            transform.position = new Vector3(flat.x, flat.y + arc, flat.z);
            yield return null;
        }
        transform.position = destination;
        if (col != null) col.enabled = true;
        spinEnabled = true;
    }
}
}
