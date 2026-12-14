using UnityEngine;
using HR.Object.Player;

namespace HR.Map{
// Permanent for the rest of the match (same as BombPowerItem/BombCountItem/
// SpeedItem) - lets the holder walk straight through Destructible blocks
// only. Wall (indestructible) and Pushable crates stay solid regardless -
// see CharacterBase.OnCollisionEnter's own DestructibleBlock-only check.
public class WallPassItem : Item
{
    protected override void Apply(CharacterBase character)
    {
        character.GrantWallPass();
    }
}
}
