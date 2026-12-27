using System.Collections.Generic;
using UnityEngine;

namespace HR.Map{
// Shared mesh/GameObject builders for simple placeholder "programmer art"
// ground indicators (no art assets available) - used by both
// TutorialWaypointMarker (the "walk here" tutorial cue) and CharacterBase's
// GridHighlight (the marker under every character).
//
// TODO(per-cell preview, not started, general - not specific to any one
// skill): every range/target-cell preview built from BuildCornerFrame today
// (Rui's Hawk Eye blast range, Noel's Hammer Swing range) is the same flat
// floor marker regardless of what's actually occupying the cell - discussed
// with user, applies to any current/future skill using these:
//   1. A cell with a Destructible/Bomb in it should highlight/flash that
//      object itself instead - the floor frame sits right under it,
//      invisible.
//   2. An empty cell's floor frame is easy to miss depending on camera
//      angle - add something that stands up off the floor (a cylinder/
//      pillar, maybe via BuildConeMesh/a new mesh here) so it reads from a
//      distance too, not just straight down.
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

    // Two-part placeholder prop (cylinder handle + cube head) for a skill
    // that swings something with no real art/model yet (e.g. Noel's Hammer
    // Swing) - pivoted at the bottom of the handle, so rotating the
    // returned root around its local X axis raises/swings the head, the
    // same way a real held weapon would pivot from the hand.
    public static Transform BuildHammer(Transform parent, float handleLength, float headSize, Color headColor)
    {
        GameObject root = new GameObject("Hammer");
        root.transform.SetParent(parent, false);

        GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        handle.name = "Handle";
        UnityEngine.Object.Destroy(handle.GetComponent<Collider>());
        handle.transform.SetParent(root.transform, false);
        handle.transform.localScale = new Vector3(headSize * 0.15f, handleLength * 0.5f, headSize * 0.15f);
        handle.transform.localPosition = new Vector3(0f, handleLength * 0.5f, 0f);
        ApplyColor(handle.GetComponent<Renderer>(), new Color(0.4f, 0.26f, 0.13f));

        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Cube);
        head.name = "Head";
        UnityEngine.Object.Destroy(head.GetComponent<Collider>());
        head.transform.SetParent(root.transform, false);
        head.transform.localScale = Vector3.one * headSize;
        head.transform.localPosition = new Vector3(0f, handleLength, 0f);
        ApplyColor(head.GetComponent<Renderer>(), headColor);

