using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace Tools.Events
{
    [Serializable] public sealed class MetricChoice
    {
        public string id, kind, label;
        public int level;
    }
    [Serializable] public sealed class MetricChoices
    {
        public int version = 1;
        public string roomId;
        public List<MetricChoice> options = new List<MetricChoice>();
    }
    [Serializable] public sealed class MetricMap
    {
        public int version = 1;
        public string layoutHash;
        public List<Node> nodes = new List<Node>();
        public List<Edge> edges = new List<Edge>();
        [Serializable] public sealed class Node { public string id, enemyId; public float x, y, z; public bool hasEnemy, hasTreasure; }
        [Serializable] public sealed class Edge { public string source, target, direction; }
    }

    public sealed partial class GameplayMetricsBridge
    {
        RewardController rewards;
        string pathDecisionId, rewardDecisionId;
        MetricChoices pathOptions, rewardOptions;
        bool pathPaused, rewardPaused, mapCaptured;
        bool Singleplayer => NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening;

        void SyncPause(string id, ref bool previous, bool paused)
        {
            if (id == null || paused == previous) return;
            if (paused) recorder.PauseDecision(id); else recorder.ResumeDecision(id);
            previous = paused;
        }

        void BindRewards()
        {
            if (rewards != null) return;
            rewards = FindAnyObjectByType<RewardController>();
            if (rewards == null) return;
            rewards.ChoicesPresented += RewardPresented;
            rewards.ChoiceConfirmed += RewardConfirmed;
            rewards.ChoicesCancelled += RewardCancelled;
        }
        void UnbindRewards()
        {
            if (rewards == null) return;
            rewards.ChoicesPresented -= RewardPresented;
            rewards.ChoiceConfirmed -= RewardConfirmed;
            rewards.ChoicesCancelled -= RewardCancelled;
        }

        void UpdatePathDecision()
        {
            if (recorder == null || !recorder.IsRecording || !Singleplayer) return;
            if (applicationPaused || PauseMenuController.BlocksGameplayInput || Time.timeScale <= 0) return;
            bool ready = mover != null && mover.isActiveAndEnabled && !mover.IsMoving && !mover.InputLocked && mover.CurrentRoom != null
                && combat.CurrentState == CombatController.State.Exploring && (rewards == null || !rewards.IsInteracting);
            if (!ready) { EndPath(true); return; }
            var options = new MetricChoices { roomId = RoomId(mover.CurrentRoom) };
            foreach (MoveDirection direction in Enum.GetValues(typeof(MoveDirection)))
            {
                var target = mover.CurrentRoom.GetNeighbor(direction);
                if (target != null) options.options.Add(new MetricChoice { id = RoomId(target), kind = "room", label = direction.ToString() });
            }
            if (pathDecisionId != null && JsonUtility.ToJson(options) == JsonUtility.ToJson(pathOptions)) return;
            EndPath(true);
            if (options.options.Count == 0) return;
            RefreshProfile();
            pathOptions = options;
            pathDecisionId = recorder.BeginDecision("path");
            pathPaused = false;
            recorder.RecordDecisionOptions(pathDecisionId, JsonUtility.ToJson(options));
        }

        void PathChosen(RoomNode target, bool moving)
        {
            if (!Singleplayer || target == null || recorder == null) return;
            RefreshProfile();
            string id = RoomId(target);
            recorder.TrackDetails("path.chosen", new MetricEvent(RoomId(mover.CurrentRoom)), "", id,
                moving ? "movement" : "blocked_by_enemy", pathDecisionId ?? "");
            if (pathDecisionId == null)
                recorder.TrackContext("decision.observation.skipped", new MetricEvent("path"), "choice_before_observation");
            else EndPath(!pathOptions.options.Any(option => option.id == id), id);
        }
        void EndPath(bool cancelled, string selected = "")
        {
            if (pathDecisionId != null && recorder != null) recorder.EndDecision(pathDecisionId, selected, cancelled);
            pathDecisionId = null;
            pathOptions = null;
            pathPaused = false;
        }

        string CardId(CardData card) => card == null ? "" : cardIds.TryGetValue(card, out var id) ? id : card.name;
        string ChestRoom(RewardChest chest)
        {
            if (dungeon != null)
                foreach (var pair in dungeon.Rooms)
                    if (pair.Value != null && pair.Value.treasure == chest) return pair.Key;
            return RoomId(mover != null ? mover.CurrentRoom : null);
        }
        void RewardPresented(RewardChest chest, CardData card, bool heartAvailable)
        {
            if (!Singleplayer || recorder == null || !recorder.IsRecording) return;
            EndPath(true);
            EndReward(true);
            rewardOptions = new MetricChoices { roomId = ChestRoom(chest) };
            if (card != null) rewardOptions.options.Add(new MetricChoice { id = "card:" + CardId(card), kind = "card", label = card.displayName,
                level = cards != null ? Mathf.Clamp(cards.GetOwnedCardCount(card) + 1, 1, 5) : 1 });
            if (heartAvailable) rewardOptions.options.Add(new MetricChoice { id = "heart", kind = "heart", label = "Heart" });
            if (rewardOptions.options.Count == 0) return;
            RefreshProfile();
            rewardDecisionId = recorder.BeginDecision("reward");
            rewardPaused = false;
            recorder.RecordDecisionOptions(rewardDecisionId, JsonUtility.ToJson(rewardOptions));
        }
        void RewardConfirmed(RewardChest chest, CardData card, bool choseCard)
        {
            if (!Singleplayer || recorder == null) return;
            RefreshProfile();
            string selected = choseCard ? "card:" + CardId(card) : "heart";
            bool valid = rewardDecisionId != null && rewardOptions.options.Any(option => option.id == selected);
            recorder.TrackDetails(valid ? "reward.chosen" : "reward.choice.unobserved", new MetricEvent(selected), "",
                ChestRoom(chest), choseCard ? "card" : "heart", rewardDecisionId ?? "");
            EndReward(!valid, selected);
        }
        void RewardCancelled() => EndReward(true);
        void EndReward(bool cancelled, string selected = "")
        {
            if (rewardDecisionId != null && recorder != null) recorder.EndDecision(rewardDecisionId, selected, cancelled);
            rewardDecisionId = null;
            rewardOptions = null;
            rewardPaused = false;
        }

        void CaptureMap()
        {
            if (mapCaptured || recorder == null || !recorder.IsRecording || dungeon == null || dungeon.Rooms.Count == 0) return;
            var map = new MetricMap { layoutHash = dungeon.LayoutHash };
            foreach (var pair in dungeon.Rooms.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var room = pair.Value;
                if (room == null) continue;
                var p = room.AnchorPosition;
                var identity = room.enemy != null ? room.enemy.GetComponent<BestiaryIdentity>() : null;
                map.nodes.Add(new MetricMap.Node { id = pair.Key, x = p.x, y = p.y, z = p.z, hasEnemy = room.enemy != null,
                    hasTreasure = room.treasure != null, enemyId = identity != null && identity.entry != null ? identity.entry.enemyId : "" });
                foreach (MoveDirection direction in Enum.GetValues(typeof(MoveDirection)))
                {
                    var target = room.GetNeighbor(direction);
                    string id = target != null ? dungeon.GetRoomId(target) : null;
                    if (id != null) map.edges.Add(new MetricMap.Edge { source = pair.Key, target = id, direction = direction.ToString() });
                }
            }
            recorder.TrackDetails("map.snapshot", new MetricEvent(Guid.NewGuid().ToString("N")), JsonUtility.ToJson(map));
            mapCaptured = true;
        }
    }
}
