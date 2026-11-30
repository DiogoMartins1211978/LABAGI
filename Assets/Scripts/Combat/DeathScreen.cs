using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

public class DeathScreen : MonoBehaviour
{
    [SerializeField] private CanvasGroup deathPanel;
    //[SerializeField] private Behaviour[] gameplayControls;

    [SerializeField] private AudioSource deathAudioSource;
    [SerializeField, Min(0f)] private float deathSoundDelay = 3f;
    [SerializeField, Min(0f)] private float fadeInDuration = 0.75f;
    [SerializeField, Min(0f)] private float fadeOutDuration = 0.75f;
    [SerializeField, Min(0f)] private float minimumVisibleTime = 1f;

    private static int pendingRestartScene = -1;

    private bool isTransitioning;
    private bool[] previousControlStates;

    private void Awake()
    {
        bool isRestart = pendingRestartScene == gameObject.scene.buildIndex
            && pendingRestartScene >= 0;

        deathPanel.alpha = isRestart ? 1f : 0f;
        deathPanel.blocksRaycasts = isRestart;
        deathPanel.interactable = false;

        if (isRestart)
        {
            pendingRestartScene = -1;
            isTransitioning = true;
            //DisableControls();
            StartCoroutine(RevealGameplay());
        }
    }

    public void ShowDeathScreen()
    {
        if (isTransitioning)
            return;

        isTransitioning = true;
        //DisableControls();
        deathPanel.blocksRaycasts = true;

        StartCoroutine(DeathSequence());
    }

    private IEnumerator DeathSequence()
    {
        float deathTime = Time.unscaledTime;
        float restartTime = deathTime + fadeInDuration + minimumVisibleTime;
        bool hasDeathSound = deathAudioSource != null && deathAudioSource.clip != null;
        bool soundPlayed = false;

        while (true)
        {
            float now = Time.unscaledTime;
            deathPanel.alpha = fadeInDuration > 0f
                ? Mathf.Clamp01((now - deathTime) / fadeInDuration)
                : 1f;

            if (hasDeathSound && !soundPlayed && now >= deathTime + deathSoundDelay)
            {
                deathAudioSource.Play();
                soundPlayed = true;
                restartTime = Mathf.Max(restartTime, now + deathAudioSource.clip.length);
            }

            if (now >= restartTime && (!hasDeathSound || soundPlayed))
                break;

            yield return null;
        }

        deathPanel.alpha = 1f;
        pendingRestartScene = gameObject.scene.buildIndex;
        SceneManager.LoadScene(pendingRestartScene);
    }

    private IEnumerator RevealGameplay()
    {
        float elapsed = 0f;

        while (elapsed < fadeOutDuration)
        {
            yield return null;
            elapsed += Time.unscaledDeltaTime;
            deathPanel.alpha = 1f - Mathf.Clamp01(elapsed / fadeOutDuration);
        }

        deathPanel.alpha = 0f;
        deathPanel.blocksRaycasts = false;

        /*for (int i = 0; i < gameplayControls.Length; i++)
        {
            if (gameplayControls[i] != null)
                gameplayControls[i].enabled = previousControlStates[i];
        }*/

        isTransitioning = false;
    }

    /*private void DisableControls()
    {
        previousControlStates = new bool[gameplayControls.Length];

        for (int i = 0; i < gameplayControls.Length; i++)
        {
            Behaviour control = gameplayControls[i];
            if (control == null)
                continue;

            previousControlStates[i] = control.enabled;
            control.enabled = false;
        }
    }*/
}