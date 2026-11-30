# Events And Metrics

Channels connect publishers to listeners. Create an asset, assign that same asset to both sides, and publish after an action succeeds. Classes use `Tools.Events`.

## Create And Connect

- **Create > Events > Signal**: a notification without a payload.
- **Create > Events > Metric**: a subject ID and optional numeric value.
- Ready-made examples are in `Channels/`.

```csharp
using Tools.Events;

[SerializeField] private SignalChannel panelOpened;
[SerializeField] private MetricChannel roomEntered;

// Inside the methods that complete these actions:
panelOpened.Raise();
roomEntered.Raise(new MetricEvent(roomId));
```

Add a `SignalListener` to connect a Signal to Inspector responses. Code listeners subscribe to `channel.Raised` in `OnEnable` and unsubscribe in `OnDisable`. Delivery is synchronous on Unity's main thread, to current listeners only. Avoid throwing exceptions from listeners.

An asset does not detect an action. Its publisher supplies the data, and listeners decide what to do with it. Create another asset to add a new event with the same payload format.

## Record

Add one `MetricsRecorder` to an object that lives for the session. Preserve that object across scenes when needed. In its Metrics or Signals list, assign a channel and the exported event name. For example, bind `RoomEntered` to `room.entered` or `PanelOpened` to `panel.opened`.

```csharp
recorder.StartRun(runId); // New ID per attempt; retain it when resuming.
roomEntered.Raise(new MetricEvent(roomId));
combatEnded.Raise(new MetricEvent(combatId, victory ? 1 : 0));
recorder.EndRun();
```

The recorder generates a session ID on enable. The selected recording folder represents one local history. Channel assets alone do not instrument gameplay; the adapter below supplies the current game's events.

## Current Gameplay Integration

`GameplayMetricsBridge` starts a persistent session recorder from the first loaded scene, including the main menu, and creates a scene-local observer when a scene contains `CombatController`. The observer starts/ends its run on gameplay entry/exit, observes the controller, local player's health, card system and room mover, and unsubscribes on unload. The recorder survives scene changes and supports several runs in one session. No scene or prefab setup is required. The generic recorder and channel APIs remain available for future systems. Do not also publish the same gameplay events through Inspector bindings, or they will be recorded twice.

`SaveGameSession.metricsRunId` persists the attempt identity across Continue. Older saves without it use a stable legacy ID until they are saved again. Each recording session and encounter has its own ID. A failed save restoration does not start a new measured attempt.

| Automatically recorded | Definition |
|---|---|
| `combat.started`, `combat.mode` | Unique local encounter, room, enemy name and singleplayer/multiplayer mode |
| `combat.initiation` | Encounter ID with room context and origin: `player_initiated` after spotting an enemy, `forced_exit` when attempting to leave, or `unknown` for multiplayer |
| `combat.turn.started`, `combat.turns` | Player turns **started**, including the winning turn; an ambush defeat may have zero. Multiplayer counts the local player's turns, not global rounds |
| `damage.received`, `combat.damage.received` | Actual HP lost after shields, capped by remaining HP. Healing does not subtract previous damage. The latter is the encounter total, including measured zero |
| `combat.ended` | Victory=1; confirmed defeat=0. Singleplayer death ends the metric even while the current gameplay death handler remains a placeholder. Multiplayer waits for the encounter result, because a dead local player may still share a team victory |
| `combat.aborted` | Interrupted encounter; never counted as a defeat |
| `room.entered`, `room.completed` | Room entry/revisits; a visited room completes after any active enemy is defeated and any treasure is discovered/opened (or already claimed). Empty rooms complete on entry. Completion is emitted once per room/observer |
| `room.exit.blocked` | Actual attempted move to a neighbor blocked by the undefeated enemy in the current room; subject=origin, context=target, outcome=enemy ID |
| `session.ended`, `run.ended` | Explicit elapsed seconds including pauses. The persistent session includes menus; each run segment ends when leaving gameplay |
| `card.played` and card decisions | Successful card selection; catalogue ID with asset-name fallback. Decision starts when the player's turn becomes usable and ends on play; pause menu, timeScale=0 and application pause are excluded |

Game changes should be handled in this adapter and ordinary gameplay events. Boss encounters, target decisions and damage dealt are **not automatically integrated**: publish them when those systems have reliable completion/choice hooks. Multiplayer currently publishes victories; its eventual team-defeat handler must also end the encounter. Until then, leaving an unresolved multiplayer fight produces an interruption, never a fabricated defeat. Keep unavailable measurements empty. Late attachment to a combat records `combat.observation.skipped` rather than inventing its start or result.

### Singleplayer Choices And Map

The decisions partial of `GameplayMetricsBridge` observes `PlayerNodeMover.MoveChosen` (before movement or enemy ambush) and `RewardController.ChoicesPresented`/`ChoiceConfirmed`/`ChoicesCancelled`. It records offered neighbor-room IDs/directions, or the actual presented card ID/next copy level and heart option. A card without a generated visual is not offered. Reward timing starts only after focus/open/presentation animations finish, and ends at confirmation before collection/return animations. Path timing starts in actionable exploration, ends on a valid movement request (including an enemy-blocked choice), and cancels when combat/reward interaction or other input locks take over. Pause menu, timeScale=0 and application background intervals are excluded; application pause is applied immediately in its callback. These new decisions are not instrumented in multiplayer.

