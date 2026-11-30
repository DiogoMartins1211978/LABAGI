using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Quest-only adapter for the existing join field; desktop keeps its native input.
public sealed class VRJoinCodeKeyboard : MonoBehaviour, IPointerClickHandler, ISubmitHandler
{
    TMP_InputField input;
    Button confirm, firstKey;
    VRMenuNavigation navigation;
    GameObject overlay;
    TMP_Text codeLabel;
    Transform previousScope;
    Action previousBack;
    bool open;

    public void Initialize(TMP_InputField field, Button joinButton, VRMenuNavigation controls)
    {
        input = field;
        confirm = joinButton;
        navigation = controls;
        input.readOnly = true;
        input.shouldHideSoftKeyboard = true;
    }

    public void OnPointerClick(PointerEventData data) => Open();
    public void OnSubmit(BaseEventData data) => Open();

    void Open()
    {
        if (open || input == null || !input.IsInteractable()) return;
        input.DeactivateInputField();
        if (overlay == null) CreateKeyboard();
        previousScope = navigation.Scope;
        previousBack = navigation.BackHandler;
        navigation.Scope = overlay.transform;
        navigation.BackHandler = Close;
        open = true;
        overlay.SetActive(true);
        overlay.transform.SetAsLastSibling();
        RefreshCode();
        EventSystem.current?.SetSelectedGameObject(firstKey.gameObject);
    }

    void CreateKeyboard()
    {
        var canvas = input.GetComponentInParent<Canvas>().rootCanvas;
        overlay = new GameObject("VR Join Code Keyboard", typeof(RectTransform), typeof(Image));
        var rect = overlay.GetComponent<RectTransform>();
        rect.SetParent(canvas.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        overlay.GetComponent<Image>().color = new Color(.015f, .02f, .025f, .99f);
        Label("Enter session code", new Vector2(0, 340), new Vector2(1100, 70), 42);
        codeLabel = Label("", new Vector2(0, 260), new Vector2(1100, 70), 48);
        const string keys = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        for (int i = 0; i < keys.Length; i++)
        {
            string key = keys[i].ToString();
            var button = Key(key, new Vector2((i % 9 - 4) * 116, 150 - (i / 9) * 90), new Vector2(102, 76), () => Append(key));
            if (i == 0) firstKey = button;
        }
        Key("Delete", new Vector2(-340, -260), new Vector2(290, 82), () =>
        {
            if (input.text.Length > 0) input.text = input.text.Substring(0, input.text.Length - 1);
            RefreshCode();
        });
        Key("Clear", new Vector2(0, -260), new Vector2(290, 82), () => { input.text = ""; RefreshCode(); });
        Key("Done", new Vector2(340, -260), new Vector2(290, 82), Close);
        Label("Point and trigger, or joystick and A/X. B/Y: Done", new Vector2(0, -365), new Vector2(1400, 60), 26);
    }

    void Append(string key)
    {
        // Respect the field's existing limit; allow service code formats to vary.
        int limit = input.characterLimit > 0 ? input.characterLimit : 32;
        if (input.text.Length < limit) input.text += key;
        RefreshCode();
    }

    void RefreshCode() => codeLabel.text = string.IsNullOrEmpty(input.text) ? "_ _ _ _ _ _" : input.text;

    void Close()
    {
        if (!open) return;
        open = false;
        navigation.Scope = previousScope;
        navigation.BackHandler = previousBack;
        overlay.SetActive(false);
        var target = confirm != null && confirm.IsActive() && confirm.IsInteractable() ? confirm.gameObject : gameObject;
        EventSystem.current?.SetSelectedGameObject(target);
    }

    Button Key(string caption, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject(caption, typeof(RectTransform), typeof(Image), typeof(Button));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(overlay.transform, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        var image = go.GetComponent<Image>();
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = new Color(.10f, .15f, .19f);
        colors.highlightedColor = colors.selectedColor = new Color(.05f, .65f, .55f);
        colors.pressedColor = new Color(.03f, .35f, .30f);
        button.colors = colors;
        button.onClick.AddListener(action);
        var label = Label(caption, Vector2.zero, size, 32);
        label.transform.SetParent(rect, false);
        return button;
    }

    TMP_Text Label(string caption, Vector2 position, Vector2 size, float fontSize)
    {
        var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(overlay.transform, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        var text = go.GetComponent<TextMeshProUGUI>();
        text.text = caption;
        text.font = input.textComponent.font;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    void OnDisable() => Close();
    void OnDestroy() { if (overlay != null) Destroy(overlay); }
}
