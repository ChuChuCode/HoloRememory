using System.Collections;
using UnityEngine;

namespace HR.Map{
// Placeholder "programmer art" for Lamy's Yukimin Summon pushable obstacle -
// same "no art assets available" reasoning as ProceduralShapes' other
// builders (BuildHammer, BuildCornerFrame), and the same simple-sphere
// treatment the crate placeholder is getting too. A plain MonoBehaviour,
// not a NetworkBehaviour - purely decorative, so every peer just builds
// its own identical copy locally in Awake(), each playing its own drop/
// bounce animation in lockstep since there's nothing to desync. One
// sphere, tinted light blue/aqua per the "水藍" request.
//
// Collision/pushing/breaking is NOT this component's job - that's the
// prefab root's own GridCell(Pushable)/PushableBlock/Collider, exactly like
// a real crate prefab already has (see PushableBlock's own file), and it
// is NOT delayed to match this drop animation - the cell is logically
// occupied/solid immediately on spawn, only the look falls into place a
// moment later.
public class YukiminVisual : MonoBehaviour
{
    [SerializeField] Color yukiminColor = new Color(0.6f, 0.85f, 0.95f);
    [SerializeField] float diameter = 0.9f;
    [Tooltip("How far above its resting spot the ball starts, falling down into place.")]
    [SerializeField] float dropHeight = 3f;
    [Tooltip("Seconds spent falling before the single landing bounce.")]
    [SerializeField] float fallDuration = 0.25f;
    [Tooltip("Seconds spent on the one landing bounce - kept short so it reads as 'elastic' but settles almost immediately, not a ball that keeps bouncing.")]
    [SerializeField] float bounceDuration = 0.12f;
    [SerializeField] float bounceHeight = 0.15f;

    Transform ball;

    void Awake()
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "YukiminBall";
        // Purely cosmetic - the prefab root's own Collider (not this) is
        // what actually blocks/gets pushed.
        Destroy(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(transform, false);
        sphere.transform.localScale = Vector3.one * diameter;
        ProceduralShapes.ApplyColor(sphere.GetComponent<Renderer>(), yukiminColor);

        ball = sphere.transform;
        // The prefab root is the object's geometric CENTER, not its base -
        // same convention as the BoxCollider (m_Center: 0) and the spawn
        // math in LamySkill.SpawnYukimin (floorPos + up * halfHeight lifts
        // this root to the cell's mid-height) - (0,0,0) local is the ball's
        // actual resting spot; it only starts above that for the drop-in.
        ball.localPosition = new Vector3(0f, dropHeight, 0f);
        StartCoroutine(FallAndSettle());
    }

    IEnumerator FallAndSettle()
    {
        Vector3 pos = ball.localPosition;

        // Fall - eases in (accelerates like gravity) from dropHeight down
        // to the resting spot.
        float t = 0f;
        while (t < fallDuration)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / fallDuration) ;
            pos.y = Mathf.Lerp(dropHeight, 0f, p * p);
            ball.localPosition = pos;
            yield return null;
        }

        // One small bounce - a single half-sine arc back up and down, then
        // done. Short/small on purpose - "elastic" but not a rubber ball.
        t = 0f;
        while (t < bounceDuration)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / bounceDuration);
            pos.y = Mathf.Sin(p * Mathf.PI) * bounceHeight;
            ball.localPosition = pos;
            yield return null;
        }

        pos.y = 0f;
        ball.localPosition = pos;
    }
}
}
