using UnityEngine;

namespace HR.Map{
// "Walk here next" indicator for a Solo Mode tutorial beat - a spinning
// circular disc on the floor with a bobbing arrow above it pointing down.
// Built entirely from a procedural mesh (no art asset) via ProceduralShapes,
// since this is meant as a functional placeholder - swap the shapes/color
// below for real art later without touching anything else.
//
// Deliberately a plain MonoBehaviour, not a NetworkBehaviour: Solo Mode is
// always host+client in the same process (see LeaveGamePanel.LeaveGame()'s
// comment), so this purely cosmetic object never needs to reach a second
// client - DestructibleBlock.Break() (a [Server] call, but still the same
// process/scene as the renderer in Solo) just Instantiate()s it directly.
public class TutorialWaypointMarker : MonoBehaviour
{
    [SerializeField] Color color = new Color(0.3f, 0.9f, 1f);
    [SerializeField] float discDiameter = 0.9f;
    [SerializeField] float spinSpeed = 45f; // degrees/sec
    [SerializeField] float arrowHoverHeight = 1.2f;
    [SerializeField] float bobHeight = 0.2f;
    [SerializeField] float bobSpeed = 2f;

    Transform disc;
    Transform arrow;

    void Awake()
    {
        disc = BuildDisc();
        arrow = BuildArrow();
    }

    void Update()
    {
        disc.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);
        float bob = Mathf.Sin(Time.time * bobSpeed) * bobHeight;
        arrow.localPosition = new Vector3(0f, arrowHoverHeight + bob, 0f);
    }

    Transform BuildDisc()
    {
        GameObject discObj = new GameObject("Disc");
        discObj.transform.SetParent(transform, false);
        discObj.transform.localPosition = new Vector3(0f, 0.1f, 0f); // above the floor, clear of it
        MeshFilter filter = discObj.AddComponent<MeshFilter>();
        filter.mesh = ProceduralShapes.BuildDiscMesh(discDiameter * 0.5f, segments: 24);
        MeshRenderer renderer = discObj.AddComponent<MeshRenderer>();
        ProceduralShapes.ApplyColor(renderer, color);
        return discObj.transform;
    }

    Transform BuildArrow()
    {
        GameObject arrowObj = new GameObject("Arrow");
        arrowObj.transform.SetParent(transform, false);
        MeshFilter filter = arrowObj.AddComponent<MeshFilter>();
        filter.mesh = ProceduralShapes.BuildConeMesh(radius: 0.3f, height: 0.5f, segments: 12);
        MeshRenderer renderer = arrowObj.AddComponent<MeshRenderer>();
        ProceduralShapes.ApplyColor(renderer, color);
        return arrowObj.transform;
    }
}
}
