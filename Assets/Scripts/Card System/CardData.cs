using System.Collections;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UIElements;
using static UnityEngine.GraphicsBuffer;

public enum CardType
{
    Attack,
    Defense,
    Ability,
    Trap
}

public enum AbilityType
{
    Heal,
    DamageOverTime,
    None
}

[CreateAssetMenu(menuName = "Cards/Card", fileName = "NewCard")]
public class CardData : ScriptableObject
{
    public string displayName = "New Card";
    [TextArea] public string description;
    [Tooltip("Max copies of this card allowed in one deck")]
    public int maxCopies = 5;

    [Header("Card Type")]
    public CardType type;

    [Header("Ability")]
    public AbilityType abilityType;

    [Tooltip("Damage, shield or other effect value depending on the card type")]
    public int effectValue = 0;

    [Tooltip("Duration in rounds for effects that require it")]
    public int effectDuration = 0;

    [Header("Visuals")]
    [Tooltip("Card prefab (or Prefab Variant) with a CardView on its root")]
    public CardView cardPrefab;
    [Tooltip("Picture shown on the front of the card")]
    public Texture2D frontArt;

    [Header("Audio")]
    [Tooltip("Short sound played when the card is used")]
    public AudioClip cardSound;
    [Tooltip("Shiny sound played according to card level")]
    public AudioClip shinySound;

    [Header("Audio")]
    [SerializeField] private AudioMixerGroup cardAudioGroup;

    public CardView CreateView(Transform parent = null, int level = 1)
    {
        if (cardPrefab == null)
        {
            Debug.LogWarning($"[Card] {displayName} has no Card Prefab assigned.");
            return null;
        }

        CardView view = Instantiate(cardPrefab, parent);
        view.Setup(this, level);
        return view;
    }


    public virtual void OnPlay(PlayerHealth player, Enemy target, int currentLevel = 1)
    {
        PlayCardFeedback(null, currentLevel);

        ApplyEffects(player, target, currentLevel);
    }

    public virtual void ApplyEffects(PlayerHealth player, Enemy target, int currentLevel = 1)
    {
        switch (type)
        {
            case CardType.Attack:
                Debug.LogWarning($"[Card] {displayName} was played.");

                if (target != null)
                    target.TakeDamage(effectValue);
                else
                    Debug.LogWarning("TARGET IS NULL.");

                break;

            case CardType.Defense:
                if (player != null)
                    player.AddShield(effectValue);

                break;

            case CardType.Ability:
                if (player == null)
                    return;

                switch (abilityType)
                {
                    case AbilityType.Heal:
                        player.Heal(effectValue);
                        break;

                    case AbilityType.DamageOverTime:
                        if (target != null)
                            target.ApplyDamageOverTime(
                                effectValue,
                                effectDuration,
                                this,
                                currentLevel
                            );
                        break;
                }

                break;

            case CardType.Trap:
                // Implementar depois
                break;
        }
    }


    public void PlayCardFeedback(Transform soundOrigin = null, int currentLevel = 1, float volumeMultiplier = 1f)
    {
        CreateFeedback(soundOrigin, currentLevel, volumeMultiplier, false);
    }

    public CardAudioPlayer PlayCardPreview(Transform soundOrigin, int currentLevel = 1)
    {
        return CreateFeedback(soundOrigin, currentLevel, 1f, true);
    }

    CardAudioPlayer CreateFeedback(Transform soundOrigin, int currentLevel, float volumeMultiplier, bool preview)
    {
        if (cardSound == null)
        {
            Debug.LogWarning("[Card Audio] Missing cardSound on " + displayName, this);
            if (shinySound == null || currentLevel <= 1) return null;
        }
        Vector3 position;

        if (soundOrigin != null)
        {
            position = soundOrigin.position;
        }
        else
        {
            // Local feedback belongs at the listener, not a stationary manager
            // or world origin. The shared scene need not have a Player tag,
            // and VR can place the tracked head away from the legacy body.
            AudioListener listener = null;
            foreach (var candidate in Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude))
                if (candidate.isActiveAndEnabled) { listener = candidate; break; }
            GameObject player = listener == null ? GameObject.FindGameObjectWithTag("Player") : null;
            position = listener != null ? listener.transform.position
                : player != null ? player.transform.position : Vector3.zero;
        }

        GameObject audioHost = new GameObject($"CardAudio_{displayName}");
        audioHost.transform.position = position;

        AudioSource source = audioHost.AddComponent<AudioSource>();

        // Local card feedback is a player cue, not a world emitter. Explicit
        // origins (other players, enemies, rewards) retain spatial playback.
        source.spatialBlend = !preview && soundOrigin != null ? 1f : 0f;
        source.playOnAwake = false;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.outputAudioMixerGroup = cardAudioGroup;

        source.volume = Mathf.Clamp01(volumeMultiplier);
        source.ignoreListenerPause = preview;
        LogAudioState(source);

        var feedback = audioHost.AddComponent<CardAudioPlayer>();
        feedback.PlaySequence(source, cardSound, shinySound, currentLevel, preview);
        return feedback;
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
    void LogAudioState(AudioSource source)
    {
        float cardsDb = 0, masterDb = 0;
        var mixer = cardAudioGroup != null ? cardAudioGroup.audioMixer : null;
        if (mixer != null) { mixer.GetFloat("CardsVolume", out cardsDb); mixer.GetFloat("MasterVolume", out masterDb); }
        Debug.Log("[Card Audio] " + displayName + "; clip=" + (cardSound != null ? cardSound.name : "MISSING")
            + "; state=" + (cardSound != null ? cardSound.loadState.ToString() : "none")
            + "; spatial=" + source.spatialBlend + "; sourceVolume=" + source.volume
            + "; cardsDb=" + cardsDb + "; masterDb=" + masterDb
            + "; listenerVolume=" + AudioListener.volume + "; listenerPaused=" + AudioListener.pause, this);
    }
}
