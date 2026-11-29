using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Cinemachine;

namespace HR.Object.Player{
// TODO(moving camera for large maps, not started): today this
// CinemachineVirtualCamera sits at one fixed, shared top-down framing for
// the whole match - fine for an arena that fits entirely on screen, but a
// future large map will need it to actually follow someone. Since this is
// networked (not split-screen) multiplayer, each client already has its
// own separate screen/process, so the natural fix is per-client, not a
// single camera trying to track everyone at once:
//   - Set Follow on this CinemachineVirtualCamera to the LOCAL player's own
//     CharacterBase.transform (isLocalPlayer-gated, e.g. from
//     CharacterBase.OnStartAuthority(), same pattern already used for every
//     other "this is specifically my own client" hook in this codebase).
//   - Add a Cinemachine Confiner (2D or 3D) bound to the map's actual
//     floor extents so the camera can't show empty space past the walls -
//     MapLoader already knows the map's Width/Height at load time, so the
//     confining bounds can be computed from that instead of hand-authoring
//     one per map.
//   - Orthographic Size / Damping are both plain Cinemachine fields on this
//     same component - tune per map if a big map wants to zoom out further
//     than a small one, no custom lerp code needed.
public class CameraShake : MonoBehaviour
{
    public static CameraShake Instance {get; private set;}
    CinemachineVirtualCamera cinemachineVirtualCamera;
    CinemachineBasicMultiChannelPerlin cinemachineBasicMultiChannelPerlin;
    float Timer;
    void Awake()
    {
        Instance = this;
        cinemachineVirtualCamera = GetComponent<CinemachineVirtualCamera>();
        cinemachineBasicMultiChannelPerlin = cinemachineVirtualCamera.GetCinemachineComponent<CinemachineBasicMultiChannelPerlin>();
    }

    public void ShakeCamera(float intensity,float time)
    {
        //CinemachineBasicMultiChannelPerlin cinemachineBasicMultiChannelPerlin =
        //   cinemachineVirtualCamera.GetCinemachineComponent<CinemachineBasicMultiChannelPerlin>();
        
        cinemachineBasicMultiChannelPerlin.m_AmplitudeGain = intensity;
        Timer = time;
    }
    private void Update()
    {
        if (Timer > 0)
        {
            Timer -= Time.deltaTime;
            if (Timer <= 0)
            {
                cinemachineBasicMultiChannelPerlin.m_AmplitudeGain = 0f;
            }
        }
    }
}

}