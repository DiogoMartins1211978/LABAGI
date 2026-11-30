using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class VRRewards : MonoBehaviour
{
    RewardController rewards;
    Camera head;
    InputAction choose, collect;
    GameObject panel;
    TMP_Text selection;
    bool wasChoosing, stickArmed, triggerArmed;

    public void Initialize(RewardController controller, Camera view)
    {
        rewards = controller; head = view;
        choose = new InputAction("VR Reward Choice", InputActionType.Value,
            "<XRController>{RightHand}/primary2DAxis", expectedControlType: "Vector2");
        collect = new InputAction("VR Collect Reward", InputActionType.Button,
            "<XRController>{RightHand}/trigger");
        choose.Enable(); collect.Enable();
        var go = new GameObject("VR Reward Instructions", typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(transform, false);
        panel = go;
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = head;
        go.GetComponent<RectTransform>().sizeDelta = new Vector2(900, 170);
        go.transform.localScale = Vector3.one * .001f;
        selection = VRMenuUI.Label(go.transform, "", Vector2.zero, new Vector2(900, 170), 27);
        foreach (var graphic in go.GetComponentsInChildren<Graphic>()) graphic.raycastTarget = false;
        panel.SetActive(false);
        Debug.Log("[VR] Look at a chest to open it. Right stick left selects card; right selects health; release then press right trigger to collect.", this);
    }

    void Update()
    {
        if (rewards == null || panel == null) return;
        bool choosing = rewards.IsChoosingReward;
        if (choosing && !wasChoosing)
        {
            Vector3 forward = Vector3.ProjectOnPlane(head.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            panel.transform.SetPositionAndRotation(head.transform.position + forward * .85f - Vector3.up * .22f,
                Quaternion.LookRotation(forward, Vector3.up));
            stickArmed = triggerArmed = false;
        }
        wasChoosing = choosing;
        panel.SetActive(choosing && !PauseMenuController.IsPaused);
        if (!choosing) return;
        if (PauseMenuController.BlocksGameplayInput)
        {
            stickArmed = triggerArmed = false;
            return;
        }
        float x = choose.ReadValue<Vector2>().x;
        if (Mathf.Abs(x) < .25f) stickArmed = true;
        else if (stickArmed && Mathf.Abs(x) > .65f)
        {
            stickArmed = false;
            rewards.SelectVRReward(x < 0);
        }
        if (!collect.IsPressed()) triggerArmed = true;
        if (triggerArmed && collect.WasPressedThisFrame())
        {
            triggerArmed = false;
            rewards.CollectVRReward();
        }
        string card = rewards.OfferedCard != null ? rewards.OfferedCard.displayName : "Unavailable";
        selection.text = (rewards.CardIsSelected ? "Selected: " + card : "Selected: Health (+5 maximum, full heal)")
            + "\nStick left: card (" + card + ") | right: health\nRight trigger: collect";
    }

    void OnDestroy()
    {
        choose?.Dispose(); collect?.Dispose();
    }
}
