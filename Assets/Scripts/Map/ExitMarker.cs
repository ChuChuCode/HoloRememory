using UnityEngine;

namespace HR.Map{
// Dropped by MapLoader wherever a text map uses the 'E' symbol (open floor,
// same as '.', just also marked) - an explicit, authored "the exit is here"
// position for Solo Mode tutorial levels whose exit isn't simply wherever
// the last DestructibleBlock happened to be standing (see
// DestructibleBlock.Break(), which looks for this before falling back to
// the block's own coordinate). Bare marker with no visuals of its own - the
// level's own LevelEvent chain is what actually shows a TutorialWaypointMarker
// there once the block breaks. A map with no 'E' symbol never spawns one, so
// every existing map (no ExitMarker in the scene) is unaffected.
public class ExitMarker : MonoBehaviour
{
}
}
