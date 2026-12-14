using Unity.XR.CoreUtils;
using UnityEngine;

/// <summary>
/// Sits on the XR Interaction Simulator (PC testing only, removed from APK builds with it).
/// When a scene loads, the simulator in XRI 3.6.1 moves the rig's Camera Offset to the world origin
/// and clears the eye height, even if it never changed them. This puts both back,
/// so the player begins at the start spot at standing height.
/// </summary>
public class SimulatorStartFix : MonoBehaviour
{
    XROrigin rig;
    Vector3 offset;
    float eyeHeight;

    // Awake runs before the simulator's scene-loaded callback, Start after it
    void Awake()
    {
        rig = FindAnyObjectByType<XROrigin>();
        if (rig == null || rig.CameraFloorOffsetObject == null) return;
        offset = rig.CameraFloorOffsetObject.transform.localPosition;
        eyeHeight = rig.CameraYOffset;
    }

    void Start()
    {
        if (rig == null || rig.CameraFloorOffsetObject == null) return;
        offset.y = eyeHeight;
        rig.CameraFloorOffsetObject.transform.localPosition = offset;
        rig.CameraYOffset = eyeHeight;
    }
}
