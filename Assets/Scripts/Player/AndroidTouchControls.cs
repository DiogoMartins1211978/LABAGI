using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

// Fixed phone gestures deliberately bypass remappable keyboard/gamepad actions.
[DefaultExecutionOrder(-500), DisallowMultipleComponent]
public sealed class AndroidTouchControls : MonoBehaviour
{
    public static bool IsPhone
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR && !LABAGI_QUEST
            return true;
#else
            return false;
#endif
        }
    }

    public Vector2 LookDelta { get; private set; }
    public Vector2 MoveDirection { get; private set; }
    readonly PhoneTouchGesture gesture = new PhoneTouchGesture();
    readonly List<RaycastResult> hits = new List<RaycastResult>();
    int finger = -1;
    bool ownsTouchSupport;
    BestiaryController bestiary;
    RewardController rewards;
    HandView hand;
    Camera viewCamera;
    bool worldTouch;
    GameObject worldTarget;
    CardView touchedCard;
    Vector2 worldStart;
    double worldBegan;
    float worldTravel;

    void OnEnable()
    {
        if (!IsPhone) return;
        EnhancedTouchSupport.Enable();
        ownsTouchSupport = true;
    }

    void OnDisable()
    {
        Cancel();
        if (ownsTouchSupport) EnhancedTouchSupport.Disable();
        ownsTouchSupport = false;
    }

    void OnApplicationFocus(bool focused) { if (!focused) Cancel(); }
    void OnApplicationPause(bool paused) { if (paused) Cancel(); }

    void Cancel()
    {
        finger = -1;
        gesture.Cancel();
        worldTouch = false;
        worldTarget = null;
        touchedCard = null;
        LookDelta = MoveDirection = Vector2.zero;
    }

    void Update()
    {
        LookDelta = MoveDirection = Vector2.zero;
        if (!IsPhone) return;
        if (PauseMenuController.BlocksGameplayInput || ControlRemapping.BlocksMenuBack)
        {
            Cancel();
            return;
        }

        var touches = Touch.activeTouches;
        if (touches.Count != 1)
        {
            if (finger >= 0 || touches.Count > 1) Cancel();
            return;
        }
        var touch = touches[0];
        float size = Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height));
        Vector2 position = touch.screenPosition / size;
        if (touch.phase == TouchPhase.Began)
        {
            if (OverControl(touch.screenPosition)) { Cancel(); return; }
            finger = touch.touchId;
            if (BeginWorldTouch(touch.screenPosition))
            {
                gesture.Cancel();
                worldStart = position;
                worldBegan = touch.time;
                worldTravel = 0;
            }
            else gesture.Begin(position, touch.time);
        }
        if (finger != touch.touchId) return;
        if (touch.phase == TouchPhase.Canceled) { Cancel(); return; }
        if (worldTouch)
        {
            worldTravel = Mathf.Max(worldTravel, Vector2.Distance(worldStart, position));
            if (touch.phase == TouchPhase.Ended)
            {
                if (worldTravel <= .025f && touch.time - worldBegan < .5)
                    CompleteWorldTouch(touch.screenPosition);
                Cancel();
            }
            return;
        }
        if (touch.phase == TouchPhase.Ended)
        {
            gesture.End(position, touch.time);
            finger = -1;
            MoveDirection = gesture.Move;
            if (gesture.OpenBestiary)
            {
                if (bestiary == null) bestiary = FindAnyObjectByType<BestiaryController>();
                if (bestiary != null) bestiary.OpenBestiary();
            }
        }
        else
        {
            // Touch.time is the last input event, so use real time while the
            // finger is stationary to recognize a hold without needing motion.
            gesture.Sample(position, UnityEngine.InputSystem.LowLevel.InputState.currentTime);
            LookDelta = gesture.Look * 180f;
        }
    }

    bool BeginWorldTouch(Vector2 position)
    {
        worldTouch = false;
        worldTarget = null;
        touchedCard = null;
        if (viewCamera == null) viewCamera = GetComponent<Camera>();
        if (viewCamera == null) return false;
        var ray = viewCamera.ScreenPointToRay(position);
        if (rewards == null) rewards = FindAnyObjectByType<RewardController>();
        if (rewards != null) worldTarget = rewards.PickTouchReward(ray);
        if (worldTarget == null)
        {
            if (hand == null) hand = FindAnyObjectByType<HandView>();
            if (hand != null) touchedCard = hand.PickTouchCard(ray, viewCamera);
            if (touchedCard != null) worldTarget = touchedCard.gameObject;
        }
        worldTouch = worldTarget != null;
        return worldTouch;
    }

    void CompleteWorldTouch(Vector2 position)
    {
        if (worldTarget == null || viewCamera == null || OverControl(position)) return;
        var ray = viewCamera.ScreenPointToRay(position);
        // Recheck on release: dragging off an item, a disappearing reward or a
        // replaced hand slot must never confirm a different object.
        if (touchedCard != null)
        {
            if (hand != null && hand.PickTouchCard(ray, viewCamera) == touchedCard) hand.TapCard(touchedCard);
        }
        else if (rewards != null && rewards.PickTouchReward(ray) == worldTarget) rewards.TapReward(worldTarget);
    }

    bool OverControl(Vector2 position)
    {
        var events = EventSystem.current;
        if (events == null) return false;
        hits.Clear();
        events.RaycastAll(new PointerEventData(events) { position = position }, hits);
        foreach (var hit in hits)
            if (ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit.gameObject) != null
                || ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject) != null
                || ExecuteEvents.GetEventHandler<IDragHandler>(hit.gameObject) != null) return true;
        return false;
    }
}

