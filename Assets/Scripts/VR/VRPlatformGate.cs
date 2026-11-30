using UnityEngine;

// Keep this on the shared scene's parent of both XR Origin and VRSetup.
[DisallowMultipleComponent, DefaultExecutionOrder(-32000)]
public sealed class VRPlatformGate : MonoBehaviour
{
    public static bool IsQuestBuild
    {
        get
        {
#if LABAGI_QUEST && UNITY_ANDROID && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

    void Awake()
    {
        if (!IsQuestBuild) gameObject.SetActive(false);
    }
}
