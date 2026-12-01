using System;
using Unity.Cinemachine;
using UnityEngine;

public class ViewTarget : MonoBehaviour
{
    public static Transform Current { get; private set; }
    public static Player_VisionCone CurrentVision { get; private set; }

    // Called after the camera and vision were switched
    public static event Action<Transform> Changed;

    public static void Set(Transform target, Player_VisionCone vision)
    {
        // Only one vision cone may drive the fog of war on this screen.
        if (CurrentVision != null && CurrentVision != vision) CurrentVision.enabled = false;
        if (vision != null) vision.enabled = true;

        Current = target;
        CurrentVision = vision;

        CinemachineCamera cm = UnityEngine.Object.FindFirstObjectByType<CinemachineCamera>();
        if (cm != null)
        {
            cm.Target.TrackingTarget = target;
            cm.Target.LookAtTarget = null;
        }

        Changed?.Invoke(target);
    }

    private static void ResetStatics()
    {
        Current = null;
        CurrentVision = null;
        Changed = null;
    }
}
