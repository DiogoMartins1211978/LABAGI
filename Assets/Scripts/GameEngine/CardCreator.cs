using TMPro;
using UnityEngine;
using UnityEngine.Events;

public class CardCreator : MonoBehaviour
{
    [SerializeField] private CardData cardTemplate;
    [SerializeField] private CardMediaSelection mediaSelection;

    [SerializeField] private TMP_InputField nameInput;
    [SerializeField] private TMP_Dropdown cardTypeDropdown;
    [SerializeField] private TMP_Dropdown abilityTypeDropdown;
    [SerializeField] private TMP_InputField effectValueInput;
    [SerializeField] private TMP_InputField turnsInput;
    [SerializeField] private TMP_Text statusText;

    [SerializeField] private UnityEvent<CardData> onCardCreated = new();

    [SerializeField] private MenuNarration speech;

    [SerializeField] private string cardsFolder = "Assets/Scripts/Card System/PlayerCards";

    private static readonly CardType[] CardTypes =
    {
        CardType.Attack,
        CardType.Defense,
        CardType.Ability,
        CardType.Trap
    };

    private static readonly AbilityType[] AbilityTypes =
    {
        AbilityType.Heal,
        AbilityType.DamageOverTime
    };

    public void CreateCard()
    {
        string cardName = nameInput.text.Trim();

        if (string.IsNullOrEmpty(cardName))
        {
            statusText.text = "Enter a card name.";
            return;
        }

        int cardTypeIndex = cardTypeDropdown.value;
        if (cardTypeIndex < 0 || cardTypeIndex >= CardTypes.Length)
        {
            statusText.text = "Choose a card type.";
            return;
        }

        CardType cardType = CardTypes[cardTypeIndex];
        AbilityType abilityType = AbilityType.None;

        if (cardType == CardType.Ability)
        {
            int abilityIndex = abilityTypeDropdown.value;
            if (abilityIndex < 0 || abilityIndex >= AbilityTypes.Length)
            {
                statusText.text = "Choose an ability type.";
                speech.Speak("Choose an ability type.");
                return;
            }

            abilityType = AbilityTypes[abilityIndex];
        }

        if (!int.TryParse(effectValueInput.text, out int effectValue) || effectValue < 0)
        {
            statusText.text = "Enter an effect value of 1 or more.";
            speech.Speak("Enter an effect value of 1 or more.");
            return;
        }

        int effectDuration = 0;
        if (abilityType == AbilityType.DamageOverTime &&
            (!int.TryParse(turnsInput.text, out effectDuration) || effectDuration < 1))
        {
            statusText.text = "Enter a duration of at least 1 turn.";
            speech.Speak("Enter a duration of at least 1 turn.");
            return;
        }

        Sprite icon = mediaSelection.SelectedIcon;
        AudioClip audio = mediaSelection.SelectedAudio;

        if (icon == null || audio == null)
        {
            statusText.text = "Choose a valid card icon and audio clip.";
            speech.Speak("Choose a valid card icon and audio clip.");
            return;
        }

        CardData card = Instantiate(cardTemplate);
        card.name = cardName;
        card.displayName = cardName;
        card.type = cardType;
        card.abilityType = abilityType;
        card.effectValue = effectValue;
        card.effectDuration = effectDuration;
        card.frontArt = icon.texture;
        card.cardSound = audio;

        statusText.text = $"Created: {card.displayName}";
        speech.Speak($"Created: {card.displayName}");
        SaveCardAsset(card);
    }

#if UNITY_EDITOR
    private void SaveCardAsset(CardData card)
    {
        if (!UnityEditor.AssetDatabase.IsValidFolder(cardsFolder))
        {
            Destroy(card);
            statusText.text = $"Card folder not found: {cardsFolder}";
            return;
        }

        string fileName = System.Text.RegularExpressions.Regex
            .Replace(card.displayName, @"[^\p{L}\p{N}_ -]", "_")
            .Trim();

        string cardPath = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(
            $"{cardsFolder}/Card_{fileName}.asset");

        string basePath = System.IO.Path.ChangeExtension(cardPath, null);
        string iconPath = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(
            basePath + "_Icon" + System.IO.Path.GetExtension(mediaSelection.SelectedIconPath));
        string audioPath = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(
            basePath + "_Audio" + System.IO.Path.GetExtension(mediaSelection.SelectedAudioPath));

        try
        {
            System.IO.File.Copy(mediaSelection.SelectedIconPath, iconPath);
            System.IO.File.Copy(mediaSelection.SelectedAudioPath, audioPath);

            UnityEditor.AssetDatabase.ImportAsset(
                iconPath, UnityEditor.ImportAssetOptions.ForceSynchronousImport);
            UnityEditor.AssetDatabase.ImportAsset(
                audioPath, UnityEditor.ImportAssetOptions.ForceSynchronousImport);

            card.frontArt = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
            card.cardSound = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(audioPath);

            if (card.frontArt == null || card.cardSound == null)
                throw new System.InvalidOperationException("Could not import the card media.");

            UnityEditor.AssetDatabase.CreateAsset(card, cardPath);
            UnityEditor.AssetDatabase.SaveAssets();
        }
        catch (System.Exception error)
        {
            foreach (string path in new[] { cardPath, iconPath, audioPath })
            {
                if (!UnityEditor.AssetDatabase.DeleteAsset(path) && System.IO.File.Exists(path))
                    System.IO.File.Delete(path);
            }

            if (card != null)
                Destroy(card);

            statusText.text = "Could not save the card. See the Console.";
            Debug.LogException(error, this);
            return;
        }

        statusText.text = $"Saved: {cardPath}";
        UnityEditor.EditorGUIUtility.PingObject(card);
    }
#endif
}