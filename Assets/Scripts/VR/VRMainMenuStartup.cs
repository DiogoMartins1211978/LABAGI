using Unity.XR.CoreUtils;
using UnityEngine;

// Scene-owned bootstrap; the session adopts the tracked rig across scene changes.
[DisallowMultipleComponent, DefaultExecutionOrder(-20000)]
public sealed class VRMainMenuStartup : MonoBehaviour
{
    [SerializeField] XROrigin origin;

    void Awake()
    {
        if (!VRPlatformGate.IsQuestBuild)
        {
            if (origin != null) origin.gameObject.SetActive(false);
            enabled = false;
            return;
        }
        if (origin == null || origin.Camera == null)
        {
            Debug.LogError("[VR] Main menu startup needs an XR Origin and camera.", this);
            enabled = false;
            return;
        }
        var session = VRRuntimeSession.GetOrCreate();
        var sceneOrigin = origin;
        origin = session.ReuseRig(origin);
        if (origin == sceneOrigin) origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        foreach (var capsule in origin.GetComponentsInChildren<CharacterController>(true)) capsule.enabled = false;
        foreach (var provider in origin.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Locomotion.LocomotionProvider>(true))
            provider.enabled = false;
        var locomotion = origin.transform.Find("Locomotion");
        if (locomotion != null) locomotion.gameObject.SetActive(false);
        origin.Camera.enabled = true;
        origin.Camera.clearFlags = CameraClearFlags.SolidColor;
        origin.Camera.backgroundColor = Color.black;
        var listener = origin.Camera.GetComponent<AudioListener>();
        if (listener != null) listener.enabled = true;
        session.Adopt(origin);
        session.StartXR();
    }

    void Start() => VRRuntimeSession.GetOrCreate().OpenMainMenu(gameObject.scene);
}
