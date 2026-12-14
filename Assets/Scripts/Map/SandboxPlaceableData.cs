using UnityEngine;

namespace HR.Map{
// Auto-loaded from Assets/Resources/Data/SandboxPlaceable (same pattern as
// CharacterSelectComponent/MapConfig - see Network_Manager.Awake) - the
// debug sandbox's placeable-object list reads this instead of a hardcoded
// switch, so adding a new placeable is just dropping another asset in that
// folder.
[CreateAssetMenu(fileName = "SandboxPlaceable", menuName = "HoloBomber/Sandbox Placeable")]
public class SandboxPlaceableData : ScriptableObject
{
    public int ID;
    public string DisplayName;
    public GameObject Prefab;
}
}
