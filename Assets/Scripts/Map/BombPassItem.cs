using UnityEngine;
using HR.Object.Player;

namespace HR.Map{
// Permanent for the rest of the match (same as BombPowerItem/BombCountItem/
// SpeedItem) - lets the holder walk straight through any bomb, including
// one that's already gone solid (see BombBase's own playersOnBomb/trigger
// toggle - this just bypasses that collision outright).
public class BombPassItem : Item
{
    protected override void Apply(CharacterBase character)
    {
        character.GrantBombPass();
    }
}
}
