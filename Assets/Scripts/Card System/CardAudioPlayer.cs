using System.Collections;
using UnityEngine;

public class CardAudioPlayer : MonoBehaviour
{
    public void PlaySequence(AudioSource source, AudioClip cardSound, AudioClip shinySound, int currentLevel, bool unscaledTime = false)
    {
        if (unscaledTime) source.ignoreListenerPause = true;
        StartCoroutine(PlaySequenceCoroutine(source, cardSound, shinySound, currentLevel));
    }

    private IEnumerator PlaySequenceCoroutine(AudioSource source, AudioClip cardSound, AudioClip shinySound, int currentLevel)
    {
        if (cardSound != null)
        {
            yield return PlayLoadedClip(source, cardSound);
        }

        int shinyCount = Mathf.Max(0, currentLevel - 1);

        for (int i = 0; i < shinyCount; i++)
        {
            if (shinySound == null) break;

            yield return PlayLoadedClip(source, shinySound);
        }

        Destroy(gameObject);
    }

    private IEnumerator PlayLoadedClip(AudioSource source, AudioClip clip)
    {
        if (clip.loadState == AudioDataLoadState.Unloaded && !clip.LoadAudioData())
        {
            Debug.LogError("[Card Audio] Could not load audio data: " + clip.name, this);
            yield break;
        }
        float deadline = Time.realtimeSinceStartup + 10f;
        while (clip.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (clip.loadState != AudioDataLoadState.Loaded)
        {
            Debug.LogError("[Card Audio] Audio clip not ready: " + clip.name + "; state=" + clip.loadState, this);
            yield break;
        }
        source.clip = clip;
        source.Play();
        yield return null; // Allow the audio system to start before testing completion.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log("[Card Audio] Playing " + clip.name + "; seconds=" + clip.length + "; samples=" + clip.samples
            + "; playing=" + source.isPlaying, this);
#endif
        // Keep the host alive until Unity actually finishes, including pauses.
        while (source != null && (source.isPlaying || (AudioListener.pause && !source.ignoreListenerPause))) yield return null;
    }
}
