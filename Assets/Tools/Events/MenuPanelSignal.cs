using UnityEngine;

namespace Tools.Events
{
    // Independent from MenuPanelFocus: VR disables its desktop navigation while
    // continuing to show the same options panels through tracked-device input.
    [DisallowMultipleComponent]
    public sealed class MenuPanelSignal : MonoBehaviour
    {
        string eventName;
        Canvas[] canvases;
        bool wasVisible;

        public void Configure(string signal)
        {
            eventName = signal;
            canvases = GetComponentsInParent<Canvas>(true);
        }

        void LateUpdate()
        {
            if (string.IsNullOrEmpty(eventName)) return;
            bool visible = canvases != null && canvases.Length > 0;
            if (canvases != null)
                foreach (var canvas in canvases)
                    if (canvas == null || !canvas.isActiveAndEnabled) { visible = false; break; }
            if (visible && !wasVisible)
                GameplayMetricsBridge.RecordSignal(eventName, gameObject.scene.name);
            wasVisible = visible;
        }

        void OnDisable() => wasVisible = false;
    }
}
