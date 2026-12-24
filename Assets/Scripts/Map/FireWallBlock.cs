using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Player;

namespace HR.Map{
// Takanashi Kiara's "Fire Wall": one standalone tile spawned per target cell
// by KiaraSkill.Activate, not a scene-placed/text-map element like every
// other GridCell type. Blocks movement/bomb placement and stops a blast
// exactly like a Wall (see BombBase.SideExoplosion/GetBlastCellsInDirection
// and NoelSkill.ApplyHammerEffect, which all special-case CellType.FireWall
// right alongside CellType.Wall) and is just as impervious - nothing here
// ever breaks it early, it only goes away on its own timer (ExpireRoutine).
// The one way through: Kiara herself always ignores collision with it (see
// CharacterBase.CanPassFireWalls/OnCollisionEnter, the same
// Physics.IgnoreCollision idiom the Wall Pass/Bomb Pass items already use) -
// every other character is fully blocked, same as hitting a real Wall.
[RequireComponent(typeof(GridCell))]
public class FireWallBlock : NetworkBehaviour
{
    GridCell gridCell;
    Collider wallCollider;

    // Same "stand on it without being blocked until everyone's off, then it
    // locks solid" mechanic as BombBase/PushableBlock's own playersOnBomb/
    // playersOnBlock - a character already standing in the target cell the
    // instant this wall ignites can still walk out, but once they (and
    // anyone else who was there) have left, it's solid even against them.
    readonly HashSet<NetworkIdentity> playersOnWall = new();

    void Awake()
    {
        gridCell = GetComponent<GridCell>();
        wallCollider = GetComponent<Collider>();
    }

    public override void OnStartServer()
    {
        if (GridManager.Instance.IsPlayerAt(gridCell.Coord)) wallCollider.isTrigger = true;
    }

    [Server]
    public void Configure(float duration)
    {
        StartCoroutine(ExpireRoutine(duration));
    }

    IEnumerator ExpireRoutine(float duration)
    {
        yield return new WaitForSeconds(duration);
        NetworkServer.Destroy(gameObject);
    }

    [ServerCallback]
    void OnTriggerEnter(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        playersOnWall.Add(character.netIdentity);
    }

    [ServerCallback]
    void OnTriggerExit(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        playersOnWall.Remove(character.netIdentity);
        if (playersOnWall.Count == 0) wallCollider.isTrigger = false;
    }
}
}
