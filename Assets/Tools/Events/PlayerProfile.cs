using System;

namespace Tools.Events
{
    // Context for a recorded attempt, not a personal account or device identifier.
    [Serializable]
    public sealed class PlayerProfile
    {
        public int version = 1;
        public SaveContext save = new SaveContext();
        public SystemContext system = new SystemContext();
        public LocationContext location = new LocationContext();
        public SettingsContext settings = new SettingsContext();

        [Serializable] public sealed class SaveContext
        {
            public string runId, launchKind, lastSavedUtc, scene, layoutHash, roomId;
            public int slot, formatVersion, loadedFormatVersion, collectionCount, deckCount;
            public DeckCard[] deck = Array.Empty<DeckCard>();
        }

        [Serializable] public sealed class DeckCard
        {
            public int slot, level;
            public string cardId, displayName, idSource;
        }

        [Serializable] public sealed class SystemContext
        {
            public string platform, operatingSystem, deviceType, language, unityVersion;
            public bool isEditor, xrActive, multiplayer;
            public string captureStatus;
            public string[] unavailableFields = Array.Empty<string>();
        }

        [Serializable] public sealed class LocationContext
        {
            public string status, origin, precision, catalog;
            public bool hasPosition, hasAccuracy, regionsReady;
            public double accuracyMetres;
            public string[] regionIds = Array.Empty<string>();
            public string availability;
            public string[] unavailableFields = Array.Empty<string>();
        }

        [Serializable] public sealed class SettingsContext
        {
            public float masterVolume, playerVoiceVolume, ambientVolume, enemiesVolume, cardsVolume, menuSfxVolume;
            public bool spokenMenus, controlsRemapped;
            public int textSizeIndex;
            public string textSize;
            public float textScale;
        }
    }
}
