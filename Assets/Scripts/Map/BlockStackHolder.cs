using UnityEngine;

namespace HR.Map{
// Added dynamically (AddComponent, not baked into any prefab) to a
// Destructible/Pushable block the instant Lamy's Yukimin Summon stacks a
// Yukimin on top of it instead of skipping that cell (see
// LamySkill.SpawnYukimin) - lets the block's own Break() hand off to the
// riding passenger (promote it to ground level) instead of just taking it
// down with the block. A Wall base never has one of these at all - it's
// never destroyed, so there's nothing to hand off to (see YukiminPassenger's
// own wall-expiry timer instead).
public class BlockStackHolder : MonoBehaviour
{
    public YukiminPassenger Passenger;
}
}
