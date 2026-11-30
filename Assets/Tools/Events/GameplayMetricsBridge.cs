using System;
using System.Collections;
using System.Collections.Generic;
using Tools.Content;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tools.Events
{
    // Gameplay knows only its ordinary events. This observer owns metric names,
    // encounter identity and definitions, so future combat changes stay local here.
    [DefaultExecutionOrder(3000), DisallowMultipleComponent]
    public sealed partial class GameplayMetricsBridge : MonoBehaviour
    {
        CombatController combat;
        CardSystem cards;
        PlayerNodeMover mover;
        PlayerHealth health;
        DungeonGenerator dungeon;
        MetricsRecorder recorder;
        SaveGameSession saveSession;
        float nextProfileCheck;
        readonly Dictionary<CardData, string> cardIds = new Dictionary<CardData, string>();
        readonly HashSet<string> completedRooms = new HashSet<string>();
        static MetricsRecorder sessionRecorder;
        string encounterId, encounterRoom, decisionId;
        int turns, damageReceived;
        bool multiplayer, decisionPaused, applicationPaused;
        bool initialRoomObserved;
        public MetricsRecorder Recorder => recorder;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetBootstrap()
        {
            SceneManager.sceneLoaded -= EnsureObserver;
            sessionRecorder = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            EnsureSessionRecorder();
            SceneManager.sceneLoaded -= EnsureObserver;
            SceneManager.sceneLoaded += EnsureObserver;
            EnsureObserver(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        static MetricsRecorder EnsureSessionRecorder()
        {
            if (sessionRecorder != null) return sessionRecorder;
            sessionRecorder = FindAnyObjectByType<MetricsRecorder>();
            if (sessionRecorder != null) return sessionRecorder;
            var owner = new GameObject("Gameplay Metrics Session");
            DontDestroyOnLoad(owner);
            sessionRecorder = owner.AddComponent<MetricsRecorder>();
            return sessionRecorder;
        }

        public static void RecordSignal(string eventName, string context = "")
        {
            if (!Application.isPlaying) return;
            EnsureSessionRecorder().TrackSignal(eventName, context);
        }

        static void EnsureObserver(Scene scene, LoadSceneMode mode)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var panel in root.GetComponentsInChildren<MenuPanelFocus>(true))
                {
                    string signal = panel.name switch
                    {
                        "AudioPanel" => "options.audio.opened",
                        "AccessibilityPanel" => "options.accessibility.opened",
                        "ControlsPanel" => "options.controls.opened",
                        _ => null
                    };
                    if (signal == null) continue;
                    var observer = panel.GetComponent<MenuPanelSignal>() ?? panel.gameObject.AddComponent<MenuPanelSignal>();
                    observer.Configure(signal);
                }
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponentInChildren<GameplayMetricsBridge>(true) != null) return;
            foreach (var root in scene.GetRootGameObjects())
            {
                var controller = root.GetComponentInChildren<CombatController>(true);
                if (controller == null) continue;
                var host = new GameObject("Gameplay Metrics");
                SceneManager.MoveGameObjectToScene(host, scene);
                host.AddComponent<GameplayMetricsBridge>().combat = controller;
                return;
            }
        }

        IEnumerator Start()
        {
            yield return null; // Save restoration and local-player setup run first.
            if (combat == null) combat = FindAnyObjectByType<CombatController>();
            if (combat == null) { enabled = false; yield break; }
            var session = FindAnyObjectByType<SaveGameSession>();
            saveSession = session;
            if (session != null && !session.IsReady) { enabled = false; yield break; }
            recorder = EnsureSessionRecorder();
            if (!recorder.IsRecording) { enabled = false; yield break; }
            recorder.StartRun(session != null ? session.MetricsRunId : Guid.NewGuid().ToString("N"));
            dungeon = FindAnyObjectByType<DungeonGenerator>();
            RefreshProfile();
            if (saveSession != null) saveSession.Saved += RefreshProfile;
            var catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourcePath);
            if (catalog != null && catalog.entries != null)
                foreach (var entry in catalog.entries)
                    if (entry.asset is CardData card && !string.IsNullOrWhiteSpace(entry.id)) cardIds[card] = entry.id;
            combat.CombatStarted += CombatStarted;
            combat.CombatEnded += CombatEnded;
            CaptureMap();
            BindLocalPlayer();
            if (combat.CurrentState == CombatController.State.Combat)
                recorder.Track("combat.observation.skipped", new MetricEvent("joined_after_start"));
        }

        void BindLocalPlayer()
        {
            var nextHealth = combat.LocalPlayerHealth;
            if (health != nextHealth)
            {
                if (health != null) health.DamageTaken -= DamageTaken;
                health = nextHealth;
                if (health != null) health.DamageTaken += DamageTaken;
            }
            if (cards != combat.cardSystem)
            {
                if (cards != null) { cards.TurnStarted -= TurnStarted; cards.CardPlayed -= CardPlayed; }
                cards = combat.cardSystem;
                if (cards != null) { cards.TurnStarted += TurnStarted; cards.CardPlayed += CardPlayed; }
            }
            if (mover != combat.player)
            {
                if (mover != null) { mover.RoomEntered -= RoomEntered; mover.LeaveBlocked -= LeaveBlocked; mover.MoveChosen -= PathChosen; }
                mover = combat.player;
                if (mover != null)
                {
                    mover.RoomEntered += RoomEntered;
                    mover.LeaveBlocked += LeaveBlocked;
                    mover.MoveChosen += PathChosen;
                    if (mover.CurrentRoom != null) RoomEntered(mover.CurrentRoom);
                }
            }
            BindRewards();
        }

        void LateUpdate()
        {
            if (recorder == null || combat == null) return;
            BindLocalPlayer();
            CaptureMap();
            if (mover != null) TryCompleteRoom(mover.CurrentRoom);
            if (Time.unscaledTime >= nextProfileCheck)
            {
                nextProfileCheck = Time.unscaledTime + .5f;
                RefreshProfile();
            }
            bool paused = applicationPaused || PauseMenuController.BlocksGameplayInput || Time.timeScale <= 0;
            if (!paused) UpdatePathDecision();
            SyncPause(decisionId, ref decisionPaused, paused);
            SyncPause(pathDecisionId, ref pathPaused, paused);
            SyncPause(rewardDecisionId, ref rewardPaused, paused);
        }

        string RoomId(RoomNode room)
        {
            if (room == null) return "unknown-room";
            string id = dungeon != null ? dungeon.GetRoomId(room) : null;
            return string.IsNullOrEmpty(id) ? room.name : id;
        }

        void RefreshProfile()
        {
            if (recorder != null && recorder.IsRecording)
                recorder.RecordPlayerProfile(GameplayPlayerProfile.Capture(saveSession, combat, dungeon));
        }

        void RoomEntered(RoomNode room)
        {
            RefreshProfile();
            if (room != null)
            {
                string arrival = initialRoomObserved ? "" : saveSession != null && saveSession.MetricsLaunchKind == "resumed" ? "resume" : "spawn";
                recorder.TrackContext("room.entered", new MetricEvent(RoomId(room)), arrival);
                initialRoomObserved = true;
            }
            TryCompleteRoom(room);
            UpdatePathDecision();
        }

        void TryCompleteRoom(RoomNode room)
        {
            if (room == null || recorder == null || !recorder.IsRecording) return;
            string id = RoomId(room);
            if (completedRooms.Contains(id)) return;
            if (room.enemy != null && !room.enemy.Resolved && room.enemy.isActiveAndEnabled) return;
            if (room.treasure != null && !room.treasure.IsOpened && !room.treasure.IsClaimed) return;
            completedRooms.Add(id);
            string reason = room.treasure != null ? "treasure_discovered" : room.enemy != null ? "enemy_defeated" : "empty";
            recorder.TrackContext("room.completed", new MetricEvent(id), reason);
        }

        void LeaveBlocked(RoomNode target)
        {
            var room = mover != null ? mover.CurrentRoom : null;
            var enemy = room != null ? room.enemy : null;
            if (target == null || enemy == null || enemy.Resolved || !enemy.isActiveAndEnabled) return;
            RefreshProfile();
            var identity = enemy.GetComponent<BestiaryIdentity>();
            string id = identity != null && identity.entry != null ? identity.entry.enemyId : enemy.name;
            recorder.TrackContext("room.exit.blocked", new MetricEvent(RoomId(room), 1), RoomId(target), id);
        }

        void CombatStarted(Enemy enemy, CombatStart start)
        {
            EndPath(true);
            Finish("interrupted");
            BindLocalPlayer();
            encounterId = Guid.NewGuid().ToString("N");
            encounterRoom = RoomId(mover != null ? mover.CurrentRoom : null);
            turns = damageReceived = 0;
            multiplayer = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
            RefreshProfile();
            recorder.TrackContext("combat.started", new MetricEvent(encounterId), encounterRoom, enemy != null ? enemy.name : "unknown-enemy");
            var identity = enemy != null ? enemy.GetComponent<BestiaryIdentity>() : null;
            string enemyId = identity != null && identity.entry != null ? identity.entry.enemyId : "";
            recorder.TrackContext("combat.mode", new MetricEvent(encounterId), enemyId, multiplayer ? "multiplayer" : "singleplayer");
            // Multiplayer currently reports PlayerSpotted for every participant,
            // so it cannot establish who initiated the encounter.
            string initiation = multiplayer ? "unknown" : start == CombatStart.Ambushed ? "forced_exit" : "player_initiated";
            recorder.TrackContext("combat.initiation", new MetricEvent(encounterId), encounterRoom, initiation);
        }

        void TurnStarted()
        {
            if (encounterId == null || combat.CurrentState != CombatController.State.Combat) return;
            RefreshProfile();
            EndDecision(null, true);
            recorder.Track("combat.turn.started", new MetricEvent(encounterId, ++turns));
            if (recorder.IsRecording) decisionId = recorder.BeginDecision("card");
            decisionPaused = false;
        }

        void CardPlayed(CardData card)
        {
            if (encounterId == null || card == null) return;
            RefreshProfile();
            string id = cardIds.TryGetValue(card, out var permanentId) ? permanentId : card.name;
            recorder.TrackContext("card.played", new MetricEvent(id), encounterId);
            EndDecision(id, false);
        }

        void EndDecision(string selected, bool cancelled)
        {
            if (decisionId == null) return;
            recorder.EndDecision(decisionId, selected ?? "", cancelled);
            decisionId = null;
            decisionPaused = false;
        }

        void DamageTaken(int amount)
        {
            if (amount > 0 && Singleplayer && health != null && health.IsDead && recorder != null)
            {
                RefreshProfile();
                recorder.TrackContext("player.died", new MetricEvent(RoomId(mover != null ? mover.CurrentRoom : null)), "health_zero");
            }
            if (encounterId == null || amount <= 0 || combat.CurrentState != CombatController.State.Combat) return;
            RefreshProfile();
            damageReceived += amount;
            recorder.TrackContext("damage.received", new MetricEvent(encounterId, amount), "health_lost");
            if (!multiplayer && health != null && health.IsDead) Finish("defeat");
        }

        void CombatEnded(Enemy enemy, bool defeated)
        {
            Finish(defeated ? "victory" : health != null && health.IsDead ? "defeat" : "interrupted");
        }

        void Finish(string outcome)
        {
            if (encounterId == null || recorder == null) return;
            RefreshProfile();
            EndDecision(null, true);
            recorder.TrackContext("combat.turns", new MetricEvent(encounterId, turns), "player_turns_started");
            recorder.TrackContext("combat.damage.received", new MetricEvent(encounterId, damageReceived), "health_lost");
            if (outcome == "victory" || outcome == "defeat")
            {
                recorder.TrackContext("combat.ended", new MetricEvent(encounterId, outcome == "victory" ? 1 : 0), encounterRoom, outcome);
                if (outcome == "victory" && mover != null) TryCompleteRoom(mover.CurrentRoom);
            }
            else recorder.TrackContext("combat.aborted", new MetricEvent(encounterId), encounterRoom, outcome);
            encounterId = null;
            recorder.Flush();
        }

        void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            if (recorder == null) return;
            bool stopClock = paused || PauseMenuController.BlocksGameplayInput || Time.timeScale <= 0;
            SyncPause(decisionId, ref decisionPaused, stopClock);
            SyncPause(pathDecisionId, ref pathPaused, stopClock);
            SyncPause(rewardDecisionId, ref rewardPaused, stopClock);
        }
        void OnApplicationQuit() => Finish("interrupted");
        void OnDisable()
        {
            Finish("interrupted");
            if (combat != null) { combat.CombatStarted -= CombatStarted; combat.CombatEnded -= CombatEnded; }
            if (cards != null) { cards.TurnStarted -= TurnStarted; cards.CardPlayed -= CardPlayed; }
            if (mover != null) { mover.RoomEntered -= RoomEntered; mover.LeaveBlocked -= LeaveBlocked; }
            if (health != null) health.DamageTaken -= DamageTaken;
            if (saveSession != null) saveSession.Saved -= RefreshProfile;
            EndPath(true);
            EndReward(true);
            UnbindRewards();
            if (mover != null) mover.MoveChosen -= PathChosen;
            recorder?.EndRun();
        }
    }
}
