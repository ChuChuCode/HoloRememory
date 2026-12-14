using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using HR.Object.Player;

namespace HR.Map{
// Local-only (plain MonoBehaviour, not NetworkBehaviour) - added at runtime
// via CharacterBase.Start()'s SandboxModeActive branch, never spawned over
// the network. Polls the mouse directly instead of adding a dedicated Input
// Actions map, since this is the only place in the project that needs a raw
// "where did I click in the world" read. Floor is always world Y=0 (see
// GridManager.GridToWorld), so a Plane raycast is enough - no floor
// collider/layer needed, unlike the old dead MiniMap.cs/
// CharacterBase.OnMousePositionInput precedent, which both relied on a
// physics raycast against real colliders.
public class SandboxPlacementController : MonoBehaviour
{
    enum Mode { None, Place, Clear }

    CharacterBase owner;
    Mode mode = Mode.None;
    int selectedPlaceableId = -1;
    static readonly Plane FloorPlane = new Plane(Vector3.up, Vector3.zero);

    // Corner-frame marker, same visual language as Noel's own skill-range
    // preview (ProceduralShapes.BuildCornerFrame) - built once on first
    // selection (not every frame: ProceduralShapes.ApplyColor allocates a
    // fresh Material each call) and just moved/retinted in Update().
    Transform previewFrame;
    Renderer[] previewRenderers;
    Color? previewLastColor;
    static readonly Color ValidColor = Color.green;
    static readonly Color InvalidColor = Color.red;
    // Clear mode always shows this regardless of occupancy - there's
    // nothing "invalid" about clicking an already-empty cell with it.
    static readonly Color ClearColor = new Color(1f, 0.6f, 0f);

    void Awake()
    {
        owner = GetComponent<CharacterBase>();
    }

    // Called by SandboxPanelController when a placeable button is clicked.
    public void SetSelectedPlaceable(int placeableId)
    {
        mode = Mode.Place;
        selectedPlaceableId = placeableId;
        EnsurePreviewBuilt();
    }

    // Called by SandboxPanelController's own "Clear" button - erases
    // whatever occupies the clicked cell instead of placing something.
    public void SetClearMode()
    {
        mode = Mode.Clear;
        EnsurePreviewBuilt();
    }

    void EnsurePreviewBuilt()
    {
        if (previewFrame != null) return;
        previewFrame = ProceduralShapes.BuildCornerFrame(transform, GridManager.Instance.CellSize, ValidColor);
        previewRenderers = previewFrame.GetComponentsInChildren<Renderer>();
        previewLastColor = ValidColor;
    }

    void Update()
    {
        if (mode == Mode.None)
        {
            if (previewFrame != null) previewFrame.gameObject.SetActive(false);
            return;
        }
        // Clicking a sandbox panel button shouldn't ALSO act on whatever
        // world cell happens to be underneath it.
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        bool hasHit = false;
        Vector2Int coord = default;
        if (!overUI && Mouse.current != null && Camera.main != null)
        {
            Vector2 mousePos = Mouse.current.position.ReadValue();
            Ray ray = Camera.main.ScreenPointToRay(mousePos);
            if (FloorPlane.Raycast(ray, out float distance))
            {
                hasHit = true;
                coord = GridManager.Instance.WorldToGrid(ray.GetPoint(distance));
            }
        }

        if (!hasHit)
        {
            previewFrame.gameObject.SetActive(false);
        }
        else
        {
            Vector3 floorPos = GridManager.Instance.GridToWorld(coord);
            previewFrame.gameObject.SetActive(true);
            // Same "above the floor, clear of it" offset NoelSkill/
            // TutorialWaypointMarker already use for a free-standing marker.
            previewFrame.position = new Vector3(floorPos.x, 0.1f, floorPos.z);
            // BuildCornerFrame parents the frame under the character's own
            // transform (with local rotation left at identity), so it
            // otherwise inherits whatever way the character is currently
            // facing - a grid-cell outline has no "facing" of its own, so
            // pin it to world-identity every frame instead of just once.
            previewFrame.rotation = Quaternion.identity;

            Color color;
            if (mode == Mode.Clear)
            {
                color = ClearColor;
            }
            else
            {
                bool valid = !GridManager.Instance.IsPlayerAt(coord);
                color = valid ? ValidColor : InvalidColor;
            }
            if (previewLastColor != color)
            {
                previewLastColor = color;
                foreach (Renderer renderer in previewRenderers) ProceduralShapes.ApplyColor(renderer, color);
            }
        }

        if (!hasHit || overUI) return;
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;

        if (mode == Mode.Clear) owner.CmdClearSandboxCell(coord);
        else owner.CmdPlaceSandboxObject(coord, selectedPlaceableId);
    }
}
}
