using UnityEngine;
using UnityEngine.UI;
using TMPro;
using HR.Network;
using HR.Network.Select;
using HR.Object.Player;

namespace HR.Map{
// Entirely self-building uGUI, same "no prefab/scene asset needed" spirit as
// TutorialWaypointMarker's own primitive-built visuals - lets the whole
// debug sandbox feature ship without hand-authoring a new Canvas/button
// hierarchy into Game_Map_Runtime.unity. Added at runtime via
// CharacterBase.Start()'s SandboxModeActive branch, alongside
// SandboxPlacementController.
public class SandboxPanelController : MonoBehaviour
{
    CharacterBase owner;
    SandboxPlacementController placementController;

    void Awake()
    {
        owner = GetComponent<CharacterBase>();
        placementController = GetComponent<SandboxPlacementController>();
    }

    void Start()
    {
        Network_Manager manager = owner.Manager;

        // Parented under this character (not left as a scene root) so it's
        // destroyed automatically along with it - CmdDebugSwapCharacter
        // destroys the old character and spawns a new one (with its own
        // fresh SandboxPanelController), and without this the old canvas
        // would linger, stacking a duplicate panel on every swap.
        GameObject canvasObj = new GameObject("SandboxPanelCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObj.transform.SetParent(transform, false);
        Canvas canvas = canvasObj.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        Transform characterPanel = BuildPanel(canvasObj.transform, "Characters", new Vector2(0, 1), new Vector2(10, -10));
        foreach (CharacterSelectComponent character in manager.characterSelectComponentsList)
        {
            if (character == null) continue;
            int characterId = character.ID; // local copy - the closure below captures by reference otherwise
            AddButton(characterPanel, character.CharacterName, () => owner.CmdDebugSwapCharacter(characterId));
        }

        Transform placeablePanel = BuildPanel(canvasObj.transform, "Placeables", new Vector2(1, 1), new Vector2(-10, -10));
        // First, not last - the one you'll reach for constantly while
        // iterating on a test setup, same reasoning as a toolbar's eraser
        // always living in a fixed, easy-to-reach spot.
        AddButton(placeablePanel, "Clear", () => placementController.SetClearMode());
        foreach (SandboxPlaceableData placeable in manager.sandboxPlaceableList)
        {
            if (placeable == null) continue;
            int placeableId = placeable.ID;
            AddButton(placeablePanel, placeable.DisplayName, () => placementController.SetSelectedPlaceable(placeableId));
        }

        Transform toolsPanel = BuildPanel(canvasObj.transform, "Tools", new Vector2(0, 0), new Vector2(10, 10));
        AddButton(toolsPanel, "Refill Skill", () => owner.CmdDebugRefillSkill());
        AddButton(toolsPanel, "+1 Bomb Count", () => owner.CmdDebugAddBombCount(1));
        AddButton(toolsPanel, "+1 Bomb Power", () => owner.CmdDebugAddBombPower(1));
        AddButton(toolsPanel, "+0.5 Move Speed", () => owner.CmdDebugAddMoveSpeed(0.5f));
        // Last, not first - distinct from everything above it (those all
        // build a test setup up, this tears the whole thing back down), same
        // reasoning as "Clear" being first in Placeables for the opposite
        // extreme.
        AddButton(toolsPanel, "Full Reset", () => owner.CmdDebugFullReset());
    }

    Transform BuildPanel(Transform parent, string title, Vector2 anchor, Vector2 anchoredPos)
    {
        GameObject panel = new GameObject(title + "Panel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        panel.transform.SetParent(parent, false);

        RectTransform rt = panel.GetComponent<RectTransform>();
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = anchor;
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = new Vector2(220, 0);

        panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);

        VerticalLayoutGroup layout = panel.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 8, 8);
        layout.spacing = 4;
        layout.childControlHeight = false;
        layout.childControlWidth = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        panel.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        AddLabel(panel.transform, title);
        return panel.transform;
    }

    void AddLabel(Transform parent, string text)
    {
        GameObject labelObj = new GameObject("Title", typeof(RectTransform), typeof(LayoutElement), typeof(TextMeshProUGUI));
        labelObj.transform.SetParent(parent, false);
        labelObj.GetComponent<LayoutElement>().preferredHeight = 32;
        TextMeshProUGUI label = labelObj.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 26;
        label.fontStyle = FontStyles.Bold;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
    }

    void AddButton(Transform parent, string text, System.Action onClick)
    {
        GameObject buttonObj = new GameObject(text + "Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        buttonObj.transform.SetParent(parent, false);
        buttonObj.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.15f);
        buttonObj.GetComponent<LayoutElement>().preferredHeight = 42;
        buttonObj.GetComponent<Button>().onClick.AddListener(() => onClick());

        GameObject textObj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObj.transform.SetParent(buttonObj.transform, false);
        RectTransform textRt = textObj.GetComponent<RectTransform>();
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;

        TextMeshProUGUI label = textObj.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 20;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
    }
}
}
