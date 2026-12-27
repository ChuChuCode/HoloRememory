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

        // Too many characters now for a fixed-position vertical list without
        // covering the Placeables/Tools panels below it - moved to the
        // top-center strip GameHUDManager's own 8-player bar occupies
        // during a real match (that bar is hidden entirely while
        // manager.SandboxModeActive - see its own comment - so this screen
        // real estate otherwise sits empty here) and scrolls horizontally
        // instead of growing taller with every new character.
        Transform characterContent = BuildScrollableCharacterPanel(canvasObj.transform);
        foreach (CharacterSelectComponent character in manager.characterSelectComponentsList)
        {
            if (character == null) continue;
            int characterId = character.ID; // local copy - the closure below captures by reference otherwise
            AddButton(characterContent, character.CharacterName, () => owner.CmdDebugSwapCharacter(characterId), fixedWidth: 140);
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
        // Lets a test pick which of a real match's two health models to
        // test under (see CharacterBase.CmdDebugSetHealthMode's own
        // comment) without needing to actually start one - e.g. confirming
        // a skill's self-triggered explosion is lethal is only meaningful
        // under OneLife's maxHealth = 1, not this character's much larger
        // default HealthBar-mode maxHealth.
        AddButton(toolsPanel, "Health: 1 Hit", () => owner.CmdDebugSetHealthMode(true));
        AddButton(toolsPanel, "Health: Normal", () => owner.CmdDebugSetHealthMode(false));
        // Last, not first - distinct from everything above it (those all
        // build a test setup up, this tears the whole thing back down), same
        // reasoning as "Clear" being first in Placeables for the opposite
        // extreme.
        AddButton(toolsPanel, "Full Reset", () => owner.CmdDebugFullReset());
    }

    // Horizontal strip, top-center, same footprint GameHUDManager's 8-slot
    // player bar would otherwise sit in during a real match - a ScrollRect
    // (horizontal only) instead of BuildPanel's VerticalLayoutGroup, so an
    // ever-growing character roster scrolls sideways instead of pushing the
    // panel's height past the screen. Returns Content, not the panel root -
    // callers parent each character button there, same as BuildPanel
    // returning the panel for its own AddButton calls.
    Transform BuildScrollableCharacterPanel(Transform parent)
    {
        GameObject panel = new GameObject("CharactersPanel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        RectTransform panelRt = panel.GetComponent<RectTransform>();
        panelRt.anchorMin = new Vector2(0.5f, 1f);
        panelRt.anchorMax = new Vector2(0.5f, 1f);
        panelRt.pivot = new Vector2(0.5f, 1f);
        panelRt.anchoredPosition = new Vector2(0, -10);
        panelRt.sizeDelta = new Vector2(1400, 90);
        panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);

        GameObject viewportObj = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
        viewportObj.transform.SetParent(panel.transform, false);
        RectTransform viewportRt = viewportObj.GetComponent<RectTransform>();
        viewportRt.anchorMin = Vector2.zero;
        viewportRt.anchorMax = Vector2.one;
        viewportRt.offsetMin = new Vector2(8, 8);
        viewportRt.offsetMax = new Vector2(-8, -8);
        // Mask needs a graphic to clip against, but the viewport itself
        // should be invisible - showMaskGraphic hides it while still
        // clipping Content to this rect.
        viewportObj.GetComponent<Image>().color = Color.white;
        viewportObj.GetComponent<Mask>().showMaskGraphic = false;

        GameObject contentObj = new GameObject("Content", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
        contentObj.transform.SetParent(viewportObj.transform, false);
        RectTransform contentRt = contentObj.GetComponent<RectTransform>();
        // Stretched vertically (anchorMin/Max.y = 0/1), not pinned to a
        // single point - a point anchor plus sizeDelta.y = 0 left Content
        // (and therefore every force-expanded button inside it) at zero
        // actual height, rendering nothing despite the layout otherwise
        // being set up correctly. Only x is pinned to the left edge; width
        // still grows from ContentSizeFitter below.
        contentRt.anchorMin = new Vector2(0, 0f);
        contentRt.anchorMax = new Vector2(0, 1f);
        contentRt.pivot = new Vector2(0, 0.5f);
        contentRt.sizeDelta = new Vector2(0, 0);
        contentRt.anchoredPosition = Vector2.zero;

        HorizontalLayoutGroup layout = contentObj.GetComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(4, 4, 4, 4);
        layout.spacing = 4;
        layout.childControlWidth = false;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        contentObj.GetComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scrollRect = panel.AddComponent<ScrollRect>();
        scrollRect.viewport = viewportRt;
        scrollRect.content = contentRt;
        scrollRect.horizontal = true;
        scrollRect.vertical = false;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;

        return contentObj.transform;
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

    // fixedWidth is only meaningful inside the character strip's
    // childControlWidth=false HorizontalLayoutGroup (see
    // BuildScrollableCharacterPanel) - BuildPanel's VerticalLayoutGroup has
    // childControlWidth=true, which stretches every child to the panel's
    // own width regardless of LayoutElement.preferredWidth, so leaving it 0
    // there is a no-op, same as before this parameter existed.
    void AddButton(Transform parent, string text, System.Action onClick, float fixedWidth = 0f)
    {
        GameObject buttonObj = new GameObject(text + "Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        buttonObj.transform.SetParent(parent, false);
        buttonObj.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.15f);
        LayoutElement layoutElement = buttonObj.GetComponent<LayoutElement>();
        layoutElement.preferredHeight = 42;
        if (fixedWidth > 0f) layoutElement.preferredWidth = fixedWidth;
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
