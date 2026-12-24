using UnityEngine;

namespace HR.Map{
// Prefab-authored marker (never added/removed at runtime) for a Sandbox
// placeable that's a standing, uncontrolled "human" target (e.g. "Dummy
// (Person)" - see SandboxPanelController/CharacterBase.CmdPlaceSandboxObject).
// CharacterBase.Awake() checks for this BEFORE deciding which list to join
// (Network_Manager.Player_List vs SandboxTargetCharacters) - Awake() runs
// synchronously inside Instantiate(), before the instantiating code (e.g.
// CmdPlaceSandboxObject) regains control, so a flag set afterward would
// always be too late to change which list Awake() already joined. Living on
// the prefab itself is the only way to make that choice in time.
public class SandboxStandingTargetMarker : MonoBehaviour
{
}
}