`decision.options` joins to `decision.started`/`decision.ended` by session and decision ID. The JSON `detailsJson` contains version 1, source `roomId` and offered `options` with ID, kind, label/direction and level. `path.chosen` records origin, target and movement/blocked outcome; `reward.chosen` records the chosen offered option. Missing observations or invalid/unavailable selections are logged as unobserved/cancelled, never fabricated zero-duration confirmed decisions.

`map.snapshot` stores the generated room graph once per gameplay observer, with layout hash, room IDs, world anchors, enemy/treasure flags and directed neighbor links. It is a topology graph, not a LiDAR mesh or a player-facing map. Analysis derives the route from `room.entered`, preserving revisits. A choice or blocked attempt alone is never treated as a successful arrival. Paths break across sessions and run start/end boundaries, including a saved attempt resumed under the same run ID.

Recordings are local files only; no analytics service or network transmission is introduced.

`PlayerProfile` adds versioned save/system/geolocation/settings context to these recordings. `GameplayPlayerProfile` reads the existing runtime/save state and preference keys; `MetricsRecorder.RecordPlayerProfile(profile)` writes a `player.profile` event only when its serialized contents change. Subsequent records carry the current `profileId`. The adapter polls every 0.5 unscaled seconds and refreshes before its gameplay events and after successful saves. See the [profile fields and encounter joins](../../../Tools/Metrics/README.md#playerprofile); old files and generic publishers continue to work without a profile.

| Event Name | Subject | Value |
|---|---|---|
| `room.entered` | Room ID | None; include revisits |
| `room.completed` | Room ID | None |
| `combat.ended` | Combat ID, unique within attempt | 1 for victory, 0 for defeat |
| `boss.reached` | Boss ID | None |
| `damage.dealt` | Combat ID | Actual applied damage after mitigation |
| `damage.received` | Combat ID | Actual applied damage after mitigation |

Publish each applied damage amount once. Signals have no event-specific payload; the recorder still adds session/run metadata and tags them with `eventKind = signal`.

## Decision Time

```csharp
// Begin after the choices become usable, before the player decides.
string id = recorder.BeginDecision("reward");
recorder.PauseDecision(id);  // Only if this interval should be excluded.
recorder.ResumeDecision(id);
recorder.EndDecision(id, chosenRewardId);
// Or: recorder.EndDecision(id, cancelled: true);
```

Use any context, such as `path`, `card`, `target` or `reward`. Timing requires active recording. Pause/resume is explicit and independent of `timeScale`. End before the resulting animation. Ending a run cancels pending decisions; interrupted sessions may leave incomplete decisions. Only confirmed decisions contribute to mean and median durations.

## Files And Analysis

Recordings are JSONL files in `Application.persistentDataPath/Metrics`, one per session. Use **Print metrics file path** on the recorder in Play Mode. Writes flush periodically and on pause/close; abrupt termination can lose buffered rows. Disk errors stop recording and appear in the Console; `IsRecording` reports availability.

In the Editor, **Tools > Metrics > Open Recordings** opens that folder; **Open Analysis Tools** locates the versioned Python scripts and notebooks outside `Assets`.

Open `Tools/Metrics/RecordedMetricsAnalysis.ipynb` and set `DATA_DIR` to the actual recordings. Leave `RUN_ID = None` to aggregate all runs, or set a run ID to inspect that attempt. `SAVE_SLOT` and `GAME_VERSION` are optional filters. A map is shown whenever exactly one run is selected.

The report contains PlayerProfile context (including deck, audio and accessibility settings), confirmed combat victories/defeats, actual HP lost and player turns started. Enemy types are grouped independently of rooms; enemy win rates appear only across multiple runs. Unfinished encounters are excluded and missing measurements remain unavailable. Previous synthetic datasets, tests and extra notebooks have been removed. The [Analysis Guide](../../../Tools/Metrics/README.md) covers setup and run selection.

Existing raw recording events remain available for future use, but room-count, boss-attempt and progression reports are no longer produced. Signal counts and confirmed decision-time summaries remain available in the notebook.

### Menu opening signals

The existing local recorder now writes `bestiary.opened`, `deckbuilder.opened`, `pause.opened`, `options.audio.opened`, `options.accessibility.opened` and `options.controls.opened` with `eventKind = signal` and scene name as context. No cloud analytics package is required. Book events occur only after a successful open or a completed section change; selecting the current tab or a rejected/blocked open does not create another event. Pause records only its own overlay, not the book borrowing the pause state.

The scene bootstrap adds `MenuPanelSignal` at runtime to the existing AudioPanel, AccessibilityPanel and ControlsPanel objects identified by MenuPanelFocus. It observes actual panel/canvas visibility independently of desktop navigation, which VR may disable. An active panel is counted once until hidden and reopened. Scene/prefab assets need no manual wiring.

Signals carry the recorder's current session/run/profile IDs. Main-menu signals outside gameplay have no run ID; they are included by the notebook when RUN_ID and SAVE_SLOT are both None, while an explicit run/save filter excludes unassigned signals. Existing files are not retroactively changed.
