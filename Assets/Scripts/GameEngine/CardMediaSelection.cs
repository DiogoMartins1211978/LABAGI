using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using System.Collections;
using SFB;

public class CardMediaSelection : MonoBehaviour
{
    [SerializeField] private TMP_Text audioStatus;
    [SerializeField] private TMP_Text iconStatus;

    [SerializeField] private MenuNarration speech;

    public AudioClip SelectedAudio { get; private set; }
    public Sprite SelectedIcon { get; private set; }

    public string SelectedAudioPath { get; private set; }
    public string SelectedIconPath { get; private set; }

    public bool TrySetAudio(AudioClip clip)
    {
        if (clip == null || clip.length <= 0f || clip.length >= 1f)
        {
            audioStatus.text = "Choose an audio clip shorter than 1 second.";
            speech.Speak("Choose an audio clip shorter than 1 second.");
            return false;
        }

        SelectedAudio = clip;
        audioStatus.text = clip.name;
        return true;
    }

    public bool TrySetIcon(Sprite icon)
    {
        if (icon == null || icon.rect.width != 300f || icon.rect.height != 300f)
        {
            iconStatus.text = "Choose a 300 × 300 px icon.";
            return false;
        }

        SelectedIcon = icon;
        iconStatus.text = icon.name;
        return true;
    }

    public void SelectAudioFile()
    {
        var filters = new[] { new ExtensionFilter("Audio files", "wav", "mp3") };

        StandaloneFileBrowser.OpenFilePanelAsync(
            "Select card audio", "", filters, false, paths =>
            {
                if (paths != null && paths.Length > 0 &&
                    !string.IsNullOrEmpty(paths[0]))
                {
                    StartCoroutine(LoadAudioFile(paths[0]));
                }
            });
    }

    public void SelectIconFile()
    {
        var filters = new[] { new ExtensionFilter("Images", "png", "jpg", "jpeg") };

        StandaloneFileBrowser.OpenFilePanelAsync(
            "Select card icon", "", filters, false, paths =>
            {
                if (paths != null && paths.Length > 0 &&
                    !string.IsNullOrEmpty(paths[0]))
                {
                    StartCoroutine(LoadIconFile(paths[0]));
                }
            });
    }

    private IEnumerator LoadAudioFile(string path)
    {
        AudioType audioType;

        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".wav":
                audioType = AudioType.WAV;
                break;

            case ".mp3":
                audioType = AudioType.MPEG;
                break;

            default:
                audioStatus.text = "Choose a WAV or MP3 file.";
                speech.Speak("Choose a WAV or MP3 file.");
                
                yield break;
        }

        using (var request = UnityWebRequestMultimedia.GetAudioClip(
            new Uri(path).AbsoluteUri, audioType))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                audioStatus.text = "Could not open the audio file.";
                speech.Speak("Could not open the audio file.");
                yield break;
            }

            AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip != null)
                clip.name = Path.GetFileName(path);

            if (TrySetAudio(clip))
                SelectedAudioPath = path;
            else if (clip != null)
                Destroy(clip);
        }
    }

    private IEnumerator LoadIconFile(string path)
    {
        using (var request = UnityWebRequestTexture.GetTexture(new Uri(path).AbsoluteUri))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                iconStatus.text = "Could not open the image file.";
                speech.Speak("Could not open the image file.");
                yield break;
            }

            Texture2D texture = DownloadHandlerTexture.GetContent(request);

            if (texture.width != 300 || texture.height != 300)
            {
                iconStatus.text = $"Choose a 300 × 300 px icon. Selected: {texture.width} × {texture.height}.";
                speech.Speak($"Choose a 300 by 300 pixel icon. Selected: {texture.width} by {texture.height}.");
                Destroy(texture);
                yield break;
            }

            Sprite icon = Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f));

            icon.name = Path.GetFileName(path);
            if (TrySetIcon(icon))
                SelectedIconPath = path;
        }
    }
}