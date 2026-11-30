using UnityEngine;
using UnityEngine.UI;

// Keep desktop/Quest options intact; phone gestures currently have no remaps.
[RequireComponent(typeof(Button))]
public sealed class AndroidFixedControlsButton : MonoBehaviour
{
    void Awake()
    {
        if (AndroidTouchControls.IsPhone) GetComponent<Button>().interactable = false;
    }
}
