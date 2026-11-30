using System;
using System.Linq;
using System.Collections.Generic;
using Tools.Content;
using Tools.Georeferencing;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tools.Events
{
    // Reads the same sources as gameplay/settings; never requests location or changes settings.
    public static class GameplayPlayerProfile
    {
        public static PlayerProfile Capture(SaveGameSession session, CombatController combat, DungeonGenerator dungeon)
        {
            var profile = new PlayerProfile();
            var cards = combat != null ? combat.cardSystem : null;
            var mover = combat != null ? combat.player : null;
            profile.save.runId = session != null ? session.MetricsRunId : "";
            profile.save.slot = SaveGames.ActiveSlot;
            profile.save.launchKind = session != null ? session.MetricsLaunchKind : "direct";
            profile.save.formatVersion = SaveGameData.CurrentVersion;
            profile.save.loadedFormatVersion = session != null ? session.MetricsLoadedSaveVersion : 0;
            profile.save.lastSavedUtc = session != null ? session.MetricsLastSavedUtc : "";
            profile.save.scene = combat != null ? combat.gameObject.scene.name : UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            profile.save.layoutHash = dungeon != null ? dungeon.LayoutHash : "";
            profile.save.roomId = dungeon != null && mover != null && mover.CurrentRoom != null ? dungeon.GetRoomId(mover.CurrentRoom) : "";
            profile.save.collectionCount = cards != null ? cards.collection.Count : 0;
            profile.save.deckCount = cards != null ? cards.deck.Count : 0;
            if (cards != null)
            {
                var catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourcePath);
                var ids = new Dictionary<CardData, string>();
                if (catalog != null)
                    foreach (var item in catalog.entries)
                        if (item.asset is CardData data && !string.IsNullOrWhiteSpace(item.id)) ids[data] = item.id;
                var copies = new Dictionary<CardData, int>();
                profile.save.deck = cards.deck.Select((card, slot) =>
                {
                    if (card == null) return new PlayerProfile.DeckCard { slot = slot, cardId = "", displayName = "", idSource = "missing" };
                    copies.TryGetValue(card, out int level);
                    copies[card] = ++level;
                    bool catalogued = ids.TryGetValue(card, out string id);
                    return new PlayerProfile.DeckCard { slot = slot, level = level, cardId = catalogued ? id : card.name,
                        displayName = card.displayName, idSource = catalogued ? "catalogue" : "assetName" };
                }).ToArray();
            }

            var systemMissing = new List<string>();
            profile.system.platform = ReadText(() => Application.platform.ToString(), "platform", systemMissing);
            profile.system.operatingSystem = ReadText(() => SystemInfo.operatingSystem, "operatingSystem", systemMissing);
            profile.system.deviceType = ReadText(() => SystemInfo.deviceType.ToString(), "deviceType", systemMissing);
            profile.system.language = ReadText(() => Application.systemLanguage.ToString(), "language", systemMissing);
            profile.system.unityVersion = ReadText(() => Application.unityVersion, "unityVersion", systemMissing);
            profile.system.isEditor = ReadValue(() => Application.isEditor, "isEditor", systemMissing);
            profile.system.xrActive = ReadValue(() => UnityEngine.XR.XRSettings.isDeviceActive, "xrActive", systemMissing);
            profile.system.multiplayer = ReadValue(() => NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening, "multiplayer", systemMissing);
            profile.system.unavailableFields = systemMissing.ToArray();
            profile.system.captureStatus = systemMissing.Count == 0 ? "Available" : systemMissing.Count == 8 ? "Unavailable" : "Partial";

            var locationMissing = new List<string>();
            profile.location.status = ReadValue(() => StartupLocation.Status, "status", locationMissing) ?? "Unavailable";
            profile.location.origin = ReadValue(() => StartupLocation.Origin.ToString(), "origin", locationMissing) ?? "Unknown";
            profile.location.precision = ReadValue(() => StartupLocation.Precision.ToString(), "precision", locationMissing) ?? "Unknown";
            profile.location.hasPosition = ReadValue(() => StartupLocation.Position.HasValue, "hasPosition", locationMissing);
            var accuracy = ReadValue(() => StartupLocation.AccuracyMetres, "accuracyMetres", locationMissing);
            bool validAccuracy = accuracy.HasValue && !double.IsNaN(accuracy.Value) && !double.IsInfinity(accuracy.Value) && accuracy.Value >= 0;
            if (accuracy.HasValue && !validAccuracy) locationMissing.Add("accuracyMetres");
            profile.location.hasAccuracy = profile.location.hasPosition && validAccuracy;
            profile.location.accuracyMetres = profile.location.hasAccuracy ? accuracy.Value : 0;
            profile.location.catalog = ReadValue(() => StartupLocation.Catalog != null ? StartupLocation.Catalog.name : "", "catalog", locationMissing) ?? "";
            profile.location.regionsReady = ReadValue(() => ContentAvailability.IsReady, "regionsReady", locationMissing);
            profile.location.regionIds = ReadValue(() => ContentAvailability.MatchedRegionIds.OrderBy(id => id, StringComparer.Ordinal).ToArray(), "regionIds", locationMissing) ?? Array.Empty<string>();
            profile.location.unavailableFields = locationMissing.ToArray();
            profile.location.availability = LocationAvailability(profile.location.hasPosition, profile.location.status, locationMissing.Count > 0);

            profile.settings.masterVolume = Volume("MasterVolume");
            profile.settings.playerVoiceVolume = Volume("PlayerVoiceVolume");
            profile.settings.ambientVolume = Volume("AmbientVolume");
            profile.settings.enemiesVolume = Volume("EnemiesVolume");
            profile.settings.cardsVolume = Volume("CardsVolume");
            profile.settings.menuSfxVolume = Volume("MenuSfxVolume");
            profile.settings.spokenMenus = PlayerPrefs.GetInt("Accessibility.SpokenMenus", 1) == 1;
            int size = Mathf.Clamp(PlayerPrefs.GetInt("Accessibility.TextSize", 0), 0, 2);
            profile.settings.textSizeIndex = size;
            profile.settings.textSize = size == 0 ? "Normal" : size == 1 ? "Large" : "ExtraLarge";
            profile.settings.textScale = size == 0 ? 1 : size == 1 ? 1.2f : 1.4f;
            // Active overrides, not merely the presence of a saved (possibly empty) JSON string.
            profile.settings.controlsRemapped = InputSystem.actions != null && InputSystem.actions.bindings.Any(binding => binding.hasOverrides);
            return profile;
        }

        static float Volume(string parameter) => Mathf.Clamp01(PlayerPrefs.GetFloat("Audio." + parameter, 1));

        static T ReadValue<T>(Func<T> read, string field, List<string> unavailable)
        {
            try { return read(); }
            catch (Exception) { unavailable.Add(field); return default; }
        }

        static string ReadText(Func<string> read, string field, List<string> unavailable)
        {
            string value = ReadValue(read, field, unavailable);
            if (!string.IsNullOrWhiteSpace(value) && !value.Equals("n/a", StringComparison.OrdinalIgnoreCase)
                && !value.Equals("unknown", StringComparison.OrdinalIgnoreCase) && !value.Equals("unsupported", StringComparison.OrdinalIgnoreCase)) return value;
            if (!unavailable.Contains(field)) unavailable.Add(field);
            return "";
        }

        static string LocationAvailability(bool hasPosition, string status, bool readFailed)
        {
            if (hasPosition) return "Available";
            if (readFailed) return "Error";
            string value = (status ?? "").ToLowerInvariant();
            if (value.Contains("denied")) return "PermissionDenied";
            if (value.Contains("permission unavailable")) return "PermissionUnavailable";
            if (value.Contains("disabled")) return "Disabled";
            if (value.Contains("failed") || value.Contains("timed out") || value.Contains("error")) return "Error";
            if (value.Contains("request") || value.Contains("waiting") || value.Contains("initializ") || value.Contains("refining")) return "Pending";
            return value == "not started" ? "NotStarted" : "Unavailable";
        }
    }
}
