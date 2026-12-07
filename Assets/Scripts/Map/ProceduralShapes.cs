using System.Collections.Generic;
using UnityEngine;

namespace HR.Map{
// Shared mesh/GameObject builders for simple placeholder "programmer art"
// ground indicators (no art assets available) - used by both
// TutorialWaypointMarker (the "walk here" tutorial cue) and CharacterBase's
// GridHighlight (the marker under every character).
public static class ProceduralShapes
{
    // Perfectly flat (zero-thickness) disc, centered at the mesh's local
    // origin, lying in the XZ plane - unlike a squashed Cylinder primitive
    // (which still has half its scaled height below its own pivot), this
    // can never dip below the floor its pivot sits on.
    public static Mesh BuildDiscMesh(float radius, int segments)
    {
        var vertices = new Vector3[segments + 1];
        vertices[0] = Vector3.zero;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            vertices[i + 1] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        var triangles = new List<int>();
        for (int i = 0; i < segments; i++)
        {
            int a = i + 1;
            int b = (i + 1) % segments + 1;
            triangles.Add(0); triangles.Add(a); triangles.Add(b);
        }

        var mesh = new Mesh { name = "Disc" };
        mesh.vertices = vertices;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // Unity has no built-in cone primitive - apex at local origin, ring
    // base at local +height, so an unrotated instance already points its
    // tip toward whatever it's parented above.
    public static Mesh BuildConeMesh(float radius, float height, int segments)
    {
        var vertices = new Vector3[segments + 2];
        vertices[0] = Vector3.zero; // apex
        int baseCenterIndex = segments + 1;
        vertices[baseCenterIndex] = new Vector3(0f, height, 0f);
        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            vertices[i + 1] = new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);
        }

        var triangles = new List<int>();
        for (int i = 0; i < segments; i++)
        {
            int ring0 = i + 1;
            int ring1 = (i + 1) % segments + 1;
            triangles.Add(0); triangles.Add(ring1); triangles.Add(ring0); // side
            triangles.Add(baseCenterIndex); triangles.Add(ring0); triangles.Add(ring1); // base cap
        }

        var mesh = new Mesh { name = "ArrowCone" };
        mesh.vertices = vertices;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // Four L-shaped brackets, one per corner of a square, each opening
    // toward the center - the classic "target lock" reticle look. Returns
    // the new frame's root (parented under `parent`, local position zero -
    // caller repositions/rotates/animates the whole frame from there).
    public static Transform BuildCornerFrame(Transform parent, float size, Color color)
    {
        GameObject frameObj = new GameObject("CornerFrame");
        frameObj.transform.SetParent(parent, false);

        // Cancel out whatever scale `parent` itself carries (e.g.
        // CharacterBase's GridHighlight, originally a quad scaled up to
        // cover a full grid cell) - without this, `size` below is in the
        // PARENT's local units, not world units, so the frame ends up
        // scaled by whatever that parent's scale happens to be instead of
        // actually measuring `size` world-space meters.
        Vector3 parentScale = parent.lossyScale;
        frameObj.transform.localScale = new Vector3(
            parentScale.x != 0f ? 1f / parentScale.x : 1f,
            parentScale.y != 0f ? 1f / parentScale.y : 1f,
            parentScale.z != 0f ? 1f / parentScale.z : 1f);

        float half = size * 0.5f;
        float barLength = half * 0.6f;
        float barThickness = size * 0.05f;

        for (int i = 0; i < 4; i++)
        {
            Quaternion rot = Quaternion.Euler(0f, i * 90f, 0f);

            GameObject corner = new GameObject($"Corner{i}");
            corner.transform.SetParent(frameObj.transform, false);
            // Built as if sitting at the +X+Z corner with its two bars
            // reaching back toward the center (-X/-Z); rotating the corner
            // itself by the same step both moves it to its own corner and
            // keeps the bars pointing inward.
            corner.transform.localPosition = rot * new Vector3(half, 0f, half);
            corner.transform.localRotation = rot;

            GameObject barX = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barX.name = "BarX";
            UnityEngine.Object.Destroy(barX.GetComponent<Collider>());
            barX.transform.SetParent(corner.transform, false);
            barX.transform.localScale = new Vector3(barLength, barThickness, barThickness);
            barX.transform.localPosition = new Vector3(-barLength * 0.5f, 0f, 0f);
            ApplyColor(barX.GetComponent<Renderer>(), color);

            GameObject barZ = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barZ.name = "BarZ";
            UnityEngine.Object.Destroy(barZ.GetComponent<Collider>());
            barZ.transform.SetParent(corner.transform, false);
            barZ.transform.localScale = new Vector3(barThickness, barThickness, barLength);
            barZ.transform.localPosition = new Vector3(0f, 0f, -barLength * 0.5f);
            ApplyColor(barZ.GetComponent<Renderer>(), color);
        }

        return frameObj.transform;
    }

    public static void ApplyColor(Renderer renderer, Color color)
    {
        // This project runs URP (Packages/manifest.json), not Built-in RP -
        // "Standard" either doesn't exist or isn't understood by URP's
        // renderer, which shows up as flat magenta. Use URP's own Unlit
        // shader instead, guarded with HasProperty since Unlit has neither
        // the legacy `_Color` nor emission.
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");
        Material mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        else mat.color = color;
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * 1.5f);
        }
        // These are hand-built placeholder meshes (disc/cone/cube bars) -
        // don't let a possibly-backwards triangle winding make one
        // invisible from the player's usual camera angle via backface
        // culling; a flat color doesn't need back-face culling anyway.
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        renderer.material = mat;
    }
}
}
