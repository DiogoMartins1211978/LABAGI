using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

public class HandView : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Found automatically on a parent (the Player) if left empty")]
    public CardSystem cardSystem;

    [Header("Where the whole hand sits (relative to this object)")]
    [Tooltip("Moves the whole fan: X = left/right, Y = up/down, Z = away from the camera")]
    public Vector3 fanOffset = Vector3.zero;
    [Tooltip("Rotates the whole fan around this object (degrees)")]
    public Vector3 fanRotation = Vector3.zero;

    [Header("Fan shape")]
    [Tooltip("Total spread of the fan in degrees")]
    public float fanAngle = 30f;
    [Tooltip("Bigger = flatter fan")]
    public float radius = 0.9f;
    [Tooltip("Tiny depth step so overlapping cards don't flicker")]
    public float depthStep = 0.01f;

    [Header("Each card")]
    [Tooltip("Size of each card")]
    public float cardScale = 0.35f;
    [Tooltip("Extra rotation on every card (degrees). If cards look backwards, try Y = 180.")]
    public Vector3 cardRotationOffset = Vector3.zero;
    [Tooltip("Card size in your prefab, only used to draw the Scene view outlines")]
    public Vector2 cardSize = new Vector2(0.63f, 0.88f);

    [Header("Selected card")]
    public float selectedLift = 0.07f;
    public float selectedForward = 0.05f;
    public float selectedScale = 1.2f;

    [Header("Motion")]
    public float smooth = 12f;
    [Tooltip("Where new cards slide in from (relative to this object). Green sphere in the Scene view.")]
    public Vector3 spawnOffset = new Vector3(0.5f, -0.3f, 0f);
    [Tooltip("How far a played card flies from its slot. Red sphere in the Scene view.")]
    public Vector3 playOffset = new Vector3(0f, 0.3f, 0.3f);
    public float flyTime = 0.35f;

    readonly List<CardView> views = new List<CardView>();
    readonly HashSet<CardView> animating = new HashSet<CardView>();
    CardView touchSelectedCard;

    public CardView PickTouchCard(Ray ray, Camera camera)
    {
        if (!isActiveAndEnabled || PauseMenuController.BlocksGameplayInput || cardSystem == null
            || cardSystem.CurrentMode != CardSystem.Mode.Combat) return null;
        CardView picked = null;
        float nearest = float.PositiveInfinity;
        foreach (var view in views)
        {
            if (view == null || !view.FaceUp || animating.Contains(view)) continue;
            float distance = WorldTouchPicking.Distance(view.gameObject, ray, camera);
            if (distance < nearest) { nearest = distance; picked = view; }
        }
        return picked;
    }

    public void TapCard(CardView view)
    {
        if (!isActiveAndEnabled || PauseMenuController.BlocksGameplayInput || cardSystem == null || view == null
            || cardSystem.CurrentMode != CardSystem.Mode.Combat || animating.Contains(view)) return;
        int index = views.IndexOf(view);
        if (index < 0) return;
        if (touchSelectedCard == view && cardSystem.SelectedIndex == index)
        {
            touchSelectedCard = null;
            cardSystem.PlayIndexDirectly(index);
        }
        else
        {
            touchSelectedCard = view;
            cardSystem.SetSelection(index);
        }
    }

    [Header("Card Appearance Audio")]
    [SerializeField] private AudioClip cardsAppearSound;
    [SerializeField] private AudioClip[] cardDrawSounds = new AudioClip[3];
    [SerializeField] private AudioMixerGroup uiAudioGroup;
    [SerializeField, Range(0f, 1f)] private float cardAppearVolume = 0.8f;  
    private AudioSource cardAppearSource;

    readonly HashSet<int> replacingIndices = new HashSet<int>();

    void Awake()
    {
        cardAppearSource = gameObject.AddComponent<AudioSource>();
        cardAppearSource.playOnAwake = false;
        cardAppearSource.spatialBlend = 0f;
        cardAppearSource.outputAudioMixerGroup = uiAudioGroup;
    }

    void OnEnable()
    {
        if (cardSystem == null) cardSystem = GetComponentInParent<CardSystem>();
        if (cardSystem != null) cardSystem.StateChanged += Sync;
    }

    void OnDisable()
    {
        if (cardSystem != null) cardSystem.StateChanged -= Sync;
    }

    void Start() => Sync();

    void GetSlot(int i, int count, bool selected, out Vector3 pos, out Quaternion rot, out float scale)
    {
        float t = count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f) * 2f;
        float angle = t * fanAngle * 0.5f * Mathf.Deg2Rad;

        pos = new Vector3(Mathf.Sin(angle) * radius,
                          Mathf.Cos(angle) * radius - radius,
                          -i * depthStep);
        rot = Quaternion.Euler(0f, 0f, -angle * Mathf.Rad2Deg);
        scale = cardScale;

        if (selected)
        {
            pos += new Vector3(0f, selectedLift, -selectedForward);
            rot = Quaternion.identity;
            scale *= selectedScale;
        }

        Quaternion fan = Quaternion.Euler(fanRotation);
        pos = fan * pos + fanOffset;
        rot = fan * rot * Quaternion.Euler(cardRotationOffset);
    }

    void Sync()
    {
        touchSelectedCard = null;
        if (cardSystem == null) return;

        if (cardSystem.CurrentMode != CardSystem.Mode.Combat)
        {
            ClearAll();
            return;
        }

        IReadOnlyList<CardSystem.CardInstance> hand = cardSystem.Hand;

        while (views.Count > hand.Count)
        {
            if (views[views.Count - 1] != null) Destroy(views[views.Count - 1].gameObject);
            views.RemoveAt(views.Count - 1);
        }

        while (views.Count < hand.Count) views.Add(null);

        bool spawnedAny = false;

        for (int i = 0; i < hand.Count; i++)
        {
            if (replacingIndices.Contains(i)) continue;

            CardSystem.CardInstance card = hand[i];

            if (views[i] == null)
            {
                views[i] = Spawn(card.Data, card.Level);
                if (views[i] != null) spawnedAny = true;
                continue;
            }

            if (views[i].Data == card.Data && views[i].Level == card.Level) continue;

            CardView oldView = views[i];
            views[i] = null;
            replacingIndices.Add(i);

            StartCoroutine(ReplaceCard(i, oldView, card));
        }

        if (spawnedAny)
            PlayCardUISound(cardsAppearSound);
    }

    IEnumerator ReplaceCard(int index, CardView oldView, CardSystem.CardInstance newCard)
    {
        try
        {
            yield return StartCoroutine(FlyAway(oldView));

            if (index >= views.Count || views[index] != null) yield break;

            views[index] = Spawn(newCard.Data, newCard.Level);

            if (views[index] != null) PlayRandomCardDrawSound();
        }
        finally
        {
            replacingIndices.Remove(index);
        }
    }

    CardView Spawn(CardData data, int level)
    {
        CardView view = data.CreateView(transform, level);
        if (view == null) return null;

        view.SetFaceUp(true);
        view.transform.localPosition = spawnOffset;
        view.transform.localScale = Vector3.zero;

        view.CardHovered += (v) =>
        {
            int idx = views.IndexOf(v);
            if (idx != -1 && cardSystem != null)
                cardSystem.SetSelection(idx);
        };

        view.CardClicked += (v) =>
        {
            int idx = views.IndexOf(v);
            if (idx != -1 && cardSystem != null)
                cardSystem.PlayIndexDirectly(idx);
        };

        return view;
    }

    void ClearAll()
    {
        foreach (CardView v in views)
            if (v != null) Destroy(v.gameObject);
        views.Clear();
        replacingIndices.Clear();
    }

    void Update()
    {
        if (PauseMenuController.BlocksGameplayInput) touchSelectedCard = null;
        int count = views.Count;
        float follow = 1f - Mathf.Exp(-smooth * Time.deltaTime);

        for (int i = 0; i < count; i++)
        {
            CardView v = views[i];
            if (v == null || animating.Contains(v)) continue;

            GetSlot(i, count, i == cardSystem.SelectedIndex, out Vector3 pos, out Quaternion rot, out float scale);

            Transform tr = v.transform;
            tr.localPosition = Vector3.Lerp(tr.localPosition, pos, follow);
            tr.localRotation = Quaternion.Slerp(tr.localRotation, rot, follow);
            tr.localScale = Vector3.Lerp(tr.localScale, Vector3.one * scale, follow);
        }
    }

    IEnumerator FlyAway(CardView v)
    {
        Debug.LogWarning($"Card {v} was played");
        if (v == null) yield break;

        animating.Add(v);

        Transform tr = v.transform;
        Vector3 startPos = tr.localPosition;
        Vector3 startScale = tr.localScale;
        Vector3 endPos = startPos + playOffset;

        float t = 0f;

        while (t < 1f && v != null)
        {
            t += Time.deltaTime / Mathf.Max(0.01f, flyTime);

            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

            tr.localPosition = Vector3.Lerp(startPos, endPos, k);
            tr.localScale = Vector3.Lerp(startScale, Vector3.zero, k);

            yield return null;
        }

        if (v != null)
            Destroy(v.gameObject);

        animating.Remove(v);
    }

    private void PlayCardUISound(AudioClip clip)
    {
        if (clip == null) return;
        cardAppearSource.PlayOneShot(clip, cardAppearVolume);
    }

    private void PlayRandomCardDrawSound()
    {
        if (cardDrawSounds == null || cardDrawSounds.Length == 0)
            return;

        AudioClip clip = cardDrawSounds[Random.Range(0, cardDrawSounds.Length)];

        PlayCardUISound(clip);
    }

    void OnDrawGizmos()
    {
        CardSystem cs = cardSystem != null ? cardSystem : GetComponentInParent<CardSystem>();
        int count = cs != null ? Mathf.Max(1, cs.handSize) : 4;
        int selected = (cs != null && Application.isPlaying) ? cs.SelectedIndex : 0;

        Matrix4x4 parent = transform.localToWorldMatrix;

        for (int i = 0; i < count; i++)
        {
            GetSlot(i, count, i == selected, out Vector3 pos, out Quaternion rot, out float scale);

            Gizmos.matrix = parent * Matrix4x4.TRS(pos, rot, Vector3.one * scale);
            Gizmos.color = i == selected ? Color.yellow : Color.cyan;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(cardSize.x, cardSize.y, 0.002f));

            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(Vector3.zero, Vector3.back * 0.3f);
        }

        Gizmos.matrix = parent;
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(spawnOffset, 0.03f);
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(playOffset, 0.03f);
    }
}