internal static class WorldTouchPicking
{
    // Use authored colliders where available (precise for overlapping cards).
    // Hearts can be renderer-only prefabs, so they also need a bounds fallback.
    public static float Distance(GameObject target, Ray ray, Camera camera)
    {
        if (target == null || !target.activeInHierarchy || camera == null) return float.PositiveInfinity;
        float nearest = float.PositiveInfinity;
        bool hasCollider = false;
        foreach (var collider in target.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || (camera.cullingMask & (1 << collider.gameObject.layer)) == 0) continue;
            hasCollider = true;
            if (collider.Raycast(ray, out var hit, camera.farClipPlane)) nearest = Mathf.Min(nearest, hit.distance);
        }
        if (hasCollider) return nearest;
        foreach (var renderer in target.GetComponentsInChildren<Renderer>())
            if (renderer.enabled && (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0
                && renderer.bounds.IntersectRay(ray, out float distance) && distance <= camera.farClipPlane)
                nearest = Mathf.Min(nearest, distance);
        return nearest;
    }
}

// Positions use fractions of the screen's shorter side, independent of resolution.
internal sealed class PhoneTouchGesture
{
    const double HoldDelay = .25;
    const double DoubleTapDelay = .3;
    const double DoubleSwipeDelay = 1;
    const float TapSlop = .025f, DoubleTapSlop = .06f, SwipeDistance = .075f;
    Vector2 start, previous, lastTap;
    double began, lastTapTime = double.NegativeInfinity;
    Vector2 lastSwipe;
    double lastSwipeTime = double.NegativeInfinity;
    float travel;
    bool active;
    public Vector2 Look { get; private set; }
    public Vector2 Move { get; private set; }
    public bool OpenBestiary { get; private set; }

    public void Begin(Vector2 position, double time)
    {
        active = true;
        start = previous = position;
        began = time;
        travel = 0;
        Look = Move = Vector2.zero;
        OpenBestiary = false;
    }

    public void Sample(Vector2 position, double time)
    {
        Look = Vector2.zero;
        if (!active) return;
        travel = Mathf.Max(travel, Vector2.Distance(start, position));
        if (time - began >= HoldDelay) Look = position - previous;
        previous = position;
    }

    public void End(Vector2 position, double time)
    {
        Look = Move = Vector2.zero;
        OpenBestiary = false;
        if (!active) return;
        active = false;
        var pendingSwipe = lastSwipe;
        double pendingSwipeTime = lastSwipeTime;
        lastSwipe = Vector2.zero;
        lastSwipeTime = double.NegativeInfinity;
        var delta = position - start;
        travel = Mathf.Max(travel, delta.magnitude);
        if (time - began >= HoldDelay) { lastTapTime = double.NegativeInfinity; return; }
        if (travel <= TapSlop)
        {
            OpenBestiary = time - lastTapTime <= DoubleTapDelay
                && Vector2.Distance(position, lastTap) <= DoubleTapSlop;
            lastTapTime = OpenBestiary ? double.NegativeInfinity : time;
            lastTap = position;
        }
        else
        {
            lastTapTime = double.NegativeInfinity;
            if (delta.magnitude >= SwipeDistance)
            {
                var direction = Mathf.Abs(delta.x) > Mathf.Abs(delta.y)
                    ? new Vector2(Mathf.Sign(delta.x), 0) : new Vector2(0, Mathf.Sign(delta.y));
                if (direction == pendingSwipe && time - pendingSwipeTime <= DoubleSwipeDelay)
                    Move = direction;
                else { lastSwipe = direction; lastSwipeTime = time; }
            }
        }
    }

    public void Cancel()
    {
        active = OpenBestiary = false;
        lastTapTime = double.NegativeInfinity;
        lastSwipe = Vector2.zero;
        lastSwipeTime = double.NegativeInfinity;
        Look = Move = Vector2.zero;
    }
}
