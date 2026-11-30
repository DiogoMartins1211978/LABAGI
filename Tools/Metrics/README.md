# Recorded metrics

Open **RecordedMetricsAnalysis.ipynb**, the only analysis notebook. It uses real JSONL recordings; no generated examples or test datasets are included.

## Setup

From this directory:

```powershell
python -m pip install -r requirements.txt
python -m jupyterlab RecordedMetricsAnalysis.ipynb
```

In the first code cell, set `DATA_DIR` to the recordings directory (or one JSONL file). The default is `%USERPROFILE%/AppData/LocalLow/DefaultCompany/EchoesBelow/Metrics`. Unity also exposes **Tools > Metrics > Open Recordings**.

- `RUN_ID = None`: all recorded runs, with aggregate combat metrics and a row per run.
- `RUN_ID = "..."`: one saved attempt, including its resumed sessions, with its PlayerProfile, encounters and map. Copy `runId` from the report; JSONL filenames identify sessions, not runs. Blank strings and `"None"` also select all runs. Invalid IDs list the available run IDs.
- `SAVE_SLOT` and `GAME_VERSION`: optional filters; neither silently chooses a latest save/version. Run identity includes game version.
- If the selection contains only one run, its map is shown even with `RUN_ID = None`. Old recordings without a map report its absence.

Run all cells after changing the selection. The analysis modules reload in dependency order so an already-open kernel also picks up code updates. The notebook is saved without outputs or local recordings.

## Measurements

Only completed encounters contribute to the three combat measurements:

| Measurement | Definition |
|---|---|
| Victory / defeat | Confirmed encounter result. Interrupted/unfinished combat is excluded. |
| Damage received | Actual HP lost after shields, capped by remaining health. The encounter total takes precedence over individual damage events, avoiding double counting. |
| Number of turns | Player turns started, including the winning turn; an ambush defeat may have zero. |

The damage chart shows two adjacent bars per completed encounter: HP lost and number of player turns. The combat initiation chart counts fights started after the player spotted the enemy (`player_initiated`), fights forced by attempting to leave an undefeated enemy (`forced_exit`), and unavailable origins (`unknown`). Initiation counts include interrupted/unfinished encounters; outcome/damage/turn statistics still use only completed encounters.

New recordings emit `combat.initiation` from `CombatStart`. For legacy files, only a blocked-exit event immediately around the same room/session's combat start can establish a forced exit. Missing evidence is never treated as a voluntary start. Multiplayer origins remain unknown because its current start callback does not expose this distinction.

The report includes totals and means for damage/turns. Missing totals stay unavailable; means identify the number of measured encounters. Recorded zero is valid. `combat_summary` groups by catalogue enemy identity, with enemy-type name fallback for older recordings. The dungeon's room prefix is stripped from instance names. No room-based enemy breakdown is produced. Enemy win rates appear only for a selection of multiple runs.

The single-run map uses room names and state colors (completed, visited, unvisited, spawn, combat won, death and treasure). Treasure rooms turn orange only after a recorded `room.completed` with `treasure_discovered`, emitted once the treasure is opened/discovered or already claimed and any enemy is resolved. Merely entering the room does not reveal treasure. Combat/death colors take precedence and the spawn border remains visible. Unvisited rooms do not reveal enemy or treasure contents. There are no X/O symbols or visit counters. Combat won means each successful encounter, not final run victory.

## PlayerProfile

The latest snapshot per run supplies save metadata, system information, geolocation availability/regions, audio/accessibility settings and the ordered deck. Missing permissions or unavailable system/location data remain explicit rather than invented values. A slot may contain multiple attempts; `runId` identifies the attempt across resume sessions.

All profile snapshots remain in `result['player_profiles']`, and card copies/levels in `result['profile_decks']`. Each encounter retains `profileId` and `endProfileId` to join its original context even if settings or the deck changed later. System and location permission failures do not prevent analysis of the available fields.

`metrics_analysis.py` reads and validates recordings and calculates the report. `navigation_analysis.py` and `map_plot.py` support the map; `combat_report.py` presents the notebook's tables/charts. Raw Unity recordings and existing gameplay instrumentation are preserved; boss-attempt, room-count and progression analyses are no longer generated.

## Signals and decision times

The notebook also analyzes explicitly tagged SignalChannel events, with counts by event/run and a count chart. If no signal was recorded, it reports that absence rather than treating generic metric events as signals. For one run, the signal event timeline is listed as well.

Decision starts and ends join by session and decision ID, so resumed sessions do not create false pairs. Summaries show confirmed, cancelled and incomplete choices by context (card, path or reward), plus mean/median seconds and a chart. Only valid confirmed decisions contribute to means and medians. The recorder's actionable decision time already excludes explicitly paused intervals; cancelled and incomplete choices remain visible. Individual decision rows appear when exactly one run is selected. All these views follow the same RUN_ID, SAVE_SLOT and GAME_VERSION filters.
