using UnityEngine;
using Mirror;
using HR.Map;
using HR.Object.Skill;

namespace HR.Object.Player{
// Yukimin Summon: places one pushable "yukimin" mascot in each of the 4
// cells immediately around Lamy - always all 4 cardinal directions at
// once, not just FacingDir. The yukimin itself is just CellType.Pushable
// skinned differently (see YukiminVisual) - pushable, and breaks against a
// bomb/Noel's hammer exactly like a crate already does (PushableBlock.Break,
// called from BombBase.SideExoplosion/NoelSkill.ApplyHammerEffect) - no new
// push/break system of its own.
public class LamySkill : CharacterSkillBase
{
    [Tooltip("Pushable yukimin obstacle prefab - a GridCell(Pushable) + PushableBlock + Collider + NetworkIdentity, the same shape as a real crate prefab, just with YukiminVisual for its own look instead of a crate mesh.")]
    [SerializeField] GameObject yukiminPrefab;

    static readonly Vector2Int[] Directions = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

    protected override bool Activate()
    {
        if (yukiminPrefab == null)
        {
            Debug.LogError($"{name}: LamySkill has no yukiminPrefab assigned.", this);
            return false;
        }

        Vector2Int origin = GridManager.Instance.WorldToGrid(owner.transform.position);
        bool placedAny = false;
        foreach (Vector2Int dir in Directions)
        {
            Vector2Int coord = origin + dir;

            if (GridManager.Instance.IsOccupied(coord))
            {
                if (TryEatBomb(coord))
                {
                    // Bomb's gone now - lands directly on the clear ground,
                    // same as an unoccupied cell, not stacked on anything.
                    SpawnYukimin(coord, GridManager.Instance.IsPlayerAt(coord));
                    placedAny = true;
                }
                else if (TryStackOnExisting(coord))
                {
                    placedAny = true;
                }
                continue;
            }

            // A standing character is NOT skipped like a real obstacle -
            // unlike pushing a block onto someone (still blocked, see
            // PushableBlock.TryPush), landing directly on top of a
            // character at spawn is allowed, same as a placed bomb: they
            // (and anyone else briefly overlapping) can walk out freely,
            // and the moment the last one steps off it locks solid like
            // any other pushable block - including against them walking
            // back in.
            bool landingOnPlayer = GridManager.Instance.IsPlayerAt(coord);
            SpawnYukimin(coord, landingOnPlayer);
            placedAny = true;
        }
        // Wasted attempt (every side already blocked) costs nothing - same
        // philosophy as Korone's Jump aimed at a blocked cell.
        return placedAny;
    }

    void SpawnYukimin(Vector2Int coord, bool landingOnPlayer)
    {
        // Same obstacle-stacking formula as MapLoader.BlockPosition/
        // CharacterBase.CmdPlaceSandboxObject - floor sits at y=0, and a
        // block's pivot is centered half its own rendered height above
        // that.
        Vector3 floorPos = GridManager.Instance.GridToWorld(coord);
        Vector3 spawnPos = floorPos + Vector3.up * (YukiminHeight() * 0.5f);

        GameObject instance = Instantiate(yukiminPrefab, spawnPos, Quaternion.identity);
        NetworkServer.Spawn(instance);
        if (landingOnPlayer) instance.GetComponent<PushableBlock>().ArmInitialOverlap();
    }

    // A live Bomb isn't a real obstacle worth riding on or stacking against -
    // it's about to detonate on its own timer regardless - so Yukimin just
    // eats it instead: Defuse() removes it cleanly (refunding the owner's
    // bomb count same as a normal detonation would, no explosion) and the
    // caller lands a plain, non-stacked Yukimin directly on the now-clear
    // ground.
    bool TryEatBomb(Vector2Int coord)
    {
        if (!GridManager.Instance.TryGetCell(coord, out GridCell existingCell)) return false;
        if (existingCell.type != CellType.Bomb) return false;

        BombBase bomb = existingCell.GetComponent<BombBase>();
        if (bomb != null) bomb.Defuse();
        return true;
    }

    // Already-occupied target cell - stack a Yukimin directly on top of
    // whatever's there (Wall/Destructible/Pushable) instead of skipping
    // this direction, per the user's design. Skipped for a cell that
    // already has a Yukimin riding it (no multi-level towers) - a Bomb cell
    // never reaches here at all, see TryEatBomb above.
    bool TryStackOnExisting(Vector2Int coord)
    {
        if (!GridManager.Instance.TryGetCell(coord, out GridCell existingCell)) return false;

        // One passenger slot per coordinate, Wall included (its own
        // BlockStackHolder just never gets handed off via Break() - see
        // YukiminPassenger's wall-expiry clearing Passenger back to null
        // once that Yukimin is gone, freeing the Wall up for a later cast).
        BlockStackHolder stackHolder = existingCell.GetComponent<BlockStackHolder>();
        if (stackHolder != null && stackHolder.Passenger != null) return false; // already stacked

        bool isWall = existingCell.type == CellType.Wall;
        Renderer existingRenderer = existingCell.GetComponentInChildren<Renderer>();
        float baseHeight = existingRenderer != null ? existingRenderer.bounds.size.y : GridManager.Instance.CellSize;
        float yukiminHeight = YukiminHeight();

        Vector3 floorPos = GridManager.Instance.GridToWorld(coord);
        Vector3 spawnPos = floorPos + Vector3.up * (baseHeight + yukiminHeight * 0.5f);

        GameObject instance = Instantiate(yukiminPrefab, spawnPos, Quaternion.identity);
        // Riding, not a real independent obstacle yet - no pushing, no
        // breaking, until YukiminPassenger.PromoteToGround re-enables these.
        instance.GetComponent<PushableBlock>().enabled = false;
        Collider passengerCollider = instance.GetComponent<Collider>();
        if (passengerCollider != null) passengerCollider.enabled = false;
        // Disabling this Yukimin's own GridCell unregisters it from
        // GridManager - but its OnEnable already registered it a moment
        // ago during Instantiate (synchronous), clobbering the base's own
        // entry in GridManager's single cell-per-coordinate dictionary.
        // Restore the base as this coordinate's registrant once the
        // passenger's GridCell is safely disabled.
        instance.GetComponent<GridCell>().enabled = false;
        GridManager.Instance.Register(coord, existingCell);

        if (stackHolder == null) stackHolder = existingCell.gameObject.AddComponent<BlockStackHolder>();

        YukiminPassenger passenger = instance.AddComponent<YukiminPassenger>();
        passenger.Init(existingCell.transform, baseHeight * 0.5f + yukiminHeight * 0.5f, yukiminHeight * 0.5f, isWall, stackHolder, coord);
        stackHolder.Passenger = passenger;

        NetworkServer.Spawn(instance);
        return true;
    }

    float YukiminHeight()
    {
        Renderer prefabRenderer = yukiminPrefab.GetComponentInChildren<Renderer>();
        return prefabRenderer != null ? prefabRenderer.bounds.size.y : 1f;
    }
}
}
