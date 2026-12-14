using System.Collections;
using UnityEngine;
using Mirror;

namespace HR.Map{
// Added dynamically (AddComponent, not baked into Yukimin.prefab) to a
// Yukimin instance spawned by LamySkill.SpawnYukimin on top of an already-
// occupied cell instead of skipping that direction. Plain MonoBehaviour,
// not NetworkBehaviour - Mirror's [Server]/[ServerCallback] weaving only
// applies to NetworkBehaviour subclasses, so it isn't used here, but every
// entry point (Init/PromoteToGround) is already only ever called from
// server-authoritative code (LamySkill.Activate's own [Command],
// PushableBlock/DestructibleBlock's own [Server] Break()). Added before
// NetworkServer.Spawn, so only the server's (and, on a host, the local
// client's) own copy of the object ever runs this - a remote client's
// separately-spawned copy of the prefab has no stacking behavior of its
// own, same existing gap as PushableBlock's own push slide never reaching
// remote clients (no NetworkTransform on this prefab).
//
// While riding, this Yukimin's own GridCell/PushableBlock/Collider are kept
// disabled (see LamySkill.SpawnYukimin) - it isn't independently pushable
// or breakable, isn't registered with GridManager at all, and just rides
// the base block's position every frame. Two ways out of that state:
//   1. The base is Wall (never destroyed) - ExpireAfterDelay times out on
//      its own and despawns this Yukimin.
//   2. The base is Destructible/Pushable and disappears - PushableBlock/
//      DestructibleBlock's own Break() hands off to PromoteToGround()
//      directly for the common case, but LateUpdate below also notices
//      baseTransform having gone Unity-null on its own and promotes too -
//      so this falls down no matter HOW the base ends up gone (a future
//      chain-reaction/sandbox-reset path included), not just through the
//      two Break() methods this was originally wired to.
public class YukiminPassenger : MonoBehaviour
{
    [SerializeField] float wallExpireAfterSeconds = 6f;
    [SerializeField] float fadeOutDuration = 1f;
    [SerializeField] float promoteFallDuration = 0.25f;

    Transform baseTransform;
    float stackHeight;
    float groundHeight;
    Vector2Int baseCoord;
    bool promoted;
    // Only set for a Wall base (see Init) - cleared once this Yukimin
    // expires so a later cast can stack a new one on the same Wall.
    BlockStackHolder stackHolder;

    // baseT: the block being ridden. stackHeightAboveBase: how high above
    // baseT's own position this Yukimin sits while riding. groundHeightY:
    // this Yukimin's own resting height once PromoteToGround lands it on
    // bare floor (same formula LamySkill already uses for a non-stacked
    // spawn). permanentBase: true for a Wall base, which starts the expiry
    // timer since nothing will ever call PromoteToGround for it - holder is
    // that Wall's own BlockStackHolder, so the timer can clear its
    // Passenger slot back to null once this Yukimin is gone. coord: the
    // cell both this Yukimin and the base occupy - kept here since the
    // base itself won't be around any more to ask once it disappears.
    public void Init(Transform baseT, float stackHeightAboveBase, float groundHeightY, bool permanentBase, BlockStackHolder holder, Vector2Int coord)
    {
        baseTransform = baseT;
        stackHeight = stackHeightAboveBase;
        groundHeight = groundHeightY;
        stackHolder = holder;
        baseCoord = coord;
        if (permanentBase) StartCoroutine(ExpireAfterDelay());
    }

    void LateUpdate()
    {
        if (promoted) return;
        // Unity's overloaded null check - true once the base's underlying
        // object is actually gone, whatever destroyed it.
        if (baseTransform == null)
        {
            PromoteToGround(baseCoord);
            return;
        }
        Vector3 basePos = baseTransform.position;
        transform.position = new Vector3(basePos.x, basePos.y + stackHeight, basePos.z);
    }

    public void PromoteToGround(Vector2Int coord)
    {
        if (promoted) return;
        promoted = true;
        baseTransform = null;

        GetComponent<GridCell>().enabled = true;
        GetComponent<PushableBlock>().enabled = true;
        Collider col = GetComponent<Collider>();
        if (col != null) col.enabled = true;

        StartCoroutine(FallToGround(coord));
    }

    IEnumerator FallToGround(Vector2Int coord)
    {
        Vector3 start = transform.position;
        Vector3 end = GridManager.Instance.GridToWorld(coord) + Vector3.up * groundHeight;
        float t = 0f;
        while (t < promoteFallDuration)
        {
            t += Time.deltaTime;
            transform.position = Vector3.Lerp(start, end, t / promoteFallDuration);
            yield return null;
        }
        transform.position = end;
    }

    IEnumerator ExpireAfterDelay()
    {
        yield return new WaitForSeconds(wallExpireAfterSeconds);

        // Shrink-to-nothing stand-in for a true alpha fade - this project's
        // placeholder materials (ProceduralShapes.ApplyColor) are opaque
        // URP Unlit, so an alpha ramp alone wouldn't actually show; scaling
        // down reads the same "fading away" beat without needing to flip
        // the material to a transparent surface type.
        Vector3 startScale = transform.localScale;
        float t = 0f;
        while (t < fadeOutDuration)
        {
            t += Time.deltaTime;
            transform.localScale = Vector3.Lerp(startScale, Vector3.zero, t / fadeOutDuration);
            yield return null;
        }

        if (stackHolder != null) stackHolder.Passenger = null;
        NetworkServer.Destroy(gameObject);
    }
}
}