        return root.transform;
    }

    // Two-part placeholder prop (thin cylinder handle + angled flat blade)
    // for Mori Calliope's Scythe Swing - same "no real model/animation yet"
    // reasoning and pivot-at-handle-base convention as BuildHammer, just a
    // tilted blade instead of a cube head so the silhouette reads as a
    // scythe rather than a hammer.
    public static Transform BuildScythe(Transform parent, float handleLength, float bladeSize, Color bladeColor)
    {
        GameObject root = new GameObject("Scythe");
        root.transform.SetParent(parent, false);

        GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        handle.name = "Handle";
        UnityEngine.Object.Destroy(handle.GetComponent<Collider>());
        handle.transform.SetParent(root.transform, false);
        handle.transform.localScale = new Vector3(bladeSize * 0.1f, handleLength * 0.5f, bladeSize * 0.1f);
        handle.transform.localPosition = new Vector3(0f, handleLength * 0.5f, 0f);
        ApplyColor(handle.GetComponent<Renderer>(), new Color(0.15f, 0.1f, 0.1f));

        GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
        blade.name = "Blade";
        UnityEngine.Object.Destroy(blade.GetComponent<Collider>());
        blade.transform.SetParent(root.transform, false);
        blade.transform.localScale = new Vector3(bladeSize * 0.08f, bladeSize * 0.08f, bladeSize);
        blade.transform.localPosition = new Vector3(0f, handleLength, bladeSize * 0.4f);
        blade.transform.localRotation = Quaternion.Euler(50f, 0f, 0f);
        ApplyColor(blade.GetComponent<Renderer>(), bladeColor);

        return root.transform;
    }

    // Two-part placeholder prop (thin cylinder pole + flat board) for
    // Otonose Kanade's "Monday Sign" - same "no real model/animation yet"
    // reasoning and pivot-at-pole-base convention as BuildHammer/
    // BuildScythe, just a flat board instead of a weapon head so the
    // silhouette reads as a held signboard.
    public static Transform BuildSign(Transform parent, float poleLength, float boardSize, Color boardColor)
    {
        GameObject root = new GameObject("Sign");
        root.transform.SetParent(parent, false);

        GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pole.name = "Pole";
        UnityEngine.Object.Destroy(pole.GetComponent<Collider>());
        pole.transform.SetParent(root.transform, false);
        // Same thickness ratio as BuildHammer/BuildScythe's own handle -
        // the original 0.08 here was thin enough to read as no handle at
        // all.
        pole.transform.localScale = new Vector3(boardSize * 0.15f, poleLength * 0.5f, boardSize * 0.15f);
        pole.transform.localPosition = new Vector3(0f, poleLength * 0.5f, 0f);
        ApplyColor(pole.GetComponent<Renderer>(), new Color(0.4f, 0.26f, 0.13f));

        GameObject board = GameObject.CreatePrimitive(PrimitiveType.Cube);
        board.name = "Board";
        UnityEngine.Object.Destroy(board.GetComponent<Collider>());
        board.transform.SetParent(root.transform, false);
        board.transform.localScale = new Vector3(boardSize, boardSize * 0.6f, boardSize * 0.08f);
        // Mounted entirely above the pole's own tip (bottom edge resting
        // right at poleLength), not centered straddling it - reads as a
        // board on top of a stick instead of the two halves overlapping.
        board.transform.localPosition = new Vector3(0f, poleLength + boardSize * 0.3f, 0f);
        ApplyColor(board.GetComponent<Renderer>(), boardColor);

        return root.transform;
    }

    // Two-part placeholder prop (long cylinder tube + small rear stock) for
    // Usada Pekora's bazooka - same "no real model/animation yet" reasoning
    // as BuildHammer/BuildScythe/BuildSign, built pointing along local +Z
    // (forward) instead of standing upright like those, so resting it on her
    // shoulder reads as aiming whichever way she's currently forced to face
    // (see CharacterBase.SetForcedFacing) with no extra per-shot rotation.
    public static Transform BuildBazooka(Transform parent, float tubeLength, float tubeRadius, Color tubeColor)
    {
        GameObject root = new GameObject("Bazooka");
        root.transform.SetParent(parent, false);

        GameObject tube = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        tube.name = "Tube";
        UnityEngine.Object.Destroy(tube.GetComponent<Collider>());
        tube.transform.SetParent(root.transform, false);
        // Cylinder's default long axis is local Y - rotated 90 around X so
        // it runs along local Z (forward) instead.
        tube.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        tube.transform.localScale = new Vector3(tubeRadius, tubeLength * 0.5f, tubeRadius);
        tube.transform.localPosition = new Vector3(0f, 0f, tubeLength * 0.5f);
        ApplyColor(tube.GetComponent<Renderer>(), tubeColor);

        GameObject stock = GameObject.CreatePrimitive(PrimitiveType.Cube);
        stock.name = "Stock";
        UnityEngine.Object.Destroy(stock.GetComponent<Collider>());
        stock.transform.SetParent(root.transform, false);
        stock.transform.localScale = new Vector3(tubeRadius * 1.4f, tubeRadius * 1.4f, tubeRadius * 2f);
        stock.transform.localPosition = new Vector3(0f, 0f, -tubeRadius);
        ApplyColor(stock.GetComponent<Renderer>(), new Color(0.15f, 0.1f, 0.1f));

        return root.transform;
    }

    // Two-part placeholder prop (cylinder body + diamond-shaped nose tip)
    // for a travelling projectile with no real art/model yet - Usada
    // Pekora's fired bazooka rocket. Built pointing along local +Z
    // (forward), same axis PekoraRocket's own straight-line flight travels
    // along, so parenting this under the flying object itself (whose
    // transform rotation is already set to the fire direction at spawn)
    // needs no extra per-shot rotation.
    public static Transform BuildRocket(Transform parent, float length, float radius, Color color)
    {
        GameObject root = new GameObject("Rocket");
        root.transform.SetParent(parent, false);

        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        body.name = "Body";
        UnityEngine.Object.Destroy(body.GetComponent<Collider>());
        body.transform.SetParent(root.transform, false);
        body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        body.transform.localScale = new Vector3(radius, length * 0.5f, radius);
        body.transform.localPosition = new Vector3(0f, 0f, length * 0.5f);
        ApplyColor(body.GetComponent<Renderer>(), color);

        GameObject nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        nose.name = "Nose";
        UnityEngine.Object.Destroy(nose.GetComponent<Collider>());
        nose.transform.SetParent(root.transform, false);
        // A cube rotated 45/45 reads as a pointed diamond-shaped tip - same
        // cheap placeholder trick as a low-poly warhead, without needing a
        // real cone mesh.
        nose.transform.localRotation = Quaternion.Euler(45f, 45f, 0f);
        nose.transform.localScale = Vector3.one * (radius * 1.6f);
        nose.transform.localPosition = new Vector3(0f, 0f, length + radius * 0.6f);
        ApplyColor(nose.GetComponent<Renderer>(), new Color(0.6f, 0.1f, 0.1f));

        return root.transform;
    }

    // Single-primitive placeholder prop (no real art yet) for Omaru
    // Poruka's circus balance ball - unlike BuildHammer/BuildScythe/
    // BuildSign/BuildBazooka/BuildRocket (all two-part, pivoted so a parent
    // rotation points them somewhere), a ball has no "forward" to point and
    // just needs to visually sit on the floor under its parent - pivoted at
    // its own center, lifted by exactly `radius` so its bottom rests at the
    // parent's local y=0 instead of poking half the sphere into the ground.
    public static Transform BuildBall(Transform parent, float radius, Color color)
    {
        GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "Ball";
        UnityEngine.Object.Destroy(ball.GetComponent<Collider>());
        ball.transform.SetParent(parent, false);
        // Unity's Sphere primitive is 1 unit in diameter at scale 1.
        ball.transform.localScale = Vector3.one * (radius * 2f);
        ball.transform.localPosition = new Vector3(0f, radius, 0f);
        ApplyColor(ball.GetComponent<Renderer>(), color);

        return ball.transform;
    }

    // Toggles the Renderer on every descendant of `root` whose name exactly
    // matches one of `names` - a leftover from when this model's head/face
    // was assumed to live on its own named sub-objects. It doesn't: the FBX
    // source still has separate "Cube"/"Cube.001"/"Cube.002-004" mesh nodes,
    // but Unity's rig import bakes them down into just 2 SkinnedMeshRenderers
    // grouped by material, each one a merged GameObject with no surviving
    // per-cube Transform to find by name - so this is always a no-op against
    // the real model. Kept (rather than deleted) only in case a future model
    // import ever does preserve separate named nodes again.
    public static void SetNamedChildrenVisible(Transform root, string[] names, bool visible)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (t.name != names[i]) continue;
                Renderer renderer = t.GetComponent<Renderer>();
                if (renderer != null) renderer.enabled = visible;
                break;
            }
        }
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
