using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Skill;
using HR.Map;
using HR.Object.Minions;

namespace HR.Object.Player{
// Dice Roll: rolls a die (1-6) and places that many free bombs, each aimed
// near a random OTHER living character or monster, never the caster - the
// die-face UI (DiceFaceDisplay) is pure flavor playing catch-up to a result
// that's already final server-side, same "decide first, animate second"
// idiom as Yukimin's placeholder fall (see YukiminPassenger) - a REAL
// physics die has no guaranteed settle time, which would fight WindUpTime
// being near-instant like every other P0 skill.
//
// Simplified down from an earlier 6-completely-different-effects version
// (Roadblock/Chaos Swap/Dice Bomb/Absolute Chaos/Reversal/Jackpot) - that
// Jackpot face itself had already been reworked once already, after the
// original "bombs around the caster, detonated instantly with no fuse"
// version turned out to be a near-guaranteed suicide button. Targeting
// others instead of the caster removes the self-kill risk entirely, and
// letting each bomb pick its target independently means a single unlucky
// target can eat several at once rather than always spreading evenly. With
// no one else around at all (e.g. solo testing), falls back to scattering
// the bombs at random clear cells anywhere on the map instead of wasting
// the roll.
public class BaeSkill : CharacterSkillBase
{
    [Header("Dice Bomb")]
    [SerializeField] BombBase bombPrefab;
    [SerializeField] int targetRadius = 2;
    [Header("Dice Face UI (placeholder - assign dice_1..dice_6 sprites, in order, size 6)")]
    [SerializeField] Sprite[] diceFaceSprites = new Sprite[6];
    [SerializeField] Vector3 diceDisplayOffset = new Vector3(0f, 1.6f, 0f);
    [SerializeField] float diceSpinFrameTime = 0.05f;
    [SerializeField] float diceSpinDuration = 0.3f;

    protected override bool Activate()
    {
        int bombCount = Random.Range(1, 7); // 1-6
        RpcShowDiceRoll(bombCount);
        // The result is final the instant it's rolled, but spawning the
        // bombs right away made them appear before the dice UI even
        // finished spinning - wait out the same spin duration the display
        // plays so the bombs actually land when the die does.
        StartCoroutine(SpawnBombsAfterSpin(bombCount));
        return true;
    }

    IEnumerator SpawnBombsAfterSpin(int bombCount)
    {
        yield return new WaitForSeconds(diceSpinDuration);
        SpawnBombs(bombCount);
    }

    void SpawnBombs(int bombCount)
    {
        if (bombPrefab == null) return;

        List<Transform> targets = CollectBombableTargets();

        for (int i = 0; i < bombCount; i++)
        {
            Vector2Int? cell;
            if (targets.Count > 0)
            {
                // Each bomb picks independently, so the same unlucky target
                // can catch more than one - not an even split by design.
                Transform target = targets[Random.Range(0, targets.Count)];
                cell = FindClearCellNear(target.position);
            }
            else
            {
                // Nobody else around to aim at (e.g. solo testing) - still do
                // something instead of wasting the whole roll, just scattered
                // anywhere clear on the map.
                cell = GridManager.Instance.TryGetRandomClearCoord(out Vector2Int randomCoord) ? randomCoord : (Vector2Int?)null;
            }
            if (cell == null) continue; // nowhere clear to place this one - skip just this bomb

            Vector3 spawnPos = GridManager.Instance.GridToWorld(cell.Value);
            BombBase bomb = Instantiate(bombPrefab, spawnPos, Quaternion.identity);
            bomb.SetOwner(owner);
            bomb.SetPower(owner.bombPower);
            bomb.SetCountsTowardBombLimit(false); // free bomb - doesn't touch the caster's normal bombAmount
            bomb.SetBlastImmuneCharacter(owner); // these are aimed at everyone else - the caster shouldn't eat one just for standing near their own target
            NetworkServer.Spawn(bomb.gameObject);
            // Normal fuse - whoever it lands near gets the same reaction
            // window a placed bomb always gives, not an instant no-warning
            // detonation.
        }
    }

    List<Transform> CollectBombableTargets()
    {
        List<Transform> targets = new List<Transform>();
        foreach (CharacterBase candidate in owner.Manager.Player_List)
        {
            if (candidate == owner || candidate.isDead) continue;
            targets.Add(candidate.transform);
        }
        // Same Sandbox-testability carve-out as every other skill's own
        // target scans - lets this be tested solo too.
        foreach (CharacterBase candidate in owner.Manager.SandboxTargetCharacters)
        {
            if (candidate == null || candidate == owner || candidate.isDead) continue;
            targets.Add(candidate.transform);
        }
        foreach (Minion minion in owner.Manager.Minion_List)
        {
            if (minion == null || minion.isDead) continue;
            targets.Add(minion.transform);
        }
        return targets;
    }

    // Any clear cell within targetRadius of the target counts, not just its
    // own tile or its 4 neighbors - the target's own tile is a valid
    // landing spot too.
    Vector2Int? FindClearCellNear(Vector3 worldPos)
    {
        Vector2Int origin = GridManager.Instance.WorldToGrid(worldPos);
        List<Vector2Int> candidates = new List<Vector2Int>();
        for (int x = -targetRadius; x <= targetRadius; x++)
        {
            for (int z = -targetRadius; z <= targetRadius; z++)
            {
                Vector2Int coord = origin + new Vector2Int(x, z);
                if (!GridManager.Instance.IsOccupied(coord)) candidates.Add(coord);
            }
        }
        if (candidates.Count == 0) return null;
        return candidates[Random.Range(0, candidates.Count)];
    }

    [ClientRpc]
    void RpcShowDiceRoll(int face)
    {
        DiceFaceDisplay display = DiceFaceDisplay.Spawn(transform, diceDisplayOffset);
        display.Play(diceFaceSprites, face, diceSpinFrameTime, diceSpinDuration);
    }
}
}
