using UnityEngine;
using Tools.Content;

// One shared gate for cards and enemies in the book. Hover, keyboard focus and touch
// reuse hand feedback without queuing or layering preview sequences.
public sealed class BookCardPreviewAudio : MonoBehaviour
{
    static BookCardPreviewAudio instance;
    CardAudioPlayer playing;
    float nextPreview;
    bool enemyPreview;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() => instance = null;

    public static bool TryPlay(CardData card, int level = 1, System.Action completed = null)
    {
        if (card == null || card.cardSound == null) return false;
        if (!TryGetOrigin(out var origin)) return false;
        instance.enemyPreview = false;
        instance.playing = card.PlayCardPreview(origin, Mathf.Max(1, level));
        float duration = card.cardSound.length + (card.shinySound != null ? card.shinySound.length * Mathf.Max(0, level - 1) : 0);
        instance.nextPreview = Time.unscaledTime + Mathf.Max(.5f, duration + .2f);
        if (completed != null) instance.StartCoroutine(instance.AfterPreview(completed));
        return true;
    }

    public static bool TryPlayEnemy(BestiaryEntry entry, System.Action completed = null)
    {
        var enemy = FindEnemyDefinition(entry);
        if (enemy == null || enemy.presenceAudioClip == null || !TryGetOrigin(out var origin)) return false;
        var host = new GameObject("BestiaryEnemyAudio");
        host.transform.position = origin.position;
        var source = host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0;
        source.ignoreListenerPause = true;
        source.volume = enemy.PresencePreviewVolume;
        if (enemy.presenceAudioSource != null) source.outputAudioMixerGroup = enemy.presenceAudioSource.outputAudioMixerGroup;
        instance.enemyPreview = true;
        instance.playing = host.AddComponent<CardAudioPlayer>();
        instance.playing.PlaySequence(source, enemy.presenceAudioClip, null, 1, true);
        instance.nextPreview = Time.unscaledTime + Mathf.Max(.5f, enemy.presenceAudioClip.length + .2f);
        if (completed != null) instance.StartCoroutine(instance.AfterPreview(completed));
        return true;
    }

    static Enemy FindEnemyDefinition(BestiaryEntry entry)
    {
        if (entry == null) return null;
        var catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourcePath);
        if (catalog != null)
            foreach (var item in catalog.entries)
            {
                var prefab = item.asset as GameObject;
                var identity = prefab != null ? prefab.GetComponentInChildren<BestiaryIdentity>(true) : null;
                if (Matches(identity, entry)) return identity.GetComponent<Enemy>();
            }
        var model = entry.modelPrefab != null ? entry.modelPrefab.GetComponentInChildren<Enemy>(true) : null;
        if (model != null) return model;
        foreach (var identity in FindObjectsByType<BestiaryIdentity>(FindObjectsInactive.Include))
            if (Matches(identity, entry)) return identity.GetComponent<Enemy>();
        return null;
    }

    static bool Matches(BestiaryIdentity identity, BestiaryEntry entry) => identity != null && identity.entry != null &&
        (identity.entry == entry || !string.IsNullOrWhiteSpace(entry.enemyId) && identity.entry.enemyId == entry.enemyId);

    static bool TryGetOrigin(out Transform origin)
    {
        origin = null;
        if (instance == null)
        {
            var owner = FindAnyObjectByType<BestiaryController>();
            if (owner == null) return false;
            instance = owner.GetComponent<BookCardPreviewAudio>() ?? owner.gameObject.AddComponent<BookCardPreviewAudio>();
        }
        if (instance.playing != null || Time.unscaledTime < instance.nextPreview) return false;
        foreach (var listener in FindObjectsByType<AudioListener>())
            if (listener.isActiveAndEnabled) { origin = listener.transform; break; }
        if (origin == null) return false;
        return true;
    }

    public static void StopCardPreview()
    {
        if (instance != null && instance.playing != null && !instance.enemyPreview) StopCurrent();
    }

    System.Collections.IEnumerator AfterPreview(System.Action completed)
    {
        while (playing != null) yield return null;
        completed();
    }

    public static void StopCurrent()
    {
        if (instance == null) return;
        instance.StopAllCoroutines();
        if (instance.playing != null) Destroy(instance.playing.gameObject);
        instance.playing = null;
        instance.nextPreview = Time.unscaledTime + .2f;
    }
    void OnDisable() => StopCurrent();
}
