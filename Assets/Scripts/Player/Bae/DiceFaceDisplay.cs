using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace HR.Object.Player{
// Purely cosmetic, local-only placeholder for Bae's dice roll (see
// BaeSkill.RpcShowDiceRoll) - same "every peer builds its own identical
// copy off a plain RPC trigger, nothing about the visual itself is
// networked" idiom as NoelSkill's hammer prop. A flat world-space UI icon
// above the caster's head, not a real 3D die - discussed with user: a real
// rotating cube needing a correctly-oriented mesh per face was judged not
// worth it over just swapping a 2D sprite, like a slot machine reel.
public class DiceFaceDisplay : MonoBehaviour
{
    Image image;

    public static DiceFaceDisplay Spawn(Transform parent, Vector3 localOffset)
    {
        GameObject canvasObj = new GameObject("DiceRollDisplay");
        canvasObj.transform.SetParent(parent, false);
        canvasObj.transform.localPosition = localOffset;

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(100f, 100f);
        // Standard world-space UI convention - 100 Unity units of pixel
        // rect scaled down to read as ~1 world unit across.
        canvasRect.localScale = Vector3.one * 0.01f;

        GameObject imageObj = new GameObject("Face");
        imageObj.transform.SetParent(canvasObj.transform, false);
        Image faceImage = imageObj.AddComponent<Image>();
        faceImage.raycastTarget = false; // no GraphicRaycaster on this canvas anyway, but avoid any ambiguity
        RectTransform imageRect = faceImage.GetComponent<RectTransform>();
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;

        DiceFaceDisplay display = canvasObj.AddComponent<DiceFaceDisplay>();
        display.image = faceImage;
        return display;
    }

    // Parented to the caster, so it would otherwise spin with their facing
    // direction - billboard it to the camera every frame instead, same as
    // any world-space health bar/name tag.
    void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam != null) transform.rotation = cam.transform.rotation;
    }

    // finalFace is 1-6 (faces[finalFace - 1]). The result is already
    // decided server-side before this ever plays (see BaeSkill.Activate) -
    // this spin is pure flavor, never itself the source of the random
    // result, so there's no risk of the animation and the real effect ever
    // disagreeing about what was rolled.
    public void Play(Sprite[] faces, int finalFace, float frameTime, float totalSpinDuration)
    {
        StartCoroutine(SpinThenLand(faces, finalFace, frameTime, totalSpinDuration));
    }

    IEnumerator SpinThenLand(Sprite[] faces, int finalFace, float frameTime, float totalSpinDuration)
    {
        if (faces == null || faces.Length < 6)
        {
            Debug.LogWarning("DiceFaceDisplay: needs all 6 dice face sprites assigned on BaeSkill - nothing to show.");
            Destroy(gameObject);
            yield break;
        }

        float elapsed = 0f;
        int frame = 0;
        while (elapsed < totalSpinDuration)
        {
            image.sprite = faces[frame % 6];
            frame++;
            yield return new WaitForSeconds(frameTime);
            elapsed += frameTime;
        }
        image.sprite = faces[finalFace - 1];

        yield return new WaitForSeconds(frameTime * 4f); // linger on the result a moment before clearing
        Destroy(gameObject);
    }
}
}
